// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Playwright;
using System.Linq;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Root base class for E2E UI test classes. It owns the framework-agnostic per-test
/// lifecycle (<see cref="InitializeCoreAsync"/> / <see cref="CleanupCoreAsync"/>), the servers that the test starts,
/// and the artifacts that a failed test keeps.
/// </summary>
/// <remarks>
/// <para>
/// This type deliberately has no dependency on any test framework. A test class opts in
/// to the E2E infrastructure by deriving from a capability base (<see cref="PlaywrightTest"/>,
/// <see cref="BrowserTest"/>, <see cref="ContextTest"/>, or <see cref="PageTest"/>) and
/// applying <see cref="UITestAttribute"/>. The bundled source generator then emits the
/// test-framework binding (for MSTest: <c>[TestClass]</c> unless the class has it, the <c>TestContext</c> property,
/// and the <c>[TestInitialize]</c>/<c>[TestCleanup]</c> hooks) onto the consumer's
/// <c>partial</c> class, calling the lifecycle methods below in the correct base-first order. The generated
/// <c>[TestClass]</c> reports a failed check, such as a Playwright assertion or a timeout, with its message alone, also
/// when the cleanup fails it, so test classes don't declare <c>[TestClass]</c> themselves.
/// </para>
/// <para>
/// Derived classes override <see cref="InitializeCoreAsync"/> / <see cref="CleanupCoreAsync"/>
/// and <b>must call the base implementation first</b> so the capability ladder (browser →
/// context → page) is established before per-test setup runs.
/// </para>
/// <para>
/// A test suite builds its own conveniences on the events of the test's lifecycle: a server is about to start
/// (<see cref="OnServerStarting(ServerStartOptions)"/>), the test got a running server
/// (<see cref="OnServerStartedAsync(ServerInstance)"/>), a browser context was created
/// (<see cref="BrowserTest.OnContextCreatedAsync(IBrowserContext)"/>), the test method ended
/// (<see cref="CleanupCoreAsync"/>, where its checks call <see cref="ReportFailure(string, string?)"/>), and the test
/// ended (<see cref="OnTestCompletedAsync(TestCompletion)"/>).
/// </para>
/// </remarks>
public abstract class UITest : IAsyncDisposable
{
    private readonly object _disposablesLock = new();
    private readonly List<IAsyncDisposable> _disposables = new();
    private readonly List<ServerInstance> _diagnosticServers = new();
    private readonly HashSet<ServerInstance> _dedicatedServers = new();
    private readonly List<TimelineEvent> _timeline = new();
    private readonly List<(string Message, string? Summary)> _reportedFailures = new();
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
        $"{GetType().FullName} isn't bound to a test framework. Annotate it with UITestAttribute and make it partial, so " +
        "that the source generator binds it, and check the build's errors.");

    /// <summary>
    /// Gets the identifier of the test, which its browser contexts send to the apps with every request, so that the apps
    /// attribute their work for the test to it (see <see cref="TestSessionContext"/>).
    /// </summary>
    /// <remarks>
    /// It also identifies the test's dedicated servers (see <see cref="ServerStartOptions.Dedicated"/>), so that no other
    /// test gets them.
    /// </remarks>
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

    // Whether the cleanup failed the test, so that its artifacts are kept.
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
            _reportedFailures.Add((message, summary));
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
                Artifacts.RemoveEarlierArtifacts();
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

    // Fails a test whose method passed with what the checks reported, or writes it to the output of a test that failed,
    // whose failure message ends with the summaries (see GetFailureMessageAdditions).
    private async Task ApplyReportedFailuresAsync()
    {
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

    internal IReadOnlyList<string> GetReportedFailures()
    {
        lock (_disposablesLock)
        {
            return _reportedFailures.Select(failure => failure.Message).ToArray();
        }
    }

    private string? GetFailureMessageAdditions()
    {
        lock (_disposablesLock)
        {
            if (_reportedFailures.Count == 0)
            {
                return null;
            }

            var additions = string.Join(Environment.NewLine + Environment.NewLine, _reportedFailures.Select(failure => failure.Summary ?? failure.Message));
            return _reportedFailures.Any(failure => failure.Summary is not null)
                ? additions + Environment.NewLine + "The test's output has them in full."
                : additions;
        }
    }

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
    /// Starts the app that contains <typeparamref name="TApp"/> with <paramref name="options"/>, or gets the server that
    /// already runs with the same options. The test captures the server's output if startup or the test fails.
    /// </summary>
    /// <remarks>
    /// Tests with the same options share a server, unless the options ask for one that is dedicated to the test
    /// (<see cref="ServerStartOptions.Dedicated"/>), which stops when the test ends. Shared servers stop when the test
    /// process exits.
    /// </remarks>
    /// <typeparam name="TApp">Any public type from the application assembly.</typeparam>
    /// <param name="options">The options to start the server with, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">
    /// Stops waiting for the server, as the test framework's cancellation of the test also does. Another test that waits
    /// for the same server still gets it.
    /// </param>
    /// <returns>The running server instance.</returns>
    protected Task<ServerInstance> StartServerAsync<TApp>(
        ServerStartOptions? options = null,
        CancellationToken cancellationToken = default)
        => StartServerCoreAsync<TApp>(options is null ? null : target => target.Override(options), cancellationToken);

    /// <summary>
    /// Starts the app that contains <typeparamref name="TApp"/> with the options that <paramref name="configure"/> sets,
    /// or gets the server that already runs with the same options.
    /// </summary>
    /// <remarks>
    /// See <see cref="StartServerAsync{TApp}(ServerStartOptions?, CancellationToken)"/>.
    /// </remarks>
    /// <typeparam name="TApp">Any public type from the application assembly.</typeparam>
    /// <param name="configure">Sets the options to start the server with.</param>
    /// <param name="cancellationToken">
    /// Stops waiting for the server, as the test framework's cancellation of the test also does. Another test that waits
    /// for the same server still gets it.
    /// </param>
    /// <returns>The running server instance.</returns>
    protected Task<ServerInstance> StartServerAsync<TApp>(
        Action<ServerStartOptions> configure,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configure);
        return StartServerCoreAsync<TApp>(configure, cancellationToken);
    }

    private async Task<ServerInstance> StartServerCoreAsync<TApp>(
        Action<ServerStartOptions>? configure,
        CancellationToken cancellationToken)
    {
        var testCancellation = TestCancellation;
        using var linkedCancellation = cancellationToken.CanBeCanceled && testCancellation.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, testCancellation)
            : null;
        cancellationToken = linkedCancellation?.Token ?? (cancellationToken.CanBeCanceled ? cancellationToken : testCancellation);

        var factory = await ServerFactories.GetAsync(GetType().Assembly).WaitAsync(cancellationToken).ConfigureAwait(false);

        var appName = typeof(TApp).Assembly.GetName().Name
            ?? throw new InvalidOperationException(
                $"Could not determine assembly name for type '{typeof(TApp).FullName}'.");

        AddTimelineEvent("test", $"Starting the app '{appName}', or getting the server that already runs.");

        // The start is shared with other tests that start the same server, so cancelling stops only this test's wait.
        var server = await factory.StartServerAsync(appName, options =>
        {
            configure?.Invoke(options);
            OnServerStarting(options);
            if (options.Dedicated)
            {
                options.DedicatedTestSession = TestSessionId;
            }
        }, ArtifactManager).WaitAsync(cancellationToken).ConfigureAwait(false);

        AddTimelineEvent("test", $"The server '{server.AppName}' ({server.Id}{(server.IsDedicated ? ", dedicated to the test" : string.Empty)}) is ready at {server.TestUrl}.");

        bool isNewDedicatedServer;
        lock (_disposablesLock)
        {
            _diagnosticServers.Add(server);
            isNewDedicatedServer = server.IsDedicated && _dedicatedServers.Add(server);
        }

        if (isNewDedicatedServer)
        {
            // Stops after the artifacts of a failed test include its output.
            RegisterForDisposal(server);
        }

        await OnServerStartedAsync(server).ConfigureAwait(false);
        return server;
    }

    /// <summary>
    /// Called when the test is about to start a server, or to get the server that already runs with the same options.
    /// Override to add what every server needs, such as the test suite's own services in the app (see
    /// <see cref="ServerStartOptions.ConfigureServices(Action{Microsoft.Extensions.DependencyInjection.IServiceCollection})"/>).
    /// </summary>
    /// <remarks>
    /// The test calls it for each server, after the options that the test declared for the server. The options are part
    /// of what identifies the server, so add the same options each time.
    /// </remarks>
    /// <param name="options">The options that the server starts with.</param>
    protected virtual void OnServerStarting(ServerStartOptions options)
    {
    }

    /// <summary>
    /// Called when the test got a running server, which it started or which already ran. Override to observe the
    /// server, for example to start reading what it does for the test.
    /// </summary>
    /// <remarks>
    /// The test calls it each time it gets a server, so it can get the same server more than once.
    /// </remarks>
    /// <param name="server">The running server.</param>
    /// <returns>A task that completes when the test can use the server.</returns>
    protected virtual Task OnServerStartedAsync(ServerInstance server) => Task.CompletedTask;

    /// <summary>
    /// Gets the lock named <paramref name="name"/> that the test holds on the code of <paramref name="server"/>: the
    /// app's code that waits for it with <see cref="TestSessionContext.WaitForLockAsync(string, CancellationToken)"/>
    /// runs when the test releases it.
    /// </summary>
    /// <remarks>
    /// The test holds each of its locks from its start, and releases them when it ends. The browser contexts that the
    /// test infrastructure creates identify the test, so the lock applies to the app's code for the test's requests
    /// and circuits.
    /// </remarks>
    /// <param name="server">A server that the test started.</param>
    /// <param name="name">The name of the lock that the app's code waits for.</param>
    /// <returns>The lock.</returns>
    protected RemoteLock GetRemoteLock(ServerInstance server, string name)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentException.ThrowIfNullOrEmpty(name);

        return RegisterForDisposal(new RemoteLock(server, TestSessionId, name));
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
    /// The test calls it once for every test, after its cleanup. The test's browser contexts are still open and the
    /// servers that are dedicated to the test still run, so it can read what they recorded. Then the test closes them, and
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
        ServerInstance[] diagnosticServers;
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
                        .Distinct()
                        .SelectMany(server => server.WriteCapturedOutputTo(directory, since: _startedAt))
                        .ToArray();
                    ArtifactManager.AddArtifacts(paths);
                }
                catch (Exception exception)
                {
                    exceptions ??= new();
                    exceptions.Add(exception);
                }
            }

            var completion = new TestCompletion(this, saveArtifacts);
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
    private async Task WriteFailureReportAsync(DateTimeOffset endedAt, ServerInstance[] servers, IDictionary<string, string> details)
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
        };

        foreach (var server in servers.Distinct())
        {
            report.Servers.Add((server.AppName, server.Id, server.TestUrl, server.IsDedicated));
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
