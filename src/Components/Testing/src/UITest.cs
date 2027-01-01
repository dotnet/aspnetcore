// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Playwright;
using System.Linq;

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
    private readonly List<ServerInstance> _diagnosticServers = new();
    private readonly HashSet<ServerInstance> _dedicatedServers = new();

    // Identifies the test's dedicated servers, so that no other test gets them.
    private readonly string _dedicatedServerSession = Guid.NewGuid().ToString("N");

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
    /// Stops waiting for the server. Another test that waits for the same server still gets it.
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
    /// Stops waiting for the server. Another test that waits for the same server still gets it.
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
        var factory = await ServerFactories.GetAsync(GetType().Assembly).WaitAsync(cancellationToken).ConfigureAwait(false);

        var appName = typeof(TApp).Assembly.GetName().Name
            ?? throw new InvalidOperationException(
                $"Could not determine assembly name for type '{typeof(TApp).FullName}'.");

        // The start is shared with other tests that start the same server, so cancelling stops only this test's wait.
        var server = await factory.StartServerAsync(appName, options =>
        {
            configure?.Invoke(options);
            if (options.Dedicated)
            {
                options.DedicatedTestSession = _dedicatedServerSession;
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
            // Stops after the artifacts of a failed test include its output.
            RegisterForDisposal(server);
        }

        return server;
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
    protected internal virtual Task CleanupCoreAsync() => Task.CompletedTask;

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
                        .ToArray();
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
}
