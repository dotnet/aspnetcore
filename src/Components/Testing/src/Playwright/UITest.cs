// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Playwright;
using System.Linq;
using System.Reflection;

namespace Microsoft.AspNetCore.Components.Testing.Playwright;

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
    private readonly List<ServerInstance> _diagnosticServers = new();
    private readonly HashSet<ServerInstance> _dedicatedServers = new();
    private readonly Dictionary<ServerInstance, ServerLogs?> _serverLogs = new();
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
    /// Starts an application server and automatically captures its output when startup or the test fails.
    /// </summary>
    /// <remarks>
    /// Tests with the same options share an instance, unless the options ask for one that is dedicated to the test
    /// (<see cref="ServerStartOptions.Dedicated"/>), which stops when the test ends.
    /// </remarks>
    /// <typeparam name="TApp">Any public type from the application assembly.</typeparam>
    /// <param name="factory">The assembly-scoped server factory.</param>
    /// <param name="configure">Optional server-start configuration.</param>
    /// <returns>The running server instance.</returns>
    protected Task<ServerInstance> StartServerAsync<TApp>(
        ServerFactory factory,
        Action<ServerStartOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return StartServerCoreAsync<TApp>(factory, configure);
    }

    /// <summary>
    /// Starts an application server with the server factory that the test assembly shares, and automatically captures
    /// its output when startup or the test fails.
    /// </summary>
    /// <remarks>
    /// Tests with the same options share an instance, unless the options ask for one that is dedicated to the test
    /// (<see cref="ServerStartOptions.Dedicated"/>), which stops when the test ends. The shared factory starts with the
    /// first app and stops when the test process exits.
    /// </remarks>
    /// <typeparam name="TApp">Any public type from the application assembly.</typeparam>
    /// <param name="configure">Optional server-start configuration.</param>
    /// <returns>The running server instance.</returns>
    protected Task<ServerInstance> StartServerAsync<TApp>(Action<ServerStartOptions>? configure = null)
        => StartServerCoreAsync<TApp>(factory: null, configure);

    /// <summary>
    /// Starts an application server with <paramref name="options"/> and the server factory that the test assembly
    /// shares, and automatically captures its output when startup or the test fails.
    /// </summary>
    /// <typeparam name="TApp">Any public type from the application assembly.</typeparam>
    /// <param name="options">The options to start the app with.</param>
    /// <returns>The running server instance.</returns>
    protected Task<ServerInstance> StartServerAsync<TApp>(ServerStartOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return StartServerCoreAsync<TApp>(factory: null, target => target.Override(options));
    }

    private async Task<ServerInstance> StartServerCoreAsync<TApp>(
        ServerFactory? factory,
        Action<ServerStartOptions>? configure)
    {
        factory ??= await DefaultServerFactories.GetAsync(GetType().Assembly).ConfigureAwait(false);

        var appName = typeof(TApp).Assembly.GetName().Name
            ?? throw new InvalidOperationException(
                $"Could not determine assembly name for type '{typeof(TApp).FullName}'.");
        var server = await factory.StartServerAsync(appName, options =>
        {
            configure?.Invoke(options);
            if (options.Dedicated)
            {
                options.DedicatedTestSession = TestSessionId;
            }
        }, ArtifactManager).ConfigureAwait(false);

        bool isNewDedicatedServer;
        lock (_disposablesLock)
        {
            _diagnosticServers.Add(server);
            isNewDedicatedServer = server.IsDedicated && _dedicatedServers.Add(server);
        }

        if (isNewDedicatedServer)
        {
            // Stops after the artifacts of a failed test include its output and log.
            RegisterForDisposal(server);
        }

        await StartServerLogAsync(server).ConfigureAwait(false);
        return server;
    }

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
    /// <param name="server">An app that the test started.</param>
    /// <param name="name">The name of the lock that the app's code waits for.</param>
    /// <returns>The lock.</returns>
    protected ServerLock GetServerLock(ServerInstance server, string name)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentException.ThrowIfNullOrEmpty(name);

        return RegisterForDisposal(new ServerLock(server, TestSessionId, name));
    }

    /// <summary>
    /// Gets what <paramref name="server"/> logged while the test ran.
    /// </summary>
    /// <remarks>
    /// The log starts when the test starts the app with <c>StartServerAsync</c>, or gets the instance that
    /// already runs. The test fails if the app logs an error for the test's requests that the test doesn't expect (see
    /// <see cref="AllowErrorsAttribute"/>).
    /// </remarks>
    /// <param name="server">An app that the test started.</param>
    /// <param name="scope">
    /// Which entries to read: by default, what the app logged for the test's requests and circuits.
    /// </param>
    /// <returns>The log.</returns>
    protected ServerLog GetServerLog(ServerInstance server, ServerLogScope scope = ServerLogScope.Test)
    {
        ArgumentNullException.ThrowIfNull(server);

        ServerLogs? logs;
        lock (_disposablesLock)
        {
            if (!_serverLogs.TryGetValue(server, out logs))
            {
                throw new InvalidOperationException(
                    $"The test didn't start the app '{server.AppName}'. Start it with {nameof(StartServerAsync)} in the test to read its log.");
            }
        }

        if (logs is null)
        {
            throw new ServerLogUnavailableException(
                $"The app '{server.AppName}' doesn't record a server log. The test infrastructure records it only in apps that " +
                "load its hosting startup, which apps that use WebApplication.CreateSlimBuilder and compiled (Native AOT) harnesses don't.");
        }

        return scope is ServerLogScope.App ? logs.App : logs.Test;
    }

    // Starts the test's view of what the app logs, from now on. Apps without the test infrastructure have no log.
    private async Task StartServerLogAsync(ServerInstance server)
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
        (ServerInstance Server, ServerLog Log)[] logs;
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
        ServerInstance[] diagnosticServers;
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
        KeyValuePair<ServerInstance, ServerLogs>[] logs;
        lock (_disposablesLock)
        {
            logs = _serverLogs
                .Where(entry => entry.Value is not null)
                .Select(entry => new KeyValuePair<ServerInstance, ServerLogs>(entry.Key, entry.Value!))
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

            var path = Path.Combine(directory, $"{server.AppName}-{server.Id}.server-log.txt");
            await File.WriteAllTextAsync(path, text).ConfigureAwait(false);
            paths.Add(path);
        }

        return paths;
    }

    private sealed record ServerLogs(ServerLog Test, ServerLog App);
}
