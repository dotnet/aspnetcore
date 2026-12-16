// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Reflection;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Root base class for E2E UI test classes. It owns the framework-agnostic per-test
/// lifecycle (<see cref="InitializeCoreAsync"/> / <see cref="CleanupCoreAsync"/>) and the
/// set of servers whose captured output should be attached to a failing test.
/// </summary>
/// <remarks>
/// <para>
/// This type deliberately has no dependency on any test framework. A test class opts in
/// to the E2E infrastructure by deriving from a capability base (<see cref="PlaywrightTest"/>,
/// <see cref="BrowserTest"/>, <see cref="ContextTest"/>, or <see cref="PageTest"/>), and is
/// declared <c>partial</c>. The bundled source generator then emits the test-framework binding
/// (for MSTest: <c>[TestClass]</c> unless the class has it, the <c>TestContext</c> property,
/// and the <c>[TestInitialize]</c>/<c>[TestCleanup]</c> hooks) onto each non-abstract class with
/// test methods, calling the lifecycle methods below in the correct base-first order. The generated
/// <c>[TestClass]</c> reports a failed check, such as a Playwright assertion or errors that the test didn't expect, with
/// its message alone, and adds the unexpected errors to the message of a test that failed for another reason, so test
/// classes don't declare <c>[TestClass]</c> themselves.
/// </para>
/// <para>
/// Derived classes override <see cref="InitializeCoreAsync"/> / <see cref="CleanupCoreAsync"/>
/// and <b>must call the base implementation first</b> so the capability ladder (browser →
/// context → page) is established before per-test setup runs.
/// </para>
/// </remarks>
public abstract class UITest : IAsyncDisposable
{
    private readonly object _disposablesLock = new();
    private readonly List<IAsyncDisposable> _disposables = new();
    private readonly List<AppInstance> _diagnosticServers = new();
    private readonly HashSet<AppInstance> _dedicatedServers = new();
    private readonly Dictionary<AppInstance, ServerLogs?> _serverLogs = new();
    private readonly List<TimelineEvent> _timeline = new();
    private UITestCase? _testCase;
    private TestArtifacts? _artifacts;
    private int _initializeStarted;
    private bool _initialized;
    private int _cleanupStarted;
    private DateTimeOffset _startedAt;
    private Exception? _cleanupException;
    private IReadOnlyList<string> _unexpectedErrors = [];
    private string? _unexpectedErrorsSummary;

    /// <summary>
    /// Gets the test method that is running and its arguments, from the test framework, so base classes can set up a
    /// test from its attributes and arguments.
    /// </summary>
    protected UITestCase TestCase => _testCase ??= new(Binding.TestMethod, Binding.TestArguments);

    // The test framework binding that the source generator emits into the test class.
    internal ITestFrameworkBinding Binding => this as ITestFrameworkBinding ?? throw new InvalidOperationException(
        $"{GetType().FullName} isn't bound to a test framework. The source generator binds the non-abstract classes that " +
        "derive from UITest and have test methods; make the class partial, and check the build's warnings.");

    internal UITestCase? CurrentTestCase => this is ITestFrameworkBinding ? TestCase : null;

    // Identifies the test's requests to the apps, so that they attribute what they log for them to the test.
    internal string TestSessionId { get; } = Guid.NewGuid().ToString("N");

    // Whether the test method passed, as far as known. Cleanup checks that would fail a passing test only report when
    // the test method has already failed, so they don't hide the original failure.
    internal bool TestMethodPassed
        => this is not ITestFrameworkBinding binding || binding.Outcome is TestOutcome.Passed or TestOutcome.NotCompleted;

    // Whether the cleanup checks failed the test, so that its artifacts are kept.
    internal bool CleanupFailed { get; private set; }

    internal CancellationToken TestCancellation
        => this is ITestFrameworkBinding binding ? binding.TestCancellation : CancellationToken.None;

    internal TextWriter Output => this is ITestFrameworkBinding binding ? binding.Output : Console.Out;

