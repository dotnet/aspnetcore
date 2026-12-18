// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Root base class for E2E UI test classes. It owns the framework-agnostic per-test
/// lifecycle (<see cref="InitializeCoreAsync"/> / <see cref="CleanupCoreAsync"/>), the apps that the test starts, and the
/// artifacts that a failed test keeps.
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
/// <c>[TestClass]</c> reports a failed check, such as a Playwright assertion or an assertion of the test framework, with
/// its message alone, also when the cleanup fails it, so test classes don't declare <c>[TestClass]</c> themselves.
/// </para>
/// <para>
/// Derived classes override <see cref="InitializeCoreAsync"/> / <see cref="CleanupCoreAsync"/>
/// and <b>must call the base implementation first</b> so the capability ladder (browser →
/// context → page) is established before per-test setup runs.
/// </para>
/// <para>
/// A test suite builds its own conveniences on the events of the test's lifecycle: an app is about to start
/// (<see cref="OnAppStarting(AppStartOptions)"/>), the test got a running app (<see cref="OnAppStartedAsync(AppInstance)"/>),
/// a browser context was created (<see cref="BrowserTest.OnContextCreatedAsync(IBrowserContext)"/>), the test method
/// ended (<see cref="CleanupCoreAsync"/>, where its checks call <see cref="ReportFailure(string, string?)"/>), and the
/// test ended (<see cref="OnTestCompletedAsync(TestCompletion)"/>).
/// </para>
/// </remarks>
public abstract class UITest : IAsyncDisposable
{
    private readonly object _disposablesLock = new();
    private readonly List<IAsyncDisposable> _disposables = new();
    private readonly List<AppInstance> _diagnosticServers = new();
    private readonly HashSet<AppInstance> _dedicatedServers = new();
    private readonly List<TimelineEvent> _timeline = new();
    private readonly List<ReportedProblem> _reportedProblems = new();
    private UITestCase? _testCase;
    private TestArtifacts? _artifacts;
    private int _initializeStarted;
    private bool _initialized;
    private int _cleanupStarted;
    private DateTimeOffset _startedAt;
    private Exception? _cleanupException;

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

