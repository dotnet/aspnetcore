// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Linq;
using System.Reflection;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Playwright;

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
/// <see cref="BrowserTest"/>, <see cref="ContextTest"/>, or <see cref="PageTest"/>) and
/// applying <see cref="UITestAttribute"/>. The bundled source generator then emits the
/// test-framework binding (for MSTest: <c>[TestClass]</c>, the <c>TestContext</c> property,
/// and the <c>[TestInitialize]</c>/<c>[TestCleanup]</c> hooks) onto the consumer's
/// <c>partial</c> class, calling the lifecycle methods below in the correct base-first order.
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
    private UITestCase? _testCase;

    /// <summary>
    /// Gets the test method that is running and its arguments. The test framework binding sets it before
    /// <see cref="InitializeCoreAsync"/> runs, so base classes can set up a test from its attributes and arguments.
    /// </summary>
    protected UITestCase TestCase => _testCase ?? throw new InvalidOperationException(
        $"The running test isn't known yet. It's available from {nameof(InitializeCoreAsync)} on, in classes annotated with {nameof(UITestAttribute)}.");

    /// <summary>
    /// Records the running test for <see cref="TestCase"/>. The test framework binding that
    /// <see cref="UITestAttribute"/> generates calls it; tests don't need to.
    /// </summary>
    /// <param name="testMethodName">The name of the test method.</param>
    /// <param name="arguments">The arguments of a data-driven test, or <see langword="null"/>.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    protected void SetTestCase(string testMethodName, object?[]? arguments)
    {
        ArgumentNullException.ThrowIfNull(testMethodName);
        _testCase = UITestCase.Resolve(GetType(), testMethodName, arguments);
    }

    /// <summary>
    /// Records whether the test method passed, before <see cref="CleanupCoreAsync"/> runs. The test framework binding
    /// that <see cref="UITestAttribute"/> generates calls it; tests don't need to.
    /// </summary>
    /// <param name="passed"><see langword="true"/> if the test method passed.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    protected void SetTestMethodOutcome(bool passed) => TestMethodPassed = passed;

    internal UITestCase? CurrentTestCase => _testCase;

    // Identifies the test's requests to the apps, so that they attribute what they log for them to the test.
    internal string TestSessionId { get; } = Guid.NewGuid().ToString("N");

    // Whether the test method passed, as far as known. Cleanup checks that would fail a passing test only report when
    // the test method has already failed, so they don't hide the original failure.
    internal bool TestMethodPassed { get; private set; } = true;

    internal ITestArtifactManager ArtifactManager
        => this as ITestArtifactManager
            ?? throw new InvalidOperationException(
                $"{GetType().FullName} must be annotated with UITestAttribute.");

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
    /// <typeparam name="TApp">Any public type from the app's assembly.</typeparam>
    /// <param name="options">The options to start the app with, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">Stops waiting for the app. Another test that waits for the same instance still gets it.</param>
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
    /// <typeparam name="TApp">Any public type from the app's assembly.</typeparam>
    /// <param name="configure">Sets the options to start the app with.</param>
    /// <param name="cancellationToken">Stops waiting for the app. Another test that waits for the same instance still gets it.</param>
    /// <returns>The running app.</returns>
    protected Task<AppInstance> StartAppAsync<TApp>(Action<AppStartOptions> configure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configure);
        return StartAppCoreAsync<TApp>(configure, cancellationToken);
    }

    private async Task<AppInstance> StartAppCoreAsync<TApp>(Action<AppStartOptions>? configure, CancellationToken cancellationToken)
    {
        var factory = await AppFactories.GetAsync(GetType().Assembly).WaitAsync(cancellationToken).ConfigureAwait(false);

        var appName = typeof(TApp).Assembly.GetName().Name
            ?? throw new InvalidOperationException(
                $"Could not determine assembly name for type '{typeof(TApp).FullName}'.");

        // The start is shared with other tests that start the same instance, so cancelling stops only this test's wait.
        var server = await factory.StartAppAsync(appName, options =>
        {
            configure?.Invoke(options);
            if (options.Dedicated)
            {
                options.DedicatedTestSession = TestSessionId;
            }
        }, ArtifactManager).WaitAsync(cancellationToken).ConfigureAwait(false);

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
                "load its hosting startup, which apps that use WebApplication.CreateSlimBuilder and compiled (Native AOT) harnesses don't.");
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
    /// Starts tracing an existing browser context until the current test is disposed.
    /// </summary>
    /// <param name="context">The browser context to trace.</param>
    protected async Task TraceAsync(IBrowserContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var directory = ArtifactManager.CreateArtifactDirectory("browser");
        var session = await PlaywrightExtensions.TraceAsync(context, directory, ArtifactManager).ConfigureAwait(false);
        RegisterForDisposal(session);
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
    /// the test's output instead.
    /// </remarks>
    protected internal virtual async Task CleanupCoreAsync()
    {
        var reports = new List<string>();
        await CollectUnexpectedErrorsAsync(reports).ConfigureAwait(false);
        await UnexpectedErrors.ReportAsync(reports, TestMethodPassed, Console.Out).ConfigureAwait(false);
    }

    // Adds the errors that the test doesn't expect to the reports. Base classes add their own sources.
    internal virtual async Task CollectUnexpectedErrorsAsync(List<string> reports)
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

                var errors = await log.GetUnexpectedErrorsAsync().ConfigureAwait(false);
                if (errors.Count > 0)
                {
                    reports.Add(ServerLog.FormatUnexpectedErrors(log.AppName, errors));
                }
            }
            catch (Exception exception) when (!TestMethodPassed)
            {
                // The test already failed, maybe because the app stopped, so don't hide its failure.
                reports.Add($"Couldn't read the server log of the app '{log.AppName}': {exception.Message}");
            }
        }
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
        try
        {
            if (ArtifactManager.ShouldSaveArtifacts() && diagnosticServers.Length > 0)
            {
                try
                {
                    var directory = ArtifactManager.CreateArtifactDirectory("server-output");
                    var paths = diagnosticServers
                        .SelectMany(server => server.WriteCapturedOutputTo(directory))
                        .ToList();
                    paths.AddRange(await WriteServerLogsAsync(directory).ConfigureAwait(false));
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

    // Saves what each app logged since the test started, with the test's own entries marked, for a failed test.
    private async Task<List<string>> WriteServerLogsAsync(string directory)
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