    internal ITestArtifactManager ArtifactManager => Artifacts;

    private TestArtifacts Artifacts => _artifacts ??= new(this);

    // Initializes the test once, for the test framework binding.
    internal async Task RunInitializeAsync()
    {
        if (Interlocked.Exchange(ref _initializeStarted, 1) == 0)
        {
            _startedAt = DateTimeOffset.UtcNow;
            if (this is ITestFrameworkBinding binding)
            {
                AddTimelineEvent("test", $"Started {binding.TestDisplayName}");
                if (binding.TestAttempt <= 1)
                {
                    Artifacts.RemoveEarlierArtifacts();
                }
            }

            await InitializeCoreAsync().ConfigureAwait(false);
            _initialized = true;
        }
    }

    // Checks and cleans up the test once, if its initialization started, for the test framework binding.
    internal async Task RunCleanupAsync()
    {
        if (Volatile.Read(ref _initializeStarted) == 0 || Interlocked.Exchange(ref _cleanupStarted, 1) != 0)
        {
            return;
        }

        if (this is ITestFrameworkBinding binding)
        {
            AddTimelineEvent("test", $"The test method ended: {binding.Outcome}. Cleaning up.");
        }

        try
        {
            await CleanupCoreAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            CleanupFailed = true;
            _cleanupException = exception;
            AddTimelineEvent("test", $"The cleanup failed the test: {exception.Message}");
            throw;
        }
        finally
        {
            if (this is ITestFrameworkBinding { TestException: { } failure })
            {
                TestFrameworkBinding.RecordFailure(failure, fromTestMethod: _initialized, _unexpectedErrorsSummary);
            }
        }
    }

    // Records a step of the test for the timeline of a failed test, by default at the current time.
    internal void AddTimelineEvent(string source, string text, DateTimeOffset? time = null)
    {
        lock (_disposablesLock)
        {
            _timeline.Add(new(time ?? DateTimeOffset.UtcNow, source, text));
        }
    }

    internal T RegisterForDisposal<T>(T disposable) where T : IAsyncDisposable
    {
        ArgumentNullException.ThrowIfNull(disposable);
        lock (_disposablesLock)
        {
            _disposables.Add(disposable);
        }

        return disposable;
    }

    /// <summary>
    /// Starts the app that contains <typeparamref name="TApp"/> with <paramref name="options"/>, or gets the instance that
    /// already runs with the same options. The test captures the app's output if startup or the test fails.
    /// </summary>
    /// <remarks>
    /// Tests with the same options share an instance, unless the options ask for one that is dedicated to the test
    /// (<see cref="AppStartOptions.Dedicated"/>), which stops when the test ends. Shared instances stop when the test
    /// process exits.
    /// </remarks>
    /// <typeparam name="TApp">
    /// Any public type from the app's assembly. If the test project references more than one app, use a type other than
    /// <c>Program</c>: each app has a public <c>Program</c> in the global namespace, so the name is ambiguous.
    /// </typeparam>
    /// <param name="options">The options to start the app with, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">
    /// Stops waiting for the app, as the test framework's cancellation of the test also does. Another test that waits for
    /// the same instance still gets it.
    /// </param>
    /// <returns>The running app.</returns>
    protected Task<AppInstance> StartAppAsync<TApp>(AppStartOptions? options = null, CancellationToken cancellationToken = default)
        => StartAppCoreAsync<TApp>(options is null ? null : target => target.Override(options), cancellationToken);