    /// <summary>
    /// Gets the identifier of the test, which its browser contexts send to the apps with every request, so that the apps
    /// attribute their work for the test to it (see <see cref="TestSessionContext"/>).
    /// </summary>
    protected internal string TestSessionId { get; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// Gets whether the test method passed, as far as known: <see langword="true"/> until it fails.
    /// </summary>
    /// <remarks>
    /// Checks after the test can skip work that only matters for a test that passed, such as waiting for a page that
    /// might not respond anymore. Their failures are reported either way (see <see cref="ReportFailure(string, string?)"/>).
    /// </remarks>
    protected internal bool TestMethodPassed
        => this is not ITestFrameworkBinding binding || binding.Outcome is TestOutcome.Passed or TestOutcome.NotCompleted;

    // Whether the cleanup checks failed the test, so that its artifacts are kept.
    internal bool CleanupFailed { get; private set; }

    internal CancellationToken TestCancellation
        => this is ITestFrameworkBinding binding ? binding.TestCancellation : CancellationToken.None;

    // The writer of the test's output, which the test framework attributes to the test.
    internal TextWriter Output => this is ITestFrameworkBinding binding ? binding.Output : Console.Out;

    internal ITestArtifactManager ArtifactManager => Artifacts;

    private TestArtifacts Artifacts => _artifacts ??= new(this);

    // The directory of the test's artifacts. It's created when the test saves the first one.
    internal string ArtifactDirectory => ArtifactManager.TestDirectory;

    // Adds a file to the artifacts of the test, which the test's result and its failure.json list, with what it contains
    // for the readers of failure.json.
    internal void AddArtifact(string path, string? kind) => Artifacts.AddArtifact(path, kind);

    /// <summary>
    /// Reports a problem that a check of the test suite found, such as an error that an app logged for the test.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The test evaluates what was reported when <see cref="CleanupCoreAsync"/> has run, so call it there, or during the
    /// test. A test whose method passed then fails with the reported messages, each in a paragraph of its own, without
    /// the test framework's prefix. A test that already failed keeps its failure: its message ends with the summaries,
    /// because they often explain the failure, and the test's output gets the whole messages.
    /// </para>
    /// <para>
    /// <c>failure.json</c> lists the reported messages (<c>reportedFailures</c>).
    /// </para>
    /// </remarks>
    /// <param name="message">What the check found, in full.</param>
    /// <param name="summary">
    /// A short version for the failure message of a test that already failed, or <see langword="null"/> for
    /// <paramref name="message"/>.
    /// </param>
    protected void ReportFailure(string message, string? summary = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        lock (_disposablesLock)
        {
            _reportedProblems.Add(new(message, summary, IsWarning: false));
        }
    }

    /// <summary>
    /// Reports a problem that a check of the test suite found, but that doesn't fail the test, such as an error that an
    /// app logged for the test when the suite treats those as warnings.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The test evaluates what was reported when <see cref="CleanupCoreAsync"/> has run, so call it there, or during the
    /// test. A test whose method passed still passes: its output gets the messages, and it keeps its artifacts, as a
    /// failed test does, so that the warnings can be investigated. A test that already failed treats the warnings like
    /// the failures that <see cref="ReportFailure(string, string?)"/> reports: its message ends with the summaries.
    /// </para>
    /// <para>
    /// <c>failure.json</c> lists the warnings (<c>warnings</c>), with the test's outcome.
    /// </para>
    /// </remarks>
    /// <param name="message">What the check found, in full.</param>
    /// <param name="summary">
    /// A short version for the failure message of a test that failed, or <see langword="null"/> for
    /// <paramref name="message"/>.
    /// </param>
    protected void ReportWarning(string message, string? summary = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        lock (_disposablesLock)
        {
            _reportedProblems.Add(new(message, summary, IsWarning: true));
        }
    }

    // Whether a check reported a warning, so that the test keeps its artifacts.
    internal bool HasWarnings
    {
        get
        {
            lock (_disposablesLock)
            {
                return _reportedProblems.Any(problem => problem.IsWarning);
            }
        }
    }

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
            await ApplyReportedFailuresAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            CleanupFailed = true;
            _cleanupException = exception;
            AddTimelineEvent("test", $"The cleanup failed the test: {exception.Message}");
            TestFrameworkBinding.RecordFailure(exception, FailureSource.Cleanup, IsFailedCheck(exception), failureMessageAdditions: null);
            throw;
        }
        finally
        {
            if (this is ITestFrameworkBinding { TestException: { } failure } && !ReferenceEquals(failure, _cleanupException))
            {
                TestFrameworkBinding.RecordFailure(
                    failure,
                    _initialized ? FailureSource.TestMethod : FailureSource.Initialization,
                    IsFailedCheck(failure),
                    GetFailureMessageAdditions());
            }
        }
    }

    // A failed check, whose message says what failed, unlike an exception of the test's code, whose type matters.
    private static bool IsFailedCheck(Exception exception)
        => exception is PlaywrightException or TimeoutException or ChecksFailedException;

    // Writes the warnings that the checks reported to the test's output and timeline, then fails a test whose method
    // passed with the failures that they reported, or writes those to the output of a test that failed, whose failure
    // message ends with the summaries of both (see GetFailureMessageAdditions).
    private async Task ApplyReportedFailuresAsync()
    {
        foreach (var warning in GetWarnings())
        {
            AddTimelineEvent("test", $"Warning: {warning}");
            await Output.WriteLineAsync($"Warning: {warning}").ConfigureAwait(false);
        }

        var messages = GetReportedFailures();
        if (messages.Count == 0)
        {
            return;
        }

        var text = string.Join(Environment.NewLine + Environment.NewLine, messages);
        if (TestMethodPassed)
        {
            throw new ChecksFailedException(text);
        }

        await Output.WriteLineAsync(text).ConfigureAwait(false);
    }

    internal IReadOnlyList<string> GetReportedFailures() => GetReportedMessages(warnings: false);

    internal IReadOnlyList<string> GetWarnings() => GetReportedMessages(warnings: true);

    private IReadOnlyList<string> GetReportedMessages(bool warnings)
    {
        lock (_disposablesLock)
        {
            return _reportedProblems.Where(problem => problem.IsWarning == warnings).Select(problem => problem.Message).ToArray();
        }
    }

    private string? GetFailureMessageAdditions()
    {
        lock (_disposablesLock)
        {
            if (_reportedProblems.Count == 0)
            {
                return null;
            }

            var additions = string.Join(Environment.NewLine + Environment.NewLine, _reportedProblems.Select(problem => problem.Summary ?? problem.Message));
            return _reportedProblems.Any(problem => problem.Summary is not null)
                ? additions + Environment.NewLine + "The test's output has them in full."
                : additions;
        }
    }

    // A problem that a check of the test suite reported (see ReportFailure and ReportWarning).
    private sealed record ReportedProblem(string Message, string? Summary, bool IsWarning);

    // Records a step of the test for the timeline of a failed test (timeline.txt), from a source such as "test" or
    // "context-1", at the given time or now.
    internal void AddTimelineEvent(string source, string text, DateTimeOffset? time = null)
    {
        lock (_disposablesLock)
        {
            _timeline.Add(new(time ?? DateTimeOffset.UtcNow, source, text));
        }
    }

    // Disposes the disposable when the test ends, once its outcome is final, in the reverse order of registration: after
    // the test has saved its artifacts, before it writes failure.json.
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
            OnAppStarting(options);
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

        await OnAppStartedAsync(server).ConfigureAwait(false);
        return server;
    }

    /// <summary>
    /// Called when the test is about to start an app, or to get the instance that already runs with the same options.
    /// Override to add what every app needs, such as the test suite's own services in the app (see
    /// <see cref="AppStartOptions.ConfigureTestServices(Action{Microsoft.Extensions.DependencyInjection.IServiceCollection})"/>).
    /// </summary>
    /// <remarks>
    /// The test calls it for each app, after the options that the test declared for the app. The options are part of
    /// what identifies the instance, so add the same options each time.
    /// </remarks>
    /// <param name="options">The options that the app starts with.</param>
    protected virtual void OnAppStarting(AppStartOptions options)
    {
    }

    /// <summary>
    /// Called when the test got a running app, which it started or which already ran. Override to observe the app, for
    /// example to start reading what it does for the test.
    /// </summary>
    /// <remarks>
    /// The test calls it each time it gets an app, so it can get the same instance more than once.
    /// </remarks>
    /// <param name="app">The running app.</param>
    /// <returns>A task that completes when the test can use the app.</returns>
    protected virtual Task OnAppStartedAsync(AppInstance app) => Task.CompletedTask;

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
    /// Per-test initialization. Override to perform setup, calling
    /// <c>await base.InitializeCoreAsync()</c> first.
    /// </summary>
    protected internal virtual Task InitializeCoreAsync() => Task.CompletedTask;

    /// <summary>
    /// Called when the test method has ended. Override to check what the test did, or to tear down, and call the base
    /// implementation.
    /// </summary>
    /// <remarks>
    /// Checks report what they find with <see cref="ReportFailure(string, string?)"/>, which the test evaluates when this
    /// method has run. An exception fails the test, also when its method passed; a Playwright assertion or timeout is
    /// reported with its message alone. The test framework calls it after the test method, before the test is disposed.
    /// </remarks>
    protected internal virtual Task CleanupCoreAsync() => Task.CompletedTask;

    /// <summary>
    /// Called when the test has ended and its outcome is final. Override to act on the outcome, for example to keep what
    /// the test suite recorded during a failed test with the test's artifacts. Call the base implementation.
    /// </summary>
    /// <remarks>
    /// The test calls it once for every test, after its cleanup. The test's browser contexts are still open and the apps
    /// that are dedicated to the test still run, so it can read what they recorded. Then the test closes them, and
    /// writes the <c>failure.json</c> and <c>timeline.txt</c> of a failed test, which include what it added.
    /// </remarks>
    /// <param name="completion">The test's outcome, and its artifacts if it failed.</param>
    /// <returns>A task that completes when the test suite is done with the test.</returns>
    protected virtual Task OnTestCompletedAsync(TestCompletion completion) => Task.CompletedTask;

    // Adds what the test's base classes know to the report of a failed test, such as their timeline events.
    internal virtual void AddToFailureReport(FailureReport report)
    {
    }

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
                    ArtifactManager.AddArtifacts(paths);
                }
                catch (Exception exception)
                {
                    exceptions ??= new();
                    exceptions.Add(exception);
                }
            }

            var completion = new TestCompletion(this, Artifacts.TestFailed, saveArtifacts);
            try
            {
                await OnTestCompletedAsync(completion).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                exceptions ??= new();
                exceptions.Add(exception);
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
                    await WriteFailureReportAsync(endedAt, diagnosticServers, completion.Details).ConfigureAwait(false);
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
    private async Task WriteFailureReportAsync(DateTimeOffset endedAt, AppInstance[] servers, IDictionary<string, string> details)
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
            ArtifactKinds = Artifacts.GetArtifactKinds(),
            ReportedFailures = GetReportedFailures(),
            Warnings = GetWarnings(),
        };

        foreach (var server in servers.Distinct())
        {
            report.Apps.Add((server.Name, server.Id, server.Url, server.IsDedicated));
        }

        lock (_disposablesLock)
        {
            report.Timeline.AddRange(_timeline);
        }

        AddToFailureReport(report);
        foreach (var (name, value) in details)
        {
            report.Details[name] = value;
        }

        var directory = Artifacts.TestDirectory;
        Directory.CreateDirectory(directory);
        var timelinePath = Path.Combine(directory, TestTimeline.FileName);
        await File.WriteAllTextAsync(timelinePath, report.FormatTimeline()).ConfigureAwait(false);
        var manifestPath = Path.Combine(directory, FailureReport.FileName);
        await File.WriteAllBytesAsync(manifestPath, report.ToJson(directory, [.. Artifacts.GetArtifacts(), timelinePath, manifestPath])).ConfigureAwait(false);
        ArtifactManager.AddArtifacts([manifestPath, timelinePath]);
    }
}