    /// <summary>
    /// Starts the app that contains <typeparamref name="TApp"/> with the options that <paramref name="configure"/> sets, or
    /// gets the instance that already runs with the same options.
    /// </summary>
    /// <remarks>
    /// See <see cref="StartAppAsync{TApp}(AppStartOptions?, CancellationToken)"/>.
    /// </remarks>
    /// <typeparam name="TApp">
    /// Any public type from the app's assembly. If the test project references more than one app, use a type other than
    /// <c>Program</c>: each app has a public <c>Program</c> in the global namespace, so the name is ambiguous.
    /// </typeparam>
    /// <param name="configure">Sets the options to start the app with.</param>
    /// <param name="cancellationToken">
    /// Stops waiting for the app, as the test framework's cancellation of the test also does. Another test that waits for
    /// the same instance still gets it.
    /// </param>
    /// <returns>The running app.</returns>
    protected Task<AppInstance> StartAppAsync<TApp>(Action<AppStartOptions> configure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configure);
        return StartAppCoreAsync<TApp>(configure, cancellationToken);
    }

    private async Task<AppInstance> StartAppCoreAsync<TApp>(Action<AppStartOptions>? configure, CancellationToken cancellationToken)
    {
        var testCancellation = TestCancellation;
        using var linkedCancellation = cancellationToken.CanBeCanceled && testCancellation.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, testCancellation)
            : null;
        cancellationToken = linkedCancellation?.Token ?? (cancellationToken.CanBeCanceled ? cancellationToken : testCancellation);

        var factory = await AppFactories.GetAsync(GetType().Assembly).WaitAsync(cancellationToken).ConfigureAwait(false);

        var appName = typeof(TApp).Assembly.GetName().Name
            ?? throw new InvalidOperationException(
                $"Could not determine assembly name for type '{typeof(TApp).FullName}'.");

        AddTimelineEvent("test", $"Starting the app '{appName}', or getting the instance that already runs.");

        // The start is shared with other tests that start the same instance, so cancelling stops only this test's wait.
        var server = await factory.StartAppAsync(appName, options =>
        {
            configure?.Invoke(options);
            if (options.Dedicated)
            {
                options.DedicatedTestSession = TestSessionId;
            }
        }, ArtifactManager).WaitAsync(cancellationToken).ConfigureAwait(false);

        AddTimelineEvent("test", $"The app '{server.Name}' ({server.Id}{(server.IsDedicated ? ", dedicated to the test" : string.Empty)}) is ready at {server.Url}.");

        bool isNewDedicatedServer;
        lock (_disposablesLock)
        {
            _diagnosticServers.Add(server);
            isNewDedicatedServer = server.IsDedicated && _dedicatedServers.Add(server);
        }

        if (isNewDedicatedServer)
        {
            // Stops after the artifacts of a failed test include its output and log.
            RegisterForDisposal(new DedicatedAppLifetime(server));
        }

        await StartServerLogAsync(server).ConfigureAwait(false);
        return server;
    }

    // Stops a dedicated instance when its test ends. App instances don't expose disposal, because other tests can share
    // them.
    private sealed class DedicatedAppLifetime(AppInstance app) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => app.DisposeAsync();
    }
    /// <summary>
    /// Gets the lock named <paramref name="name"/> that the test holds on the code of <paramref name="app"/>: the
    /// app's code that waits for it with <see cref="TestSessionContext.WaitForLockAsync(string, CancellationToken)"/>
    /// runs when the test releases it.
    /// </summary>
    /// <remarks>
    /// The test holds each of its locks from its start, and releases them when it ends. The browser contexts that the
    /// test infrastructure creates identify the test, so the lock applies to the app's code for the test's requests
    /// and circuits.
    /// </remarks>
    /// <param name="app">An app that the test started.</param>
    /// <param name="name">The name of the lock that the app's code waits for.</param>
    /// <returns>The lock.</returns>
    protected ServerLock GetServerLock(AppInstance app, string name)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrEmpty(name);

        return RegisterForDisposal(new ServerLock(app, TestSessionId, name));
    }

    /// <summary>
    /// Gets what <paramref name="app"/> logged while the test ran.
    /// </summary>
    /// <remarks>
    /// The log starts when the test starts the app with <c>StartAppAsync</c>, or gets the instance that
    /// already runs. The test fails if the app logs an error for the test's requests that the test doesn't expect (see
    /// <see cref="AllowErrorsAttribute"/>).
    /// </remarks>
    /// <param name="app">An app that the test started.</param>
    /// <param name="scope">
    /// Which entries to read: by default, what the app logged for the test's requests and circuits.
    /// </param>
    /// <returns>The log.</returns>
    protected ServerLog GetServerLog(AppInstance app, ServerLogScope scope = ServerLogScope.Test)
    {
        ArgumentNullException.ThrowIfNull(app);

        ServerLogs? logs;
        lock (_disposablesLock)
        {
            if (!_serverLogs.TryGetValue(app, out logs))
            {
                throw new InvalidOperationException(
                    $"The test didn't start the app '{app.Name}'. Start it with {nameof(StartAppAsync)} in the test to read its log.");
            }
        }

        if (logs is null)
        {
            throw new ServerLogUnavailableException(
                $"The app '{app.Name}' doesn't record a server log. The test infrastructure records it only in apps that " +
                "it starts with its startup hook, not in apps with a compiled (Native AOT) harness.");
        }

        return scope is ServerLogScope.App ? logs.App : logs.Test;
    }

    // Starts the test's view of what the app logs, from now on. Apps without the test infrastructure have no log.
    private async Task StartServerLogAsync(AppInstance server)
    {
        lock (_disposablesLock)
        {
            if (_serverLogs.ContainsKey(server))
            {
                return;
            }
        }

        var source = new HttpServerLogSource(server);
        ServerLogs? logs = null;
        try
        {
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var cursor = await source.GetCursorAsync(cancellation.Token).ConfigureAwait(false);
            logs = new ServerLogs(
                new ServerLog(source, TestSessionId, ServerLogScope.Test, cursor),
                new ServerLog(source, TestSessionId, ServerLogScope.App, cursor));
            foreach (var attribute in GetAllowErrorsAttributes())
            {
                foreach (var log in new[] { logs.Test, logs.App })
                {
                    if (attribute.Text is { } text)
                    {
                        log.AllowErrors(text);
                    }
                    else
                    {
                        log.AllowAllErrors();
                    }
                }
            }
        }
        catch (ServerLogUnavailableException)
        {
        }

        lock (_disposablesLock)
        {
            _serverLogs.TryAdd(server, logs);
        }
    }

    internal IEnumerable<AllowErrorsAttribute> GetAllowErrorsAttributes()
    {
        var testClass = GetType();
        var attributes = testClass.Assembly.GetCustomAttributes<AllowErrorsAttribute>()
            .Concat(testClass.GetCustomAttributes<AllowErrorsAttribute>(inherit: true));
        return CurrentTestCase is { } testCase
            ? attributes.Concat(testCase.Method.GetCustomAttributes<AllowErrorsAttribute>(inherit: true))
            : attributes;
    }

    /// <summary>
    /// Per-test initialization. Override to perform setup, calling
    /// <c>await base.InitializeCoreAsync()</c> first.
    /// </summary>
    protected internal virtual Task InitializeCoreAsync() => Task.CompletedTask;

    /// <summary>
    /// Per-test cleanup. Override to perform teardown; the base chain runs last.
    /// </summary>
    /// <remarks>
    /// The base implementation fails the test if the browser or an app that the test started logged an error that the
    /// test doesn't expect (see <see cref="AllowErrorsAttribute"/>). If the test already failed, it writes the errors to
    /// the test's output instead, and the test's failure message ends with a summary of them.
    /// </remarks>
    protected internal virtual async Task CleanupCoreAsync()
    {
        var reports = new List<UnexpectedErrorsReport>();
        await CollectUnexpectedErrorsAsync(reports).ConfigureAwait(false);
        _unexpectedErrors = reports.Select(report => report.Text).ToArray();
        if (!TestMethodPassed && reports.Count > 0)
        {
            _unexpectedErrorsSummary =
                string.Join(Environment.NewLine + Environment.NewLine, reports.Select(report => report.Summary)) +
                Environment.NewLine + "The test's output has the errors in full.";
        }

        await UnexpectedErrors.ReportAsync(reports, TestMethodPassed, Output).ConfigureAwait(false);
    }

    /// <summary>
    /// Adds details about the test run to the manifest of a failed test's artifacts (<c>failure.json</c>), such as the
    /// configuration that the test ran in, or how to run the test again.
    /// </summary>
    /// <remarks>
    /// The test infrastructure calls it after the test, when it keeps the test's artifacts. The manifest also lists
    /// the test, its outcome and exception, the apps and the browser that it used, and the files in its artifact
    /// directory.
    /// </remarks>
    /// <param name="details">The details, by name.</param>
    protected virtual void AddFailureDetails(IDictionary<string, string> details)
    {
    }

    // Adds what the test's base classes know to the report of a failed test, such as their timeline events.
    internal virtual void AddToFailureReport(FailureReport report)
    {
    }

    // Adds the errors that the test doesn't expect to the reports. Base classes add their own sources.
    internal virtual async Task CollectUnexpectedErrorsAsync(List<UnexpectedErrorsReport> reports)
    {
        (AppInstance Server, ServerLog Log)[] logs;
        lock (_disposablesLock)
        {
            logs = _serverLogs
                .Where(entry => entry.Value is not null)
                .Select(entry => (entry.Key, entry.Value!.Test))
                .ToArray();
        }

        foreach (var (server, log) in logs)
        {
            try
            {
                if (server.IsDedicated)
                {
                    // What finalizers log belongs to the test of a dedicated app, so it mustn't depend on when the
                    // runtime collects garbage.
                    await server.CollectGarbageAsync().ConfigureAwait(false);
                }

                var errors = (await log.GetUnexpectedErrorsAsync().ConfigureAwait(false)).Where(error => !IsReportedByTheFailure(error)).ToArray();
                if (errors.Length > 0)
                {
                    reports.Add(ServerLog.CreateUnexpectedErrorsReport(log.AppName, errors));
                }
            }
            catch (Exception exception) when (!TestMethodPassed)
            {
                // The test already failed, maybe because the app stopped, so don't hide its failure.
                var message = $"Couldn't read the server log of the app '{log.AppName}': {exception.Message}";
                reports.Add(new(message, message));
            }
        }
    }

    // Whether the test's failure already reports the error, from a check that the test called, so that the checks after
    // the test don't report it again.
    internal bool IsReportedByTheFailure(object error)
        => this is ITestFrameworkBinding { TestException: UnexpectedErrorsException failure } && failure.Errors.Contains(error);

    /// <inheritdoc/>
    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        IAsyncDisposable[] disposables;
        AppInstance[] diagnosticServers;
        lock (_disposablesLock)
        {
            disposables = _disposables.ToArray();
            _disposables.Clear();
            diagnosticServers = _diagnosticServers.ToArray();
            _diagnosticServers.Clear();
        }

        List<Exception>? exceptions = null;
        var endedAt = DateTimeOffset.UtcNow;
        var saveArtifacts = ArtifactManager.ShouldSaveArtifacts();
        var serverEvents = new List<TimelineEvent>();
        try
        {
            if (saveArtifacts && diagnosticServers.Length > 0)
            {
                try
                {
                    var directory = ArtifactManager.TestDirectory;
                    var paths = diagnosticServers
                        .SelectMany(server => server.WriteCapturedOutputTo(directory, since: _startedAt))
                        .ToList();
                    paths.AddRange(await WriteServerLogsAsync(directory, serverEvents).ConfigureAwait(false));
                    ArtifactManager.AddArtifacts(paths);
                }
                catch (Exception exception)
                {
                    exceptions ??= new();
                    exceptions.Add(exception);
                }
            }

            for (var i = disposables.Length - 1; i >= 0; i--)
            {
                try
                {
                    await disposables[i].DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    exceptions ??= new();
                    exceptions.Add(exception);
                }
            }

            try
            {
                if (saveArtifacts)
                {
                    await WriteFailureReportAsync(endedAt, diagnosticServers, serverEvents).ConfigureAwait(false);
                }
                else
                {
                    Artifacts.RemoveIfEmpty();
                }
            }
            catch (Exception exception)
            {
                exceptions ??= new();
                exceptions.Add(exception);
            }
        }
        finally
        {
            GC.SuppressFinalize(this);
        }

        if (exceptions is not null)
        {
            throw new AggregateException(exceptions);
        }
    }

    // Writes the manifest and the timeline of a failed test, once the test has saved its other artifacts.
    private async Task WriteFailureReportAsync(DateTimeOffset endedAt, AppInstance[] servers, List<TimelineEvent> serverEvents)
    {
        var binding = Binding;
        var report = new FailureReport
        {
            TestClass = GetType().FullName ?? GetType().Name,
            TestMethod = binding.TestMethod.Name,
            DisplayName = binding.TestDisplayName,
            Arguments = binding.TestArguments,
            Attempt = binding.TestAttempt,
            TestMethodOutcome = binding.Outcome,
            CleanupFailed = CleanupFailed,
            StartedAt = _startedAt,
            EndedAt = endedAt,
            Error = binding.TestException,
            CleanupError = _cleanupException,
            UnexpectedErrors = _unexpectedErrors,
        };

        foreach (var server in servers.Distinct())
        {
            report.Apps.Add((server.Name, server.Id, server.Url, server.IsDedicated));
        }

        lock (_disposablesLock)
        {
            report.Timeline.AddRange(_timeline);
        }

        report.Timeline.AddRange(serverEvents);
        AddToFailureReport(report);
        try
        {
            AddFailureDetails(report.Details);
        }
        catch (Exception exception)
        {
            report.Details[nameof(AddFailureDetails)] = $"Failed: {exception}";
        }

        var directory = Artifacts.TestDirectory;
        Directory.CreateDirectory(directory);
        var timelinePath = Path.Combine(directory, TestTimeline.FileName);
        await File.WriteAllTextAsync(timelinePath, report.FormatTimeline()).ConfigureAwait(false);
        var manifestPath = Path.Combine(directory, FailureReport.FileName);
        await File.WriteAllBytesAsync(manifestPath, report.ToJson(directory, [.. Artifacts.GetArtifacts(), timelinePath, manifestPath])).ConfigureAwait(false);
        ArtifactManager.AddArtifacts([manifestPath, timelinePath]);
    }

    // Saves what each app logged since the test started, with the test's own entries marked, for a failed test, and adds
    // the test's own entries to its timeline.
    private async Task<List<string>> WriteServerLogsAsync(string directory, List<TimelineEvent> timeline)
    {
        KeyValuePair<AppInstance, ServerLogs>[] logs;
        lock (_disposablesLock)
        {
            logs = _serverLogs
                .Where(entry => entry.Value is not null)
                .Select(entry => new KeyValuePair<AppInstance, ServerLogs>(entry.Key, entry.Value!))
                .ToArray();
        }

        var paths = new List<string>();
        foreach (var (server, log) in logs)
        {
            string text;
            try
            {
                text = await log.App.FormatAllAsync().ConfigureAwait(false);
                var source = logs.Count(other => other.Key.Name == server.Name) > 1 ? $"server:{server.Name}-{server.Id}" : $"server:{server.Name}";
                foreach (var entry in await log.App.GetAllEntriesAsync().ConfigureAwait(false))
                {
                    if (entry.IsFromTest && TestTimeline.Lists(entry))
                    {
                        timeline.Add(new(entry.Timestamp, source, entry.ToString()));
                    }
                }
            }
            catch (Exception exception)
            {
                text = $"Couldn't read the server log: {exception.Message}";
            }

            var path = Path.Combine(directory, $"{server.Name}-{server.Id}.server-log.txt");
            await File.WriteAllTextAsync(path, text).ConfigureAwait(false);
            paths.Add(path);
        }

        return paths;
    }

    private sealed record ServerLogs(ServerLog Test, ServerLog App);
}
