// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.Components.Infrastructure;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;

namespace Microsoft.AspNetCore.Components.Server.Circuits;

public class CircuitHostTest
{
    private readonly IDataProtectionProvider _ephemeralDataProtectionProvider = new EphemeralDataProtectionProvider();
    private readonly ServerComponentInvocationSequence _invocationSequence = new();

    [Fact]
    public async Task DisposeAsync_DisposesResources()
    {
        // Arrange
        var serviceScope = new Mock<IServiceScope>();
        var remoteRenderer = GetRemoteRenderer();
        var circuitHost = TestCircuitHost.Create(
            serviceScope: new AsyncServiceScope(serviceScope.Object),
            remoteRenderer: remoteRenderer);

        // Act
        await circuitHost.DisposeAsync();

        // Assert
        serviceScope.Verify(s => s.Dispose(), Times.Once());
        Assert.True(remoteRenderer.Disposed);
        Assert.Null(circuitHost.Handle.CircuitHost);
    }

    [Fact]
    public async Task DisposeAsync_DisposesScopeAsynchronouslyIfPossible()
    {
        // Arrange
        var serviceScope = new Mock<IServiceScope>();
        serviceScope
            .As<IAsyncDisposable>()
            .Setup(f => f.DisposeAsync())
            .Returns(new ValueTask(Task.CompletedTask))
            .Verifiable();

        var remoteRenderer = GetRemoteRenderer();
        var circuitHost = TestCircuitHost.Create(
            serviceScope: new AsyncServiceScope(serviceScope.Object),
            remoteRenderer: remoteRenderer);

        // Act
        await circuitHost.DisposeAsync();

        // Assert
        serviceScope.Verify(s => s.Dispose(), Times.Never());
        serviceScope.As<IAsyncDisposable>().Verify(s => s.DisposeAsync(), Times.Once());
        Assert.True(remoteRenderer.Disposed);
        Assert.Null(circuitHost.Handle.CircuitHost);
    }

    [Fact]
    public async Task DisposeAsync_DisposesResourcesAndSilencesException()
    {
        // Arrange
        var serviceScope = new Mock<IServiceScope>();
        var handler = new Mock<CircuitHandler>();
        handler
            .Setup(h => h.OnCircuitClosedAsync(It.IsAny<Circuit>(), It.IsAny<CancellationToken>()))
            .Throws<InvalidTimeZoneException>();
        var remoteRenderer = GetRemoteRenderer();
        var circuitHost = TestCircuitHost.Create(
            serviceScope: new AsyncServiceScope(serviceScope.Object),
            remoteRenderer: remoteRenderer,
            handlers: new[] { handler.Object });

        var throwOnDisposeComponent = new ThrowOnDisposeComponent();
        circuitHost.Renderer.AssignRootComponentId(throwOnDisposeComponent);

        // Act
        await circuitHost.DisposeAsync(); // Does not throw

        // Assert
        Assert.True(throwOnDisposeComponent.DidCallDispose);
        serviceScope.Verify(scope => scope.Dispose(), Times.Once());
        Assert.True(remoteRenderer.Disposed);
    }

    [Fact]
    public async Task DisposeAsync_DisposesRendererWithinSynchronizationContext()
    {
        // Arrange
        var serviceScope = new Mock<IServiceScope>();
        var remoteRenderer = GetRemoteRenderer();
        var circuitHost = TestCircuitHost.Create(
            serviceScope: new AsyncServiceScope(serviceScope.Object),
            remoteRenderer: remoteRenderer);

        var component = new DispatcherComponent(circuitHost.Renderer.Dispatcher);
        circuitHost.Renderer.AssignRootComponentId(component);
        var original = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);

        // Act & Assert
        try
        {
            Assert.Null(SynchronizationContext.Current);
            await circuitHost.DisposeAsync();
            Assert.True(component.Called);
            Assert.Null(SynchronizationContext.Current);
        }
        finally
        {
            // Not sure if the line above messes up the xunit sync context, so just being cautious here.
            SynchronizationContext.SetSynchronizationContext(original);
        }
    }

    [Fact]
    public async Task DisposeAsync_MarksJSRuntimeAsDisconnectedBeforeDisposingRenderer()
    {
        // Arrange
        var serviceScope = new Mock<IServiceScope>();
        var remoteRenderer = GetRemoteRenderer();
        var circuitHost = TestCircuitHost.Create(
            serviceScope: new AsyncServiceScope(serviceScope.Object),
            remoteRenderer: remoteRenderer);

        var component = new PerformJSInteropOnDisposeComponent(circuitHost.JSRuntime);
        circuitHost.Renderer.AssignRootComponentId(component);

        var circuitUnhandledExceptions = new List<UnhandledExceptionEventArgs>();
        circuitHost.UnhandledException += (sender, eventArgs) =>
        {
            circuitUnhandledExceptions.Add(eventArgs);
        };

        // Act
        await circuitHost.DisposeAsync();

        // Assert: Component disposal logic sees the exception
        var componentException = Assert.IsType<JSDisconnectedException>(component.ExceptionDuringDisposeAsync);

        // Assert: Circuit host notifies about the exception
        Assert.Collection(circuitUnhandledExceptions, eventArgs =>
        {
            Assert.Same(componentException, eventArgs.ExceptionObject);
        });
    }

    [Fact]
    public async Task InitializeAsync_InvokesHandlers()
    {
        // Arrange
        var cancellationToken = new CancellationToken();
        var handler1 = new Mock<CircuitHandler>(MockBehavior.Strict);
        var handler2 = new Mock<CircuitHandler>(MockBehavior.Strict);
        var sequence = new MockSequence();

        SetupMockInboundActivityHandlers(sequence, handler1, handler2);

        handler1
            .InSequence(sequence)
            .Setup(h => h.OnCircuitOpenedAsync(It.IsAny<Circuit>(), cancellationToken))
            .Returns(Task.CompletedTask)
            .Verifiable();

        handler2
            .InSequence(sequence)
            .Setup(h => h.OnCircuitOpenedAsync(It.IsAny<Circuit>(), cancellationToken))
            .Returns(Task.CompletedTask)
            .Verifiable();

        handler1
            .InSequence(sequence)
            .Setup(h => h.OnConnectionUpAsync(It.IsAny<Circuit>(), cancellationToken))
            .Returns(Task.CompletedTask)
            .Verifiable();

        handler2
            .InSequence(sequence)
            .Setup(h => h.OnConnectionUpAsync(It.IsAny<Circuit>(), cancellationToken))
            .Returns(Task.CompletedTask)
            .Verifiable();

        var circuitHost = TestCircuitHost.Create(handlers: new[] { handler1.Object, handler2.Object });

        // Act
        await circuitHost.InitializeAsync(new ProtectedPrerenderComponentApplicationStore(Mock.Of<IDataProtectionProvider>()), default, cancellationToken);

        // Assert
        handler1.VerifyAll();
        handler2.VerifyAll();
    }

    [Fact]
    public async Task InitializeAsync_RendersRootComponentsInParallel()
    {
        // To test that root components are run in parallel, we ensure that each root component
        // finishes rendering (i.e. returns from SetParametersAsync()) only after all other
        // root components have started rendering. If the root components were rendered
        // sequentially, the 1st component would get stuck rendering forever because the
        // 2nd component had not yet started rendering. We call RenderInParallelComponent.Setup()
        // to configure how many components will be rendered in advance so that each component
        // can be assigned a TaskCompletionSource and await the same array of tasks. A timeout
        // is configured for circuitHost.InitializeAsync() so that the test can fail rather than
        // hang forever.

        // Arrange
        var componentCount = 3;
        var initializeTimeout = TimeSpan.FromMilliseconds(5000);
        var cancellationToken = new CancellationToken();
        var serviceScope = new Mock<IServiceScope>();
        var descriptors = new List<ComponentDescriptor>();
        RenderInParallelComponent.Setup(componentCount);
        for (var i = 0; i < componentCount; i++)
        {
            descriptors.Add(new()
            {
                ComponentType = typeof(RenderInParallelComponent),
                Parameters = ParameterView.Empty,
                Sequence = 0
            });
        }
        var circuitHost = TestCircuitHost.Create(
            serviceScope: new AsyncServiceScope(serviceScope.Object),
            descriptors: descriptors);

        // Act
        object initializeException = null;
        circuitHost.UnhandledException += (sender, eventArgs) => initializeException = eventArgs.ExceptionObject;
        var initializeTask = circuitHost.InitializeAsync(new ProtectedPrerenderComponentApplicationStore(Mock.Of<IDataProtectionProvider>()), default, cancellationToken);
        await initializeTask.WaitAsync(initializeTimeout);

        // Assert: This was not reached only because an exception was thrown in InitializeAsync()
        Assert.True(initializeException is null, $"An exception was thrown in {nameof(TestCircuitHost.InitializeAsync)}(): {initializeException}");
    }

    [Fact]
    public async Task InitializeAsync_ReportsOwnAsyncExceptions()
    {
        // Arrange
        var handler = new Mock<CircuitHandler>(MockBehavior.Strict);
        var tcs = new TaskCompletionSource();
        var reportedErrors = new List<UnhandledExceptionEventArgs>();
        var sink = new TestSink();
        var loggerFactory = new TestLoggerFactory(sink, enabled: true);
        var logger = loggerFactory.CreateLogger<CircuitHost>();

        SetupMockInboundActivityHandler(handler);

        handler
            .Setup(h => h.OnCircuitOpenedAsync(It.IsAny<Circuit>(), It.IsAny<CancellationToken>()))
            .Returns(tcs.Task)
            .Verifiable();

        var circuitHost = TestCircuitHost.Create(
            handlers: [handler.Object],
            descriptors: [new ComponentDescriptor()],
            logger: logger);
        circuitHost.UnhandledException += (sender, errorInfo) =>
        {
            Assert.Same(circuitHost, sender);
            reportedErrors.Add(errorInfo);
        };

        // Act
        var initializeAsyncTask = circuitHost.InitializeAsync(new ProtectedPrerenderComponentApplicationStore(Mock.Of<IDataProtectionProvider>()), default, new CancellationToken());

        // Assert: No synchronous exceptions
        handler.VerifyAll();
        Assert.Empty(reportedErrors);

        // Act: Trigger async exception
        var ex = new InvalidTimeZoneException();
        tcs.SetException(ex);

        // Assert: The top-level task still succeeds, because the intended usage
        // pattern is fire-and-forget.
        await initializeAsyncTask;

        // Assert: The async exception was reported via the side-channel
        var aex = Assert.IsType<AggregateException>(reportedErrors.Single().ExceptionObject);
        Assert.Same(ex, aex.InnerExceptions.Single());
        Assert.False(reportedErrors.Single().IsTerminating);

        var log = Assert.Single(sink.Writes, write => write.EventId.Name == "InitializationFailed");
        Assert.Equal(LogLevel.Debug, log.LogLevel);
        Assert.Same(aex, log.Exception);

        var error = Assert.Single(sink.Writes, write => write.LogLevel == LogLevel.Error);
        Assert.Equal("CircuitHandlerFailed", error.EventId.Name);
        Assert.Same(ex, error.Exception);
    }

    [Fact]
    public async Task InitializeAsync_LogsInitialComponentActivationFailureAsError()
    {
        var sink = new TestSink();
        var loggerFactory = new TestLoggerFactory(sink, enabled: true);
        var circuitHost = TestCircuitHost.Create(
            descriptors:
            [
                new ComponentDescriptor
                {
                    ComponentType = typeof(MissingServiceInjectedComponent),
                    Parameters = ParameterView.Empty,
                    Sequence = 0,
                },
            ],
            logger: loggerFactory.CreateLogger<CircuitHost>());

        var evt = await Assert.RaisesAsync<UnhandledExceptionEventArgs>(
            handler => circuitHost.UnhandledException += new UnhandledExceptionEventHandler(handler),
            handler => circuitHost.UnhandledException -= new UnhandledExceptionEventHandler(handler),
            () => circuitHost.InitializeAsync(
                new ProtectedPrerenderComponentApplicationStore(Mock.Of<IDataProtectionProvider>()),
                default,
                CancellationToken.None));

        var exception = Assert.IsType<InvalidOperationException>(evt.Arguments.ExceptionObject);
        Assert.Contains($"There is no registered service of type '{typeof(MissingService).FullName}'.", exception.Message);

        var error = Assert.Single(sink.Writes, write => write.LogLevel == LogLevel.Error);
        Assert.Equal("RootComponentInitializationFailed", error.EventId.Name);
        Assert.Same(exception, error.Exception);
    }

    [Fact]
    public async Task DisposeAsync_InvokesCircuitHandler()
    {
        // Arrange
        var cancellationToken = new CancellationToken();
        var handler1 = new Mock<CircuitHandler>(MockBehavior.Strict);
        var handler2 = new Mock<CircuitHandler>(MockBehavior.Strict);
        var sequence = new MockSequence();

        SetupMockInboundActivityHandlers(sequence, handler1, handler2);

        handler1
            .InSequence(sequence)
            .Setup(h => h.OnConnectionDownAsync(It.IsAny<Circuit>(), cancellationToken))
            .Returns(Task.CompletedTask)
            .Verifiable();

        handler2
            .InSequence(sequence)
            .Setup(h => h.OnConnectionDownAsync(It.IsAny<Circuit>(), cancellationToken))
            .Returns(Task.CompletedTask)
            .Verifiable();

        handler1
            .InSequence(sequence)
            .Setup(h => h.OnCircuitClosedAsync(It.IsAny<Circuit>(), cancellationToken))
            .Returns(Task.CompletedTask)
            .Verifiable();

        handler2
            .InSequence(sequence)
            .Setup(h => h.OnCircuitClosedAsync(It.IsAny<Circuit>(), cancellationToken))
            .Returns(Task.CompletedTask)
            .Verifiable();

        var circuitHost = TestCircuitHost.Create(handlers: new[] { handler1.Object, handler2.Object });

        // Act
        await circuitHost.DisposeAsync();

        // Assert
        handler1.VerifyAll();
        handler2.VerifyAll();
    }

    [Fact]
    public async Task HandleInboundActivityAsync_InvokesCircuitActivityHandlers()
    {
        // Arrange
        var handler1 = new Mock<CircuitHandler>(MockBehavior.Strict);
        var handler2 = new Mock<CircuitHandler>(MockBehavior.Strict);
        var handler3 = new Mock<CircuitHandler>(MockBehavior.Strict);
        var sequence = new MockSequence();

        var asyncLocal1 = new AsyncLocal<bool>();
        var asyncLocal3 = new AsyncLocal<bool>();

        handler3
            .InSequence(sequence)
            .Setup(h => h.CreateInboundActivityHandler(It.IsAny<Func<CircuitInboundActivityContext, Task>>()))
            .Returns((Func<CircuitInboundActivityContext, Task> next) => async (CircuitInboundActivityContext context) =>
            {
                asyncLocal3.Value = true;
                await next(context);
            })
            .Verifiable();

        handler2
            .InSequence(sequence)
            .Setup(h => h.CreateInboundActivityHandler(It.IsAny<Func<CircuitInboundActivityContext, Task>>()))
            .Returns((Func<CircuitInboundActivityContext, Task> next) => next)
            .Verifiable();

        handler1
            .InSequence(sequence)
            .Setup(h => h.CreateInboundActivityHandler(It.IsAny<Func<CircuitInboundActivityContext, Task>>()))
            .Returns((Func<CircuitInboundActivityContext, Task> next) => async (CircuitInboundActivityContext context) =>
            {
                asyncLocal1.Value = true;
                await next(context);
            })
            .Verifiable();

        var circuitHost = TestCircuitHost.Create(handlers: new[] { handler1.Object, handler2.Object, handler3.Object });
        var asyncLocal1ValueInHandler = false;
        var asyncLocal3ValueInHandler = false;

        // Act
        await circuitHost.HandleInboundActivityAsync(() =>
        {
            asyncLocal1ValueInHandler = asyncLocal1.Value;
            asyncLocal3ValueInHandler = asyncLocal3.Value;
            return Task.CompletedTask;
        });

        // Assert
        handler1.VerifyAll();
        handler2.VerifyAll();
        handler3.VerifyAll();

        Assert.False(asyncLocal1.Value);
        Assert.False(asyncLocal3.Value);

        Assert.True(asyncLocal1ValueInHandler);
        Assert.True(asyncLocal3ValueInHandler);
    }

    [Fact]
    public async Task HandleInboundActivityAsync_InvokesHandlerFunc_WhenNoCircuitActivityHandlersAreRegistered()
    {
        // Arrange
        var circuitHost = TestCircuitHost.Create();
        var wasHandlerFuncInvoked = false;

        // Act
        await circuitHost.HandleInboundActivityAsync(() =>
        {
            wasHandlerFuncInvoked = true;
            return Task.CompletedTask;
        });

        // Assert
        Assert.True(wasHandlerFuncInvoked);
    }

    [Fact]
    public async Task SendPersistedStateToClient_WithSuccessfulInvocation_ReturnsTrue()
    {
        // Arrange
        var mockClientProxy = new Mock<ISingleClientProxy>();
        mockClientProxy
            .Setup(c => c.InvokeCoreAsync<bool>(
                "JS.SavePersistedState",
                It.IsAny<object[]>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var client = new CircuitClientProxy(mockClientProxy.Object, "connection-id");
        var circuitHost = TestCircuitHost.Create(clientProxy: client);

        var rootComponents = "mock-root-components";
        var applicationState = "mock-application-state";
        var cancellationToken = new CancellationToken();

        // Act
        var result = await circuitHost.SendPersistedStateToClient(rootComponents, applicationState, cancellationToken);

        // Assert
        Assert.True(result);
        mockClientProxy.Verify(
            c => c.InvokeCoreAsync<bool>(
                "JS.SavePersistedState",
                It.Is<object[]>(args => args[0].Equals(circuitHost.CircuitId.Secret) &&
                                        args[1].Equals(rootComponents) &&
                                        args[2].Equals(applicationState)),
                cancellationToken),
            Times.Once);
    }

    [Fact]
    public async Task SendPersistedStateToClient_WithFailedInvocation_ReturnsFalse()
    {
        // Arrange
        var mockClientProxy = new Mock<ISingleClientProxy>();
        mockClientProxy
            .Setup(c => c.InvokeCoreAsync<bool>(
                "JS.SavePersistedState",
                It.IsAny<object[]>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var client = new CircuitClientProxy(mockClientProxy.Object, "connection-id");
        var circuitHost = TestCircuitHost.Create(clientProxy: client);

        var rootComponents = "mock-root-components";
        var applicationState = "mock-application-state";
        var cancellationToken = new CancellationToken();

        // Act
        var result = await circuitHost.SendPersistedStateToClient(rootComponents, applicationState, cancellationToken);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public async Task SendPersistedStateToClient_WithException_LogsAndReturnsFalse()
    {
        // Arrange
        var expectedException = new InvalidOperationException("Test exception");
        var mockClientProxy = new Mock<ISingleClientProxy>();
        mockClientProxy
            .Setup(c => c.InvokeCoreAsync<bool>(
                "JS.SavePersistedState",
                It.IsAny<object[]>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(expectedException);

        var client = new CircuitClientProxy(mockClientProxy.Object, "connection-id");
        var circuitHost = TestCircuitHost.Create(clientProxy: client);

        var rootComponents = "mock-root-components";
        var applicationState = "mock-application-state";
        var cancellationToken = new CancellationToken();

        // Act
        var result = await circuitHost.SendPersistedStateToClient(rootComponents, applicationState, cancellationToken);

        // Assert
        Assert.False(result);
        mockClientProxy.Verify(
            c => c.InvokeCoreAsync<bool>(
                "JS.SavePersistedState",
                It.IsAny<object[]>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task SendPersistedStateToClient_WithDisconnectedClient_ReturnsFalse()
    {
        // Arrange
        var client = new CircuitClientProxy(); // Creates a disconnected client
        var circuitHost = TestCircuitHost.Create(clientProxy: client);

        var rootComponents = "mock-root-components";
        var applicationState = "mock-application-state";
        var cancellationToken = new CancellationToken();

        // Act & Assert
        Assert.False(await circuitHost.SendPersistedStateToClient(rootComponents, applicationState, cancellationToken));
    }

    private static async Task<CircuitHost> CreateConnectedCircuitHostAsync(
        Mock<ISingleClientProxy> mockProxy = null,
        bool initialize = true)
    {
        var ownsProxy = mockProxy is null;
        mockProxy ??= new Mock<ISingleClientProxy>();

        if (ownsProxy)
        {
            mockProxy
                .Setup(c => c.SendCoreAsync("JS.RequestPause", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
        }

        var client = new CircuitClientProxy(mockProxy.Object, "connection-id");
        var circuitHost = TestCircuitHost.Create(clientProxy: client);

        if (initialize)
        {
            await circuitHost.InitializeAsync(
                new ProtectedPrerenderComponentApplicationStore(new EphemeralDataProtectionProvider()),
                default,
                CancellationToken.None);

            // TestCircuitHost has no descriptors so InitializeAsync skips OnConnectionUpAsync.
            await circuitHost.Renderer.Dispatcher.InvokeAsync(
                () => circuitHost.OnConnectionUpAsync(CancellationToken.None));
        }

        return circuitHost;
    }

    [Fact]
    public async Task AliveConnectedIdle_ReturnsTrueAndSendsMessage()
    {
        var proxy = new Mock<ISingleClientProxy>();
        proxy.Setup(c => c.SendCoreAsync("JS.RequestPause", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
             .Returns(Task.CompletedTask);
        var circuitHost = await CreateConnectedCircuitHostAsync(proxy);

        var result = await circuitHost.RequestPauseAsync(CancellationToken.None);

        Assert.True(result);
        proxy.Verify(c => c.SendCoreAsync("JS.RequestPause",
            It.Is<object[]>(a => a.Length == 0), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ConnectedWhileDispatcherBusy_ReturnsTrueAndSendsMessage()
    {
        var proxy = new Mock<ISingleClientProxy>();
        proxy.Setup(c => c.SendCoreAsync("JS.RequestPause", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
             .Returns(Task.CompletedTask);
        var circuitHost = await CreateConnectedCircuitHostAsync(proxy);

        var tcs = new TaskCompletionSource();
        var dispatcherTask = circuitHost.Renderer.Dispatcher.InvokeAsync(() => tcs.Task);

        var result = await circuitHost.RequestPauseAsync(CancellationToken.None);

        Assert.True(result);
        proxy.Verify(c => c.SendCoreAsync("JS.RequestPause",
            It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Once);

        tcs.SetResult();
        await dispatcherTask;
    }

    [Fact]
    public async Task PauseWhileAsyncHandlerSuspended_NoUnobservedExceptions()
    {
        var proxy = new Mock<ISingleClientProxy>();
        proxy.Setup(c => c.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
             .Returns(Task.CompletedTask);
        var circuitHost = await CreateConnectedCircuitHostAsync(proxy);

        var unhandledExceptions = new List<Exception>();
        circuitHost.UnhandledException += (_, e) =>
            unhandledExceptions.Add((Exception)e.ExceptionObject);

        // Simulate an async event handler that suspends at an await point.
        var asyncWorkTcs = new TaskCompletionSource();
        var handlerStarted = new TaskCompletionSource();
        var handlerTask = circuitHost.Renderer.Dispatcher.InvokeAsync(async () =>
        {
            handlerStarted.SetResult();
            // Simulates: await Http.GetAsync(...) — dispatcher is released here.
            await asyncWorkTcs.Task;
            // This continuation runs after the circuit is disposed.
            // Any attempt to render or use JSRuntime will fail.
        });

        // Wait for the handler to reach the await point.
        await handlerStarted.Task;

        // Pause succeeds — the dispatcher is free (handler is suspended).
        var result = await circuitHost.RequestPauseAsync(CancellationToken.None);
        Assert.True(result);

        // Dispose the circuit (simulating what PauseCircuitAsync does after persistence).
        await circuitHost.DisposeAsync();

        // Release the async work — continuation runs on a disposed circuit.
        asyncWorkTcs.SetResult();

        // Wait for the handler to complete.
        // The continuation should not throw unobserved exceptions.
        await handlerTask;

        Assert.Empty(unhandledExceptions);
    }

    [Fact]
    public async Task PauseFromHandler_PauseMessageSentBeforeRenderBatch()
    {
        var messageOrder = new List<string>();
        var proxy = new Mock<ISingleClientProxy>();
        proxy.Setup(c => c.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
             .Callback((string method, object[] _, CancellationToken _) => messageOrder.Add(method))
             .Returns(Task.CompletedTask);

        var client = new CircuitClientProxy(proxy.Object, "connection-id");
        var remoteRenderer = GetRemoteRenderer();
        var circuitHost = TestCircuitHost.Create(clientProxy: client, remoteRenderer: remoteRenderer);
        await circuitHost.InitializeAsync(
            new ProtectedPrerenderComponentApplicationStore(new EphemeralDataProtectionProvider()),
            default, CancellationToken.None);
        await circuitHost.Renderer.Dispatcher.InvokeAsync(
            () => circuitHost.OnConnectionUpAsync(CancellationToken.None));

        messageOrder.Clear();

        // Simulate an event handler that mutates state and triggers pause.
        await circuitHost.Renderer.Dispatcher.InvokeAsync(async () =>
        {
            // Mutate state — this will cause a render after the handler returns.
            var component = new TestComponent(builder =>
            {
                builder.AddContent(0, "rendered");
            });
            circuitHost.Renderer.AssignRootComponentId(component);

            // Trigger pause — SendCoreAsync("JS.RequestPause") is called NOW.
            await circuitHost.RequestPauseAsync(CancellationToken.None);
        });

        // JS.RequestPause is sent inside the handler.
        // JS.RenderBatch (if sent) comes after the handler completes.
        var pauseIndex = messageOrder.IndexOf("JS.RequestPause");
        Assert.True(pauseIndex >= 0, "JS.RequestPause should have been sent");

        var renderIndex = messageOrder.IndexOf("JS.RenderBatch");
        if (renderIndex >= 0)
        {
            Assert.True(pauseIndex < renderIndex,
                "JS.RequestPause should be sent before JS.RenderBatch");
        }
    }

    [Fact]
    public async Task PauseFromOutside_WhileSyncRenderBlocked_PauseWaitsForRender()
    {
        var renderReleased = false;
        var pauseSentAfterRelease = false;
        var proxy = new Mock<ISingleClientProxy>();
        proxy.Setup(c => c.SendCoreAsync("JS.RequestPause", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
             .Callback(() => pauseSentAfterRelease = renderReleased)
             .Returns(Task.CompletedTask);

        var client = new CircuitClientProxy(proxy.Object, "connection-id");
        var circuitHost = TestCircuitHost.Create(clientProxy: client);
        await circuitHost.InitializeAsync(
            new ProtectedPrerenderComponentApplicationStore(new EphemeralDataProtectionProvider()),
            default, CancellationToken.None);
        await circuitHost.Renderer.Dispatcher.InvokeAsync(
            () => circuitHost.OnConnectionUpAsync(CancellationToken.None));

        // ManualResetEventSlim is used because the callback is synchronous (simulating sync rendering).
        var renderStarted = new ManualResetEventSlim();
        var releaseRender = new ManualResetEventSlim();

        var dispatcherTask = Task.Run(() => circuitHost.Renderer.Dispatcher.InvokeAsync(() =>
        {
            renderStarted.Set();
            releaseRender.Wait();
        }));

        renderStarted.Wait();

        var pauseTask = Task.Run(() => circuitHost.RequestPauseAsync(CancellationToken.None));

        renderReleased = true;
        releaseRender.Set();
        await dispatcherTask;

        var result = await pauseTask;
        Assert.True(result);
        Assert.True(pauseSentAfterRelease, "Pause should be sent after sync render finishes");
    }

    [Fact]
    public async Task DispatchedPause_WhileSyncWorkBlocked_PauseWaitsForSyncWork()
    {
        var syncWorkReleased = false;
        var pauseSentAfterRelease = false;
        var proxy = new Mock<ISingleClientProxy>();
        proxy.Setup(c => c.SendCoreAsync("JS.RequestPause", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
             .Callback(() => pauseSentAfterRelease = syncWorkReleased)
             .Returns(Task.CompletedTask);
        var circuitHost = await CreateConnectedCircuitHostAsync(proxy);

        var syncWorkStarted = new ManualResetEventSlim();
        var releaseSyncWork = new ManualResetEventSlim();

        var dispatcherTask = Task.Run(() => circuitHost.Renderer.Dispatcher.InvokeAsync(() =>
        {
            syncWorkStarted.Set();
            releaseSyncWork.Wait();
        }));

        syncWorkStarted.Wait();

        var pauseTask = Task.Run(() => circuitHost.Renderer.Dispatcher.InvokeAsync(
            async () => await circuitHost.RequestPauseAsync(CancellationToken.None)));

        syncWorkReleased = true;
        releaseSyncWork.Set();
        await dispatcherTask;

        var result = await pauseTask;
        Assert.True(result);
        Assert.True(pauseSentAfterRelease, "Pause should be sent after sync work finishes");
    }

    [Fact]
    public async Task Disposed_ReturnsFalseNoMessage()
    {
        var proxy = new Mock<ISingleClientProxy>();
        var circuitHost = await CreateConnectedCircuitHostAsync(proxy);
        await circuitHost.DisposeAsync();

        Assert.False(await circuitHost.RequestPauseAsync(CancellationToken.None));
        proxy.Verify(c => c.SendCoreAsync(It.IsAny<string>(),
            It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Disconnected_ReturnsFalse()
    {
        var proxy = new Mock<ISingleClientProxy>();
        var client = new CircuitClientProxy(proxy.Object, "connection-id");
        var circuitHost = TestCircuitHost.Create(clientProxy: client);
        await circuitHost.InitializeAsync(
            new ProtectedPrerenderComponentApplicationStore(new EphemeralDataProtectionProvider()),
            default, CancellationToken.None);
        await circuitHost.Renderer.Dispatcher.InvokeAsync(
            () => circuitHost.OnConnectionUpAsync(CancellationToken.None));

        client.SetDisconnected();

        Assert.False(await circuitHost.RequestPauseAsync(CancellationToken.None));
        proxy.Verify(c => c.SendCoreAsync(It.IsAny<string>(),
            It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task NotInitialized_ReturnsFalse()
    {
        var circuitHost = await CreateConnectedCircuitHostAsync(initialize: false);

        Assert.False(await circuitHost.RequestPauseAsync(CancellationToken.None));
    }

    [Fact]
    public async Task AlreadyPausedAndDisposed_ReturnsFalse()
    {
        var circuitHost = await CreateConnectedCircuitHostAsync();
        Assert.True(await circuitHost.RequestPauseAsync(CancellationToken.None));

        await circuitHost.DisposeAsync();

        Assert.False(await circuitHost.RequestPauseAsync(CancellationToken.None));
    }

    [Fact]
    public async Task PauseInProgress_IdempotentReturnsTrue()
    {
        var proxy = new Mock<ISingleClientProxy>();
        proxy.Setup(c => c.SendCoreAsync("JS.RequestPause", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
             .Returns(Task.CompletedTask);
        var circuitHost = await CreateConnectedCircuitHostAsync(proxy);

        Assert.True(await circuitHost.RequestPauseAsync(CancellationToken.None));
        Assert.True(await circuitHost.RequestPauseAsync(CancellationToken.None));

        proxy.Verify(c => c.SendCoreAsync("JS.RequestPause",
            It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task CancelledBeforeSend_ReturnsFalse()
    {
        var circuitHost = await CreateConnectedCircuitHostAsync();

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.False(await circuitHost.RequestPauseAsync(cts.Token));
    }

    [Fact]
    public async Task CancelledAfterSend_ReturnsTrue()
    {
        using var cts = new CancellationTokenSource();
        var proxy = new Mock<ISingleClientProxy>();
        proxy.Setup(c => c.SendCoreAsync("JS.RequestPause", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
             .Returns(Task.CompletedTask);
        var circuitHost = await CreateConnectedCircuitHostAsync(proxy);

        var result = await circuitHost.RequestPauseAsync(cts.Token);
        cts.Cancel();

        Assert.True(result);
    }

    [Fact]
    public async Task SendSucceeds_ReturnsTrue_EvenIfClientNeverReceives()
    {
        var circuitHost = await CreateConnectedCircuitHostAsync();

        Assert.True(await circuitHost.RequestPauseAsync(CancellationToken.None));
    }

    [Fact]
    public async Task SendThrows_ReturnsFalse()
    {
        var proxy = new Mock<ISingleClientProxy>();
        proxy.Setup(c => c.SendCoreAsync("JS.RequestPause", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
             .ThrowsAsync(new IOException("Connection reset"));
        var circuitHost = await CreateConnectedCircuitHostAsync(proxy);

        Assert.False(await circuitHost.RequestPauseAsync(CancellationToken.None));
    }

    [Fact]
    public async Task AfterReconnect_SendsOnNewConnection()
    {
        var oldProxy = new Mock<ISingleClientProxy>();
        var newProxy = new Mock<ISingleClientProxy>();
        newProxy.Setup(c => c.SendCoreAsync("JS.RequestPause", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

        var client = new CircuitClientProxy(oldProxy.Object, "old-connection");
        var circuitHost = TestCircuitHost.Create(clientProxy: client);
        await circuitHost.InitializeAsync(
            new ProtectedPrerenderComponentApplicationStore(new EphemeralDataProtectionProvider()),
            default, CancellationToken.None);
        await circuitHost.Renderer.Dispatcher.InvokeAsync(
            () => circuitHost.OnConnectionUpAsync(CancellationToken.None));

        client.Transfer(newProxy.Object, "new-connection");

        Assert.True(await circuitHost.RequestPauseAsync(CancellationToken.None));
        newProxy.Verify(c => c.SendCoreAsync("JS.RequestPause",
            It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Once);
        oldProxy.Verify(c => c.SendCoreAsync(It.IsAny<string>(),
            It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task DisconnectedCache_ReturnsFalse()
    {
        var client = new CircuitClientProxy(Mock.Of<ISingleClientProxy>(), "conn");
        var circuitHost = TestCircuitHost.Create(clientProxy: client);
        await circuitHost.InitializeAsync(
            new ProtectedPrerenderComponentApplicationStore(new EphemeralDataProtectionProvider()),
            default, CancellationToken.None);
        await circuitHost.Renderer.Dispatcher.InvokeAsync(
            () => circuitHost.OnConnectionUpAsync(CancellationToken.None));

        client.SetDisconnected();

        Assert.False(await circuitHost.RequestPauseAsync(CancellationToken.None));
    }

    [Fact]
    public async Task MultipleConcurrentCalls_AllReturnTrue()
    {
        var circuitHost = await CreateConnectedCircuitHostAsync();

        var tasks = Enumerable.Range(0, 10)
            .Select(_ => circuitHost.RequestPauseAsync(CancellationToken.None))
            .ToArray();
        var results = await Task.WhenAll(tasks);

        Assert.All(results, Assert.True);
    }

    [Fact]
    public async Task PauseDisposeRepause_OldRefReturnsFalse()
    {
        var circuitHost = await CreateConnectedCircuitHostAsync();
        Assert.True(await circuitHost.RequestPauseAsync(CancellationToken.None));

        await circuitHost.DisposeAsync();

        Assert.False(await circuitHost.RequestPauseAsync(CancellationToken.None));
    }

    [Fact]
    public async Task StaleReference_ReturnsFalse()
    {
        var circuitHost = await CreateConnectedCircuitHostAsync();
        var circuit = circuitHost.Circuit;
        await circuitHost.DisposeAsync();

        Assert.False(await circuit.RequestCircuitPauseAsync());
    }

    [Fact]
    public async Task DrainMultipleCircuits_AllAccepted()
    {
        var hosts = new List<CircuitHost>();
        for (var i = 0; i < 5; i++)
        {
            hosts.Add(await CreateConnectedCircuitHostAsync());
        }

        var tasks = hosts.Select(h => h.RequestPauseAsync(CancellationToken.None)).ToArray();
        var results = await Task.WhenAll(tasks);

        Assert.All(results, Assert.True);
    }

    [Fact]
    public async Task HostShutdownCancels_ReturnsFalse()
    {
        var tcs = new TaskCompletionSource();
        var proxy = new Mock<ISingleClientProxy>();
        proxy.Setup(c => c.SendCoreAsync("JS.RequestPause", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
             .Returns((string _, object[] _, CancellationToken ct) =>
             {
                 ct.ThrowIfCancellationRequested();
                 return tcs.Task;
             });
        var circuitHost = await CreateConnectedCircuitHostAsync(proxy);

        using var cts = new CancellationTokenSource();
        var pauseTask = circuitHost.RequestPauseAsync(cts.Token);

        cts.Cancel();
        tcs.SetCanceled();

        Assert.False(await pauseTask);
    }

    [Fact]
    public async Task RecoverableRenderingError_StillConnected_ReturnsTrue()
    {
        var circuitHost = await CreateConnectedCircuitHostAsync();

        Assert.True(await circuitHost.RequestPauseAsync(CancellationToken.None));
    }

    [Fact]
    public async Task FatalRenderingError_Disposed_ReturnsFalse()
    {
        var circuitHost = await CreateConnectedCircuitHostAsync();
        await circuitHost.DisposeAsync();

        Assert.False(await circuitHost.RequestPauseAsync(CancellationToken.None));
    }

    // Initialized but OnConnectionUpAsync not yet fired (Blazor Web path without descriptors).
    [Fact]
    public async Task DuringOnCircuitOpenedAsync_ReturnsFalse()
    {
        var proxy = new Mock<ISingleClientProxy>();
        proxy.Setup(c => c.SendCoreAsync("JS.RequestPause", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
             .Returns(Task.CompletedTask);

        var circuitHost = await CreateConnectedCircuitHostAsync(proxy, initialize: false);
        await circuitHost.InitializeAsync(
            new ProtectedPrerenderComponentApplicationStore(new EphemeralDataProtectionProvider()),
            default,
            CancellationToken.None);

        var result = await circuitHost.RequestPauseAsync(CancellationToken.None);
        Assert.False(result);

        proxy.Verify(c => c.SendCoreAsync(It.IsAny<string>(),
            It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ClientUnresponsive_ServerReturnsTrue()
    {
        var circuitHost = await CreateConnectedCircuitHostAsync();

        Assert.True(await circuitHost.RequestPauseAsync(CancellationToken.None));
    }

    [Fact]
    public async Task PublicApi_DelegatesToCircuitHost_Connected()
    {
        var proxy = new Mock<ISingleClientProxy>();
        proxy.Setup(c => c.SendCoreAsync("JS.RequestPause", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
             .Returns(Task.CompletedTask);
        var circuitHost = await CreateConnectedCircuitHostAsync(proxy);

        Assert.True(await circuitHost.Circuit.RequestCircuitPauseAsync());
        proxy.Verify(c => c.SendCoreAsync("JS.RequestPause",
            It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PublicApi_DelegatesToCircuitHost_Disconnected()
    {
        var client = new CircuitClientProxy();
        var circuitHost = TestCircuitHost.Create(clientProxy: client);

        Assert.False(await circuitHost.Circuit.RequestCircuitPauseAsync());
    }

    [Fact]
    public async Task CalledFromDispatcher_NoDeadlock_ReturnsTrue()
    {
        var circuitHost = await CreateConnectedCircuitHostAsync();

        var result = await circuitHost.Renderer.Dispatcher.InvokeAsync(
            async () => await circuitHost.Circuit.RequestCircuitPauseAsync());

        Assert.True(result);
    }

    [Fact]
    public async Task CalledFromBackgroundThread_ReturnsTrue()
    {
        var circuitHost = await CreateConnectedCircuitHostAsync();

        var result = await Task.Run(() => circuitHost.Circuit.RequestCircuitPauseAsync());

        Assert.True(result);
    }

    [Fact]
    public async Task UpdateRootComponents_CanAddNewRootComponent()
    {
        // Arrange
        var circuitHost = TestCircuitHost.Create(
            remoteRenderer: GetRemoteRenderer(),
            serviceScope: new ServiceCollection().BuildServiceProvider().CreateAsyncScope());
        var expectedMessage = "Hello, world!";
        Dictionary<string, object> parameters = new()
        {
            [nameof(DynamicallyAddedComponent.Message)] = expectedMessage,
        };

        // Act
        await AddComponentAsync<DynamicallyAddedComponent>(circuitHost, 1, parameters);

        // Assert
        var componentState = ((TestRemoteRenderer)circuitHost.Renderer).GetTestComponentState(0);
        var component = Assert.IsType<DynamicallyAddedComponent>(componentState.Component);
        Assert.Equal(expectedMessage, component.Message);
    }

    [Fact]
    public async Task UpdateRootComponents_LogsInitialComponentActivationFailureAsError()
    {
        // Arrange
        var sink = new TestSink();
        var loggerFactory = new TestLoggerFactory(sink, enabled: true);
        var circuitHost = TestCircuitHost.Create(
            remoteRenderer: GetRemoteRenderer(),
            serviceScope: new ServiceCollection().BuildServiceProvider().CreateAsyncScope(),
            logger: loggerFactory.CreateLogger<CircuitHost>());

        // Act
        var evt = await Assert.RaisesAsync<UnhandledExceptionEventArgs>(
            handler => circuitHost.UnhandledException += new UnhandledExceptionEventHandler(handler),
            handler => circuitHost.UnhandledException -= new UnhandledExceptionEventHandler(handler),
            () => AddComponentAsync<MissingServiceInjectedComponent>(circuitHost, 1));

        // Assert
        var exception = Assert.IsType<InvalidOperationException>(evt.Arguments.ExceptionObject);
        Assert.Contains($"There is no registered service of type '{typeof(MissingService).FullName}'.", exception.Message);

        var error = Assert.Single(sink.Writes, write => write.LogLevel == LogLevel.Error);
        Assert.Equal("RootComponentInitializationFailed", error.EventId.Name);
        Assert.Same(exception, error.Exception);
    }

    [Fact]
    public async Task UpdateRootComponents_CircuitHandlerFailureLogsSingleError()
    {
        var handler = new Mock<CircuitHandler>(MockBehavior.Strict);
        SetupMockInboundActivityHandler(handler);
        handler
            .Setup(h => h.OnCircuitOpenedAsync(It.IsAny<Circuit>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidTimeZoneException());

        var services = new ServiceCollection()
            .AddSingleton(handler.Object)
            .BuildServiceProvider();
        var sink = new TestSink();
        var loggerFactory = new TestLoggerFactory(sink, enabled: true);
        var circuitHost = TestCircuitHost.Create(
            remoteRenderer: GetRemoteRenderer(),
            serviceScope: services.CreateAsyncScope(),
            logger: loggerFactory.CreateLogger<CircuitHost>());

        await Assert.RaisesAsync<UnhandledExceptionEventArgs>(
            callback => circuitHost.UnhandledException += new UnhandledExceptionEventHandler(callback),
            callback => circuitHost.UnhandledException -= new UnhandledExceptionEventHandler(callback),
            () => AddComponentAsync<TestComponent>(circuitHost, 1));

        var error = Assert.Single(sink.Writes, write => write.LogLevel == LogLevel.Error);
        Assert.Equal("CircuitHandlerFailed", error.EventId.Name);

        var wrapper = Assert.Single(sink.Writes, write => write.EventId.Name == "UpdateRootComponentsFailed");
        Assert.Equal(LogLevel.Debug, wrapper.LogLevel);
    }

    [Fact]
    public async Task UpdateRootComponents_InvalidStateTransitionDoesNotLogError()
    {
        var sink = new TestSink();
        var loggerFactory = new TestLoggerFactory(sink, enabled: true);
        var circuitHost = TestCircuitHost.Create(
            descriptors: [new ComponentDescriptor()],
            logger: loggerFactory.CreateLogger<CircuitHost>());

        await Assert.RaisesAsync<UnhandledExceptionEventArgs>(
            callback => circuitHost.UnhandledException += new UnhandledExceptionEventHandler(callback),
            callback => circuitHost.UnhandledException -= new UnhandledExceptionEventHandler(callback),
            () => circuitHost.UpdateRootComponents(
                new RootComponentOperationBatch { BatchId = 1, Operations = [] },
                null,
                isRestore: false,
                CancellationToken.None));

        Assert.DoesNotContain(sink.Writes, write => write.LogLevel == LogLevel.Error);
        var wrapper = Assert.Single(sink.Writes, write => write.EventId.Name == "UpdateRootComponentsFailed");
        Assert.Equal(LogLevel.Debug, wrapper.LogLevel);
    }

    [Fact]
    public async Task UpdateRootComponents_InboundActivityFailureDoesNotLogError()
    {
        var services = new ServiceCollection()
            .AddSingleton<CircuitHandler>(new ThrowingInboundActivityCircuitHandler())
            .BuildServiceProvider();
        var sink = new TestSink();
        var loggerFactory = new TestLoggerFactory(sink, enabled: true);
        var circuitHost = TestCircuitHost.Create(
            remoteRenderer: GetRemoteRenderer(),
            serviceScope: services.CreateAsyncScope(),
            logger: loggerFactory.CreateLogger<CircuitHost>());

        var evt = await Assert.RaisesAsync<UnhandledExceptionEventArgs>(
            callback => circuitHost.UnhandledException += new UnhandledExceptionEventHandler(callback),
            callback => circuitHost.UnhandledException -= new UnhandledExceptionEventHandler(callback),
            () => AddComponentAsync<TestComponent>(circuitHost, 1));

        Assert.IsType<InvalidTimeZoneException>(evt.Arguments.ExceptionObject);
        Assert.DoesNotContain(sink.Writes, write => write.LogLevel == LogLevel.Error);
    }

    [Fact]
    public async Task UpdateRootComponents_CanUpdateExistingRootComponent()
    {
        // Arrange
        var circuitHost = TestCircuitHost.Create(
            remoteRenderer: GetRemoteRenderer(),
            serviceScope: new ServiceCollection().BuildServiceProvider().CreateAsyncScope());
        var componentKey = "mykey";

        await AddComponentAsync<DynamicallyAddedComponent>(circuitHost, 1, null, componentKey);

        var expectedMessage = "Updated message";
        Dictionary<string, object> parameters = new()
        {
            [nameof(DynamicallyAddedComponent.Message)] = expectedMessage,
        };

        // Act
        await UpdateComponentAsync<DynamicallyAddedComponent>(circuitHost, 1, parameters, componentKey);

        // Assert
        var componentState = ((TestRemoteRenderer)circuitHost.Renderer).GetTestComponentState(0);
        var component = Assert.IsType<DynamicallyAddedComponent>(componentState.Component);
        Assert.Equal(expectedMessage, component.Message);
    }

    [Fact]
    public async Task UpdateRootComponents_CanReplaceExistingRootComponent_WhenNoComponentKeyWasSpecified()
    {
        // Arrange
        var circuitHost = TestCircuitHost.Create(
            remoteRenderer: GetRemoteRenderer(),
            serviceScope: new ServiceCollection().BuildServiceProvider().CreateAsyncScope());

        await AddComponentAsync<DynamicallyAddedComponent>(circuitHost, 1);

        var expectedMessage = "Updated message";
        Dictionary<string, object> parameters = new()
        {
            [nameof(DynamicallyAddedComponent.Message)] = expectedMessage,
        };

        // Act
        await UpdateComponentAsync<DynamicallyAddedComponent>(circuitHost, 1, parameters);

        // Assert
        Assert.Throws<ArgumentException>(() =>
            ((TestRemoteRenderer)circuitHost.Renderer).GetTestComponentState(0));
        var componentState = ((TestRemoteRenderer)circuitHost.Renderer).GetTestComponentState(1);
        var component = Assert.IsType<DynamicallyAddedComponent>(componentState.Component);
        Assert.Equal(expectedMessage, component.Message);
    }

    [Fact]
    public async Task UpdateRootComponents_DoesNotUpdateExistingRootComponent_WhenDescriptorComponentTypeDoesNotMatchRootComponentType()
    {
        // Arrange
        var circuitHost = TestCircuitHost.Create(
            remoteRenderer: GetRemoteRenderer(),
            serviceScope: new ServiceCollection().BuildServiceProvider().CreateAsyncScope());

        // Arrange
        var expectedMessage = "Existing message";
        await AddComponentAsync<DynamicallyAddedComponent>(circuitHost, 1, new Dictionary<string, object>()
        {
            [nameof(DynamicallyAddedComponent.Message)] = expectedMessage,
        });

        await AddComponentAsync<TestComponent>(circuitHost, 2, []);
        Assert.IsType<TestComponent>(((TestRemoteRenderer)circuitHost.Renderer).GetTestComponentState(1).Component);

        Dictionary<string, object> parameters = new()
        {
            [nameof(DynamicallyAddedComponent.Message)] = "Updated message",
        };

        // Act
        var evt = await Assert.RaisesAsync<UnhandledExceptionEventArgs>(
            handler => circuitHost.UnhandledException += new UnhandledExceptionEventHandler(handler),
            handler => circuitHost.UnhandledException -= new UnhandledExceptionEventHandler(handler),
            () => UpdateComponentAsync<TestComponent /* Note the incorrect component type */>(circuitHost, 1, parameters));

        // Assert
        var componentState = ((TestRemoteRenderer)circuitHost.Renderer).GetTestComponentState(0);
        var component = Assert.IsType<DynamicallyAddedComponent>(componentState.Component);
        Assert.Equal(expectedMessage, component.Message);

        Assert.NotNull(evt);
        var exception = Assert.IsType<InvalidOperationException>(evt.Arguments.ExceptionObject);
        Assert.Equal("Cannot update components with mismatching types.", exception.Message);
    }

    [Fact]
    public async Task UpdateRootComponents_DoesNotUpdateExistingRootComponent_WhenDescriptorKeyDoesNotMatchOriginalKey()
    {
        // Arrange
        var circuitHost = TestCircuitHost.Create(
            remoteRenderer: GetRemoteRenderer(),
            serviceScope: new ServiceCollection().BuildServiceProvider().CreateAsyncScope());

        // Arrange
        var originalKey = "original_key";
        var expectedMessage = "Existing message";
        await AddComponentAsync<DynamicallyAddedComponent>(circuitHost, 1, new Dictionary<string, object>()
        {
            [nameof(DynamicallyAddedComponent.Message)] = expectedMessage,
        }, originalKey);

        Dictionary<string, object> parameters = new()
        {
            [nameof(DynamicallyAddedComponent.Message)] = "Updated message",
        };

        // Act
        var evt = await Assert.RaisesAsync<UnhandledExceptionEventArgs>(
            handler => circuitHost.UnhandledException += new UnhandledExceptionEventHandler(handler),
            handler => circuitHost.UnhandledException -= new UnhandledExceptionEventHandler(handler),
            () => UpdateComponentAsync<DynamicallyAddedComponent>(circuitHost, 1, parameters, componentKey: "new_key"));

        // Assert
        var componentState = ((TestRemoteRenderer)circuitHost.Renderer).GetTestComponentState(0);
        var component = Assert.IsType<DynamicallyAddedComponent>(componentState.Component);
        Assert.Equal(expectedMessage, component.Message);

        Assert.NotNull(evt);
        var exception = Assert.IsType<InvalidOperationException>(evt.Arguments.ExceptionObject);
        Assert.Equal("Cannot update components with mismatching keys.", exception.Message);
    }

    [Fact]
    public async Task UpdateRootComponents_CanRemoveExistingRootComponent()
    {
        // Arrange
        var circuitHost = TestCircuitHost.Create(
            remoteRenderer: GetRemoteRenderer(),
            serviceScope: new ServiceCollection().BuildServiceProvider().CreateAsyncScope());
        var expectedMessage = "Updated message";

        Dictionary<string, object> parameters = new()
        {
            [nameof(DynamicallyAddedComponent.Message)] = expectedMessage,
        };
        await AddComponentAsync<DynamicallyAddedComponent>(circuitHost, 1, parameters);

        // Act
        await RemoveComponentAsync(circuitHost, 1);

        // Assert
        Assert.Throws<ArgumentException>(() =>
            ((TestRemoteRenderer)circuitHost.Renderer).GetTestComponentState(0));
    }

    [Fact]
    public async Task UpdateRootComponents_ValidatesOperationSequencingDuringValueUpdateRestore()
    {
        // Arrange
        var testRenderer = GetRemoteRenderer();
        var circuitHost = TestCircuitHost.Create(
            remoteRenderer: testRenderer);

        // Set up initial components for subsequent operations
        await AddComponentAsync<DynamicallyAddedComponent>(circuitHost, 0, new Dictionary<string, object>
        {
            [nameof(DynamicallyAddedComponent.Message)] = "Component 0"
        });
        await AddComponentAsync<DynamicallyAddedComponent>(circuitHost, 1, new Dictionary<string, object>
        {
            [nameof(DynamicallyAddedComponent.Message)] = "Component 1"
        });

        Assert.Equal(2, testRenderer.GetOrCreateWebRootComponentManager().GetRootComponents().Count());
        var store = new TestComponentApplicationStore(
            new Dictionary<string, byte[]> { ["test"] = [1, 2, 3] });

        var operations = new RootComponentOperation[]
        {
            new()
            {
                Type = RootComponentOperationType.Add,
                SsrComponentId = 2,
                Marker = CreateMarker(typeof(DynamicallyAddedComponent), "2", new Dictionary<string, object>
                {
                    [nameof(DynamicallyAddedComponent.Message)] = "New Component 2"
                }),
                Descriptor = new(
                    componentType: typeof(DynamicallyAddedComponent),
                    parameters: CreateWebRootComponentParameters(new Dictionary<string, object>
                    {
                        [nameof(DynamicallyAddedComponent.Message)] = "New Component 2"
                    })),
            },

            new()
            {
                Type = RootComponentOperationType.Remove,
                SsrComponentId = 0,
            },

            new()
            {
                Type = RootComponentOperationType.Update,
                SsrComponentId = 1,
                Marker = CreateMarker(typeof(DynamicallyAddedComponent), "1", new Dictionary<string, object>
                {
                    [nameof(DynamicallyAddedComponent.Message)] = "Replaced Component 1"
                }),
                Descriptor = new(
                    componentType: typeof(DynamicallyAddedComponent),
                    parameters: CreateWebRootComponentParameters(new Dictionary<string, object>
                    {
                        [nameof(DynamicallyAddedComponent.Message)] = "Replaced Component 1"
                    })),
            },
        };

        var batch = new RootComponentOperationBatch
        {
            BatchId = 1,
            Operations = operations
        };

        var updateTask = circuitHost.UpdateRootComponents(batch, store, false, CancellationToken.None);
        await store.RestoreStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(2, testRenderer.GetOrCreateWebRootComponentManager().GetRootComponents().Count());
        var dynamicallyAddedComponent1 = Assert.IsType<DynamicallyAddedComponent>(testRenderer.GetTestComponentState(3).Component);
        dynamicallyAddedComponent1.Updated = new ManualResetEvent(false);
        Assert.Equal("Default message", dynamicallyAddedComponent1.Message);
        var dynamicallyAddedComponent2 = Assert.IsType<DynamicallyAddedComponent>(testRenderer.GetTestComponentState(2).Component);
        dynamicallyAddedComponent2.Updated = new ManualResetEvent(false);
        Assert.Equal("Default message", dynamicallyAddedComponent2.Message);
        store.Continue();
        await updateTask;

        dynamicallyAddedComponent1.Updated.WaitOne();
        dynamicallyAddedComponent2.Updated.WaitOne();

        Assert.Equal("Replaced Component 1", Assert.IsType<DynamicallyAddedComponent>(testRenderer.GetTestComponentState(3).Component).Message);
        Assert.Equal("New Component 2", Assert.IsType<DynamicallyAddedComponent>(testRenderer.GetTestComponentState(2).Component).Message);

        Assert.Equal(2, testRenderer.GetOrCreateWebRootComponentManager().GetRootComponents().Count());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(true, true, true)]
    public async Task UpdateRootComponents_KeyedParametersCancelInitialWork(bool hasInitialState, bool hasUpdateState, bool hasInterveningState = false)
    {
        var state = new ParameterCancellationState();
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IJSRuntime>(Mock.Of<IJSRuntime>())
            .AddSingleton<ComponentStatePersistenceManager>()
            .AddSingleton(sp => sp.GetRequiredService<ComponentStatePersistenceManager>().State)
            .AddSingleton(state)
            .BuildServiceProvider();
        var renderer = new TestRemoteRenderer(services, Mock.Of<ISingleClientProxy>());
        var host = TestCircuitHost.Create(remoteRenderer: renderer, serviceScope: services.CreateAsyncScope());
        var errors = new List<object>();
        host.UnhandledException += (_, args) => errors.Add(args.ExceptionObject);
        var initialStore = CreateStore();
        if (hasInitialState)
        {
            initialStore.ExistingState.Add("initial", JsonSerializer.SerializeToUtf8Bytes("restored"));
        }
        var initial = AddComponentAsync<ParameterCancellationComponent>(host, 1,
            new() { [nameof(ParameterCancellationComponent.Id)] = 1 }, componentKey: "retained", store: initialStore);
        Task update = Task.CompletedTask;
        Task intervening = Task.CompletedTask;
        try
        {
            await state.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var component = await renderer.Dispatcher.InvokeAsync(() => renderer.GetTestComponentState(0).Component);
            Assert.False(initial.IsCompleted);
            Assert.Equal(hasInitialState ? "restored" : null, state.InitialValue);
            Assert.Empty(initialStore.ExistingState);
            var restoredIds = new List<int>();
            using var subscription = host.Services.GetRequiredService<ComponentStatePersistenceManager>().State.RegisterOnRestoring(
                () => restoredIds.Add(((ParameterCancellationComponent)component).Id),
                new RestoreOptions { AllowUpdates = true });
            if (hasInterveningState)
            {
                var interveningStore = CreateStore();
                interveningStore.ExistingState.Add("intervening", JsonSerializer.SerializeToUtf8Bytes("B"));
                intervening = host.UpdateRootComponents(new() { Operations = [] }, interveningStore, false, CancellationToken.None);
            }
            var parameters = new Dictionary<string, object> { [nameof(ParameterCancellationComponent.Id)] = 2 };
            var updateStore = CreateStore();
            if (hasUpdateState)
            {
                updateStore.ExistingState.Add("initial", JsonSerializer.SerializeToUtf8Bytes("next"));
            }
            update = host.UpdateRootComponents(new()
            {
                Operations =
                [
                    new()
                    {
                        Type = RootComponentOperationType.Update,
                        SsrComponentId = 1,
                        Marker = CreateMarker(typeof(ParameterCancellationComponent), "1", parameters, "retained"),
                        Descriptor = new(typeof(ParameterCancellationComponent), CreateWebRootComponentParameters(parameters)),
                    },
                ],
            }, updateStore, false, CancellationToken.None);

            await state.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await state.UpdatedRender.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Task.WhenAll(initial, intervening, update).WaitAsync(TimeSpan.FromSeconds(10));
            await renderer.Dispatcher.InvokeAsync(() =>
            {
                Assert.Same(component, renderer.GetTestComponentState(0).Component);
                Assert.Equal(2, state.RenderedId);
                Assert.Null(state.ValueDuringParameterUpdate);
                Assert.Empty(updateStore.ExistingState);
                Assert.Contains(2, restoredIds);
                Assert.Empty(errors);
            });
        }
        finally
        {
            await host.DisposeAsync();
            await Task.WhenAll(initial, intervening, update).WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task UpdateRootComponents_DeferredKeyedRendersKeepTheirBatchParameters()
    {
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IJSRuntime>(Mock.Of<IJSRuntime>())
            .AddSingleton<ComponentStatePersistenceManager>()
            .AddSingleton(sp => sp.GetRequiredService<ComponentStatePersistenceManager>().State)
            .BuildServiceProvider();
        var renderer = new TestRemoteRenderer(services, Mock.Of<ISingleClientProxy>());
        var host = TestCircuitHost.Create(remoteRenderer: renderer, serviceScope: services.CreateAsyncScope());
        var errors = new List<object>();
        host.UnhandledException += (_, args) => errors.Add(args.ExceptionObject);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var initial = host.UpdateRootComponents(new()
        {
            Operations = [CreateGatedAddOperation(0, release.Task, entered, new())],
        }, CreateStore(), false, CancellationToken.None);
        Task added = Task.CompletedTask;
        Task updated = Task.CompletedTask;
        var addStore = CreateStore();
        addStore.ExistingState.Add("token", JsonSerializer.SerializeToUtf8Bytes("B token"));
        var updateStore = CreateStore();
        updateStore.ExistingState.Add("token", JsonSerializer.SerializeToUtf8Bytes("C token"));
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await renderer.Dispatcher.InvokeAsync(() =>
            {
                added = host.UpdateRootComponents(new()
                {
                    Operations = [CreateAddOperation<BatchParameterComponent>(1,
                        new() { [nameof(BatchParameterComponent.Message)] = "B" }, "retained")],
                }, addStore, false, CancellationToken.None);
                var parameters = new Dictionary<string, object> { [nameof(BatchParameterComponent.Message)] = "C" };
                updated = host.UpdateRootComponents(new()
                {
                    Operations =
                    [
                        new()
                        {
                            Type = RootComponentOperationType.Update,
                            SsrComponentId = 1,
                            Marker = CreateMarker(typeof(BatchParameterComponent), "1", parameters, "retained"),
                            Descriptor = new(typeof(BatchParameterComponent), CreateWebRootComponentParameters(parameters)),
                        },
                    ],
                }, updateStore, false, CancellationToken.None);
                Assert.Equal(2, renderer.GetOrCreateWebRootComponentManager().GetRootComponents().Count());
                Assert.Throws<ArgumentException>(() => renderer.GetTestComponentState(1));
                Assert.False(initial.IsCompleted);
                Assert.False(added.IsCompleted);
                Assert.False(updated.IsCompleted);
            });
            release.SetResult();
            await Task.WhenAll(initial, added, updated).WaitAsync(TimeSpan.FromSeconds(10));
            await renderer.Dispatcher.InvokeAsync(() =>
            {
                var component = Assert.IsType<BatchParameterComponent>(renderer.GetTestComponentState(1).Component);
                Assert.Equal(new[] { ("B", "B token"), ("C", "C token") }, component.Observations);
                Assert.Equal("C", component.Message);
                Assert.Empty(addStore.ExistingState);
                Assert.Empty(updateStore.ExistingState);
                Assert.Empty(errors);
            });
        }
        finally
        {
            release.TrySetResult();
            await Task.WhenAll(initial, added, updated).WaitAsync(TimeSpan.FromSeconds(10));
            await host.DisposeAsync();
        }
    }

    [Fact]
    public async Task UpdateRootComponents_StateFreeKeyedUpdateWaitsForEarlierRestore()
    {
        var renderer = GetRemoteRenderer();
        var host = TestCircuitHost.Create(remoteRenderer: renderer);
        await AddComponentAsync<DynamicallyAddedComponent>(host, 1,
            new() { [nameof(DynamicallyAddedComponent.Message)] = "initial" }, componentKey: "retained", store: CreateStore());
        var store = new TestComponentApplicationStore(new() { ["unconsumed"] = [1] });
        var restore = Update("restoring", store);
        Task next = Task.CompletedTask;
        var restoreReleased = false;
        try
        {
            await store.RestoreStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            next = Update("latest", CreateStore());
            await renderer.Dispatcher.InvokeAsync(() =>
                Assert.Equal("initial", Assert.IsType<DynamicallyAddedComponent>(renderer.GetTestComponentState(0).Component).Message));
            Assert.False(restore.IsCompleted);
            Assert.False(next.IsCompleted);

            store.Continue();
            restoreReleased = true;
            await Task.WhenAll(restore, next).WaitAsync(TimeSpan.FromSeconds(10));
            await renderer.Dispatcher.InvokeAsync(() =>
                Assert.Equal("latest", Assert.IsType<DynamicallyAddedComponent>(renderer.GetTestComponentState(0).Component).Message));
        }
        finally
        {
            if (!restoreReleased)
            {
                store.Continue();
            }
            await host.DisposeAsync();
            await Task.WhenAll(restore, next).WaitAsync(TimeSpan.FromSeconds(10));
        }

        Task Update(string message, IClearableStore updateStore)
        {
            var parameters = new Dictionary<string, object> { [nameof(DynamicallyAddedComponent.Message)] = message };
            return host.UpdateRootComponents(new()
            {
                Operations =
                [
                    new()
                    {
                        Type = RootComponentOperationType.Update,
                        SsrComponentId = 1,
                        Marker = CreateMarker(typeof(DynamicallyAddedComponent), "1", parameters, "retained"),
                        Descriptor = new(typeof(DynamicallyAddedComponent), CreateWebRootComponentParameters(parameters)),
                    },
                ],
            }, updateStore, false, CancellationToken.None);
        }
    }

    [Fact]
    public async Task UpdateRootComponents_QueuedKeyedUpdateRestoresStateBeforeChildInitialization()
    {
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IJSRuntime>(Mock.Of<IJSRuntime>())
            .AddSingleton<ComponentStatePersistenceManager>()
            .AddSingleton(sp => sp.GetRequiredService<ComponentStatePersistenceManager>().State)
            .BuildServiceProvider();
        var renderer = new TestRemoteRenderer(services, Mock.Of<ISingleClientProxy>());
        var host = TestCircuitHost.Create(remoteRenderer: renderer, serviceScope: services.CreateAsyncScope());
        await AddComponentAsync<StateConsumingParent>(host, 1, componentKey: "retained", store: CreateStore());
        var queuedStore = new TestComponentApplicationStore(new());
        var queued = host.UpdateRootComponents(new() { Operations = [] }, queuedStore, false, CancellationToken.None);
        Task update = Task.CompletedTask;
        var released = false;
        try
        {
            await queuedStore.RestoreStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var parameters = new Dictionary<string, object> { [nameof(StateConsumingParent.ShowChild)] = true };
            var store = CreateStore();
            store.ExistingState.Add("token", JsonSerializer.SerializeToUtf8Bytes("incoming"));
            update = host.UpdateRootComponents(new()
            {
                Operations =
                [
                    new()
                    {
                        Type = RootComponentOperationType.Update,
                        SsrComponentId = 1,
                        Marker = CreateMarker(typeof(StateConsumingParent), "1", parameters, "retained"),
                        Descriptor = new(typeof(StateConsumingParent), CreateWebRootComponentParameters(parameters)),
                    },
                ],
            }, store, false, CancellationToken.None);
            await renderer.Dispatcher.InvokeAsync(() => { });
            Assert.False(update.IsCompleted);

            queuedStore.Continue();
            released = true;
            await Task.WhenAll(queued, update).WaitAsync(TimeSpan.FromSeconds(10));
            await renderer.Dispatcher.InvokeAsync(() =>
                Assert.Equal("incoming", Assert.IsType<StateConsumingChild>(renderer.GetTestComponentState(1).Component).Value));
        }
        finally
        {
            if (!released)
            {
                queuedStore.Continue();
            }
            await Task.WhenAll(queued, update).WaitAsync(TimeSpan.FromSeconds(10));
            await host.DisposeAsync();
        }
    }

    [Fact]
    public async Task UpdateRootComponents_SerializesInitialStateLifetimeThroughQuiescence()
    {
        var renderer = GetRemoteRenderer();
        var circuitHost = TestCircuitHost.Create(remoteRenderer: renderer);
        var state = circuitHost.Services.GetRequiredService<ComponentStatePersistenceManager>().State;
        var existingState = new Dictionary<string, byte[]> { ["untaken"] = JsonSerializer.SerializeToUtf8Bytes("initial") };
        var store = new TestComponentApplicationStore(existingState);
        store.Continue();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var errors = new List<object>();
        circuitHost.UnhandledException += (_, args) => errors.Add(args.ExceptionObject);

        var first = circuitHost.UpdateRootComponents(new()
        {
            Operations = [CreateGatedAddOperation(1, release.Task, entered, rendered)]
        }, store, false, CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var secondStore = new TestComponentApplicationStore(new() { ["next"] = JsonSerializer.SerializeToUtf8Bytes("next") });
        secondStore.Continue();
        var secondRendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = circuitHost.UpdateRootComponents(new()
        {
            Operations = [CreateGatedAddOperation(2, Task.CompletedTask, new(), secondRendered)]
        }, secondStore, false, CancellationToken.None);

        try
        {
            await renderer.Dispatcher.InvokeAsync(() => { });
            Assert.False(first.IsCompleted);
            Assert.False(second.IsCompleted);
            Assert.False(secondRendered.Task.IsCompleted);
            Assert.False(store.Cleared);
            Assert.True(existingState.ContainsKey("untaken"));
        }
        finally
        {
            release.TrySetResult();
            await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));
        }

        await rendered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await secondRendered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(store.Cleared);
        Assert.Empty(existingState);
        Assert.Empty(errors);
        Assert.False(state.TryTakeFromJson<string>("untaken", out _));
    }

    [Fact]
    public async Task UpdateRootComponents_SerializesLaterRestoreThroughStoreClear()
    {
        var renderer = GetRemoteRenderer();
        var circuitHost = TestCircuitHost.Create(remoteRenderer: renderer);
        var initialStore = new TestComponentApplicationStore(new());
        initialStore.Continue();
        await AddComponentAsync<DynamicallyAddedComponent>(circuitHost, 0, store: initialStore);
        var state = circuitHost.Services.GetRequiredService<ComponentStatePersistenceManager>().State;
        var restored = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var subscription = state.RegisterOnRestoring(() =>
        {
            if (state.TryTakeFromJson<string>("untaken", out var value))
            {
                restored.TrySetResult(value);
            }
        }, new RestoreOptions { AllowUpdates = true });
        var store = new TestComponentApplicationStore(new() { ["untaken"] = JsonSerializer.SerializeToUtf8Bytes("later") });
        var nextStore = new TestComponentApplicationStore(new());
        nextStore.Continue();
        var restore = circuitHost.UpdateRootComponents(new() { Operations = [] }, store, false, CancellationToken.None);
        await store.RestoreStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var next = circuitHost.UpdateRootComponents(new() { Operations = [] }, nextStore, false, CancellationToken.None);

        try
        {
            await renderer.Dispatcher.InvokeAsync(() => { });
            Assert.False(restore.IsCompleted);
            Assert.False(store.Cleared);
            Assert.False(next.IsCompleted);
            Assert.False(nextStore.RestoreStarted.Task.IsCompleted);
        }
        finally
        {
            store.Continue();
            await Task.WhenAll(restore, next).WaitAsync(TimeSpan.FromSeconds(10));
        }

        Assert.True(store.Cleared);
        Assert.True(nextStore.Cleared);
        Assert.Equal("later", await restored.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateRootComponents_SkipsQueuedRestoreAndRenderAfterFailureOrDisposal(bool disposeCircuit)
    {
        var renderer = GetRemoteRenderer();
        var proxy = new Mock<ISingleClientProxy>();
        var circuitHost = TestCircuitHost.Create(
            remoteRenderer: renderer,
            clientProxy: new CircuitClientProxy(proxy.Object, "connection"));
        await AddComponentAsync<DynamicallyAddedComponent>(circuitHost, 0);
        var store = new TestComponentApplicationStore(new());
        var nextStore = new TestComponentApplicationStore(new());
        nextStore.Continue();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var errors = new List<object>();
        circuitHost.UnhandledException += (_, args) => errors.Add(args.ExceptionObject);
        var expected = new InvalidOperationException("Restore failed.");
        var first = circuitHost.UpdateRootComponents(new() { BatchId = 1, Operations = [] }, store, false, CancellationToken.None);
        await store.RestoreStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var next = circuitHost.UpdateRootComponents(new()
        {
            BatchId = 2,
            Operations = [CreateGatedAddOperation(1, Task.CompletedTask, entered, rendered)],
        }, nextStore, false, CancellationToken.None);

        try
        {
            await renderer.Dispatcher.InvokeAsync(() => { });
            Assert.False(next.IsCompleted);
            Assert.False(nextStore.RestoreStarted.Task.IsCompleted);
            if (disposeCircuit)
            {
                await circuitHost.DisposeAsync();
                Assert.Null(circuitHost.Handle.CircuitHost);
                Assert.False(next.IsCompleted);
            }
        }
        finally
        {
            if (disposeCircuit)
            {
                store.Continue();
            }
            else
            {
                store.Fail(expected);
            }

            await Task.WhenAll(first, next).WaitAsync(TimeSpan.FromSeconds(10));
        }

        Assert.True(store.Cleared);
        Assert.False(nextStore.RestoreStarted.Task.IsCompleted);
        Assert.True(nextStore.Cleared);
        Assert.False(entered.Task.IsCompleted);
        Assert.False(rendered.Task.IsCompleted);
        if (disposeCircuit)
        {
            Assert.Empty(errors);
        }
        else
        {
            Assert.Same(expected, Assert.Single(errors));
            Assert.Equal(2, renderer.GetOrCreateWebRootComponentManager().GetRootComponents().Count());
        }

        proxy.Verify(c => c.SendCoreAsync("JS.EndUpdateRootComponents", It.Is<object[]>(args => (long)args[0] == 2), It.IsAny<CancellationToken>()), Times.Never);
        proxy.Verify(c => c.SendCoreAsync("JS.EndUpdateRootComponents", It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Exactly(disposeCircuit ? 2 : 1));
        proxy.Verify(c => c.SendCoreAsync("JS.Error", It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Exactly(disposeCircuit ? 0 : 1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateRootComponents_RemovesRootsWhileInitialRenderIsPending(bool addPendingRoot)
    {
        var renderer = GetRemoteRenderer();
        var circuitHost = TestCircuitHost.Create(remoteRenderer: renderer);
        var store = new TestComponentApplicationStore(new());
        store.Continue();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingRendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var nextRendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var errors = new List<object>();
        circuitHost.UnhandledException += (_, args) => errors.Add(args.ExceptionObject);
        var first = circuitHost.UpdateRootComponents(new()
        {
            Operations = [CreateGatedAddOperation(1, release.Task, entered, rendered, disposal: release)]
        }, store, false, CancellationToken.None);
        Task pending = Task.CompletedTask;
        Task next = Task.CompletedTask;

        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (addPendingRoot)
            {
                pending = circuitHost.UpdateRootComponents(new()
                {
                    Operations = [CreateGatedAddOperation(2, Task.CompletedTask, new(), pendingRendered)]
                }, null, false, CancellationToken.None);
                await renderer.Dispatcher.InvokeAsync(() => { });
                Assert.False(pendingRendered.Task.IsCompleted);
            }

            var operations = new List<RootComponentOperation>
            {
                new() { Type = RootComponentOperationType.Remove, SsrComponentId = 1 },
            };
            if (addPendingRoot)
            {
                operations.Add(new() { Type = RootComponentOperationType.Remove, SsrComponentId = 2 });
            }
            operations.Add(CreateGatedAddOperation(3, Task.CompletedTask, new(), nextRendered));
            next = circuitHost.UpdateRootComponents(new()
            {
                Operations = [.. operations]
            }, null, false, CancellationToken.None);

            await Task.WhenAll(first, pending, next).WaitAsync(TimeSpan.FromSeconds(10));
            await nextRendered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(release.Task.IsCompletedSuccessfully);
            Assert.False(rendered.Task.IsCompleted);
            Assert.False(pendingRendered.Task.IsCompleted);
            Assert.True(store.Cleared);
            Assert.Empty(errors);
            Assert.Single(renderer.GetOrCreateWebRootComponentManager().GetRootComponents());
        }
        finally
        {
            release.TrySetResult();
            await Task.WhenAll(first, pending, next).WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateRootComponents_IsolatesReplacementCreationFromPreviousState(bool preserveInstance)
    {
        var renderer = GetRemoteRenderer();
        var circuitHost = TestCircuitHost.Create(remoteRenderer: renderer);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var errors = new List<object>();
        circuitHost.UnhandledException += (_, args) => errors.Add(args.ExceptionObject);
        var first = circuitHost.UpdateRootComponents(new()
        {
            Operations =
            [
                CreateGatedAddOperation(0, release.Task, entered, new()),
                CreateOperation(RootComponentOperationType.Add, "A"),
            ],
        }, null, false, CancellationToken.None);
        Task second = Task.CompletedTask;
        Task third = Task.CompletedTask;
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var original = await renderer.Dispatcher.InvokeAsync(() =>
            Assert.IsType<DynamicallyAddedComponent>(renderer.GetTestComponentState(1).Component));

        try
        {
            second = circuitHost.UpdateRootComponents(new()
            {
                Operations = [CreateOperation(RootComponentOperationType.Update, "B")],
            }, null, false, CancellationToken.None);
            third = circuitHost.UpdateRootComponents(new()
            {
                Operations = [CreateOperation(RootComponentOperationType.Update, "C")],
            }, null, false, CancellationToken.None);

            await renderer.Dispatcher.InvokeAsync(() =>
            {
                Assert.Equal(!preserveInstance, original.WaitForDisposeAsync().IsCompleted);
                Assert.Throws<ArgumentException>(() => renderer.GetTestComponentState(2));
            });
        }
        finally
        {
            release.TrySetResult();
            await Task.WhenAll(first, second, third).WaitAsync(TimeSpan.FromSeconds(10));
        }

        await renderer.Dispatcher.InvokeAsync(() =>
        {
            var current = Assert.IsType<DynamicallyAddedComponent>(
                renderer.GetTestComponentState(preserveInstance ? 1 : 2).Component);
            Assert.Equal("C", current.Message);
            if (preserveInstance)
            {
                Assert.Same(original, current);
            }
            else
            {
                Assert.NotSame(original, current);
            }
        });
        Assert.Empty(errors);

        RootComponentOperation CreateOperation(RootComponentOperationType type, string message)
        {
            var parameters = new Dictionary<string, object> { [nameof(DynamicallyAddedComponent.Message)] = message };
            return new()
            {
                Type = type,
                SsrComponentId = 1,
                Marker = CreateMarker(typeof(DynamicallyAddedComponent), "1", parameters, preserveInstance ? "preserved" : ""),
                Descriptor = new(typeof(DynamicallyAddedComponent), CreateWebRootComponentParameters(parameters)),
            };
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateRootComponents_DoesNotWaitForPreviousAcknowledgment(bool initialBatch)
    {
        var renderer = GetRemoteRenderer();
        var proxy = new Mock<ISingleClientProxy>();
        var circuitHost = TestCircuitHost.Create(
            remoteRenderer: renderer,
            clientProxy: new CircuitClientProxy(proxy.Object, "connection"));
        if (!initialBatch)
        {
            await AddComponentAsync<DynamicallyAddedComponent>(circuitHost, 0);
        }

        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        proxy.Setup(c => c.SendCoreAsync("JS.EndUpdateRootComponents", It.Is<object[]>(args => (long)args[0] == 1), It.IsAny<CancellationToken>()))
            .Callback(() => sending.TrySetResult())
            .Returns(release.Task);
        var store = new TestComponentApplicationStore(new());
        store.Continue();
        var first = circuitHost.UpdateRootComponents(new()
        {
            BatchId = 1,
            Operations = [CreateGatedAddOperation(1, Task.CompletedTask, new(), new())],
        }, store, false, CancellationToken.None);
        Task next = Task.CompletedTask;
        var errors = new List<object>();
        circuitHost.UnhandledException += (_, args) => errors.Add(args.ExceptionObject);

        try
        {
            await sending.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(store.Cleared);
            var nextStore = new TestComponentApplicationStore(new());
            nextStore.Continue();
            var nextRendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            next = circuitHost.UpdateRootComponents(new()
            {
                BatchId = 2,
                Operations =
                [
                    new() { Type = RootComponentOperationType.Remove, SsrComponentId = 1 },
                    CreateGatedAddOperation(2, Task.CompletedTask, new(), nextRendered),
                ],
            }, nextStore, false, CancellationToken.None);

            await next.WaitAsync(TimeSpan.FromSeconds(10));
            await nextRendered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(nextStore.Cleared);
            Assert.False(first.IsCompleted);
            Assert.Empty(errors);
            proxy.Verify(c => c.SendCoreAsync("JS.EndUpdateRootComponents", It.Is<object[]>(args => (long)args[0] == 2), It.IsAny<CancellationToken>()), Times.Once);
        }
        finally
        {
            release.TrySetResult();
            await Task.WhenAll(first, next).WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task UpdateRootComponents_LaterBatchesDoNotWaitForRenderQuiescence()
    {
        var renderer = GetRemoteRenderer();
        var circuitHost = TestCircuitHost.Create(remoteRenderer: renderer);
        var initialStore = new TestComponentApplicationStore(new());
        initialStore.Continue();
        await AddComponentAsync<DynamicallyAddedComponent>(circuitHost, 0, store: initialStore);
        var store = new TestComponentApplicationStore(new());
        store.Continue();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var update = circuitHost.UpdateRootComponents(new()
        {
            Operations = [CreateGatedAddOperation(1, release.Task, entered, rendered)]
        }, store, false, CancellationToken.None);

        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await update.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(store.Cleared);
            Assert.False(rendered.Task.IsCompleted);
            var nextRendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await circuitHost.UpdateRootComponents(new()
            {
                Operations = [CreateGatedAddOperation(2, Task.CompletedTask, new(), nextRendered)]
            }, null, false, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
            await nextRendered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(rendered.Task.IsCompleted);
        }
        finally
        {
            release.TrySetResult();
            await rendered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task UpdateRootComponents_ReportsLaterRestoreFailureOnce(bool includeOperations, bool cancelRestore)
    {
        var renderer = GetRemoteRenderer();
        var proxy = new Mock<ISingleClientProxy>();
        var sink = new TestSink();
        var circuitHost = TestCircuitHost.Create(
            remoteRenderer: renderer,
            clientProxy: new CircuitClientProxy(proxy.Object, "connection"),
            logger: new TestLoggerFactory(sink, enabled: true).CreateLogger<CircuitHost>());
        var initialStore = new TestComponentApplicationStore(new());
        initialStore.Continue();
        await AddComponentAsync<DynamicallyAddedComponent>(circuitHost, 0, store: initialStore);
        var store = new TestComponentApplicationStore(new());
        Exception expected = cancelRestore
            ? new OperationCanceledException("Restore canceled.")
            : new InvalidOperationException("Restore failed.");
        var errors = new List<object>();
        circuitHost.UnhandledException += (_, args) => errors.Add(args.ExceptionObject);
        var original = Assert.IsType<DynamicallyAddedComponent>(renderer.GetTestComponentState(0).Component);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var update = circuitHost.UpdateRootComponents(new()
        {
            Operations = includeOperations
                ? [
                    CreateGatedAddOperation(1, Task.CompletedTask, entered, rendered),
                    new()
                    {
                        Type = RootComponentOperationType.Update,
                        SsrComponentId = 0,
                        Marker = CreateMarker(typeof(DynamicallyAddedComponent), "0"),
                        Descriptor = new(typeof(DynamicallyAddedComponent), CreateWebRootComponentParameters(new Dictionary<string, object>
                        {
                            [nameof(DynamicallyAddedComponent.Message)] = "Updated message",
                        })),
                    },
                ]
                : [],
        }, store, false, CancellationToken.None);
        await store.RestoreStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if (includeOperations)
        {
            await original.WaitForDisposeAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(2, renderer.GetOrCreateWebRootComponentManager().GetRootComponents().Count());
            Assert.Equal("Default message", Assert.IsType<DynamicallyAddedComponent>(renderer.GetTestComponentState(2).Component).Message);
            Assert.False(entered.Task.IsCompleted);
        }

        store.Fail(expected);
        await update.WaitAsync(TimeSpan.FromSeconds(10));
        await renderer.Dispatcher.InvokeAsync(() => { });

        Assert.Same(expected, Assert.Single(errors));
        Assert.True(store.Cleared);
        Assert.False(entered.Task.IsCompleted);
        Assert.False(rendered.Task.IsCompleted);
        if (includeOperations)
        {
            Assert.Equal("Default message", Assert.IsType<DynamicallyAddedComponent>(renderer.GetTestComponentState(2).Component).Message);
        }

        Assert.Same(expected, Assert.Single(sink.Writes, entry => entry.EventId.Name == "UpdateRootComponentsFailed").Exception);
        Assert.Single(sink.Writes, entry => entry.EventId.Name == "UpdateRootComponentsSucceeded");
        proxy.Verify(c => c.SendCoreAsync("JS.Error", It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Once);
        proxy.Verify(c => c.SendCoreAsync("JS.EndUpdateRootComponents", It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UpdateRootComponents_InitialActivationFailurePreventsPauseBeforeQuiescence()
    {
        var renderer = GetRemoteRenderer();
        var sink = new TestSink();
        var host = TestCircuitHost.Create(remoteRenderer: renderer,
            logger: new TestLoggerFactory(sink, enabled: true).CreateLogger<CircuitHost>());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var errors = new List<object>();
        var failureReported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.UnhandledException += (_, args) =>
        {
            errors.Add(args.ExceptionObject);
            failureReported.TrySetResult();
        };
        var initial = host.UpdateRootComponents(new()
        {
            Operations =
            [
                CreateGatedAddOperation(1, release.Task, entered, new(), disposal: release),
                CreateAddOperation<ThrowOnActivationComponent>(2, new()),
            ],
        }, CreateStore(), false, CancellationToken.None);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await failureReported.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Contains("Activation failed.", Assert.Single(errors).ToString());
            Assert.False(release.Task.IsCompleted);
            await renderer.Dispatcher.InvokeAsync(async () =>
            {
                Assert.False(initial.IsCompleted);
                await Assert.ThrowsAsync<InvalidOperationException>(() => host.PrepareForPauseAsync());
            });
        }
        finally
        {
            await host.DisposeAsync();
            release.TrySetResult();
            await initial.WaitAsync(TimeSpan.FromSeconds(10));
        }

        await failureReported.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await renderer.Dispatcher.InvokeAsync(() => { });
        Assert.Single(errors);
        Assert.Single(sink.Writes, entry => entry.EventId.Name == "RootComponentInitializationFailed");
        Assert.Single(sink.Writes, entry => entry.EventId.Name == "UpdateRootComponentsFailed");
    }

    private sealed class ThrowOnActivationComponent : ComponentBase
    {
        public ThrowOnActivationComponent() => throw new InvalidOperationException("Activation failed.");
    }

    [Fact]
    public async Task UpdateRootComponents_InitialValidationFailurePreventsAcknowledgmentAndPersistence()
    {
        var proxy = new Mock<ISingleClientProxy>();
        var options = new CircuitOptions();
        options.RootComponents.MaxJSRootComponents = 1;
        var host = TestCircuitHost.Create(clientProxy: new CircuitClientProxy(proxy.Object, "connection"), options: options);
        var renderer = host.Renderer;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var errors = new List<object>();
        host.UnhandledException += (_, args) => errors.Add(args.ExceptionObject);
        var initial = host.UpdateRootComponents(new()
        {
            BatchId = 1,
            Operations =
            [
                CreateGatedAddOperation(1, release.Task, entered, new(), disposal: release),
                CreateAddOperation<DynamicallyAddedComponent>(2),
            ],
        }, CreateStore(), false, CancellationToken.None);
        var provider = new Mock<ICircuitPersistenceProvider>();
        var persistence = new CircuitPersistenceManager(
            Options.Create(new CircuitOptions()),
            new ServerComponentSerializer(_ephemeralDataProtectionProvider),
            provider.Object,
            _ephemeralDataProtectionProvider);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await renderer.Dispatcher.InvokeAsync(() => { });
            await Assert.ThrowsAsync<InvalidOperationException>(() => persistence.PauseCircuitAsync(host));
            Assert.False(release.Task.IsCompleted);
            proxy.Verify(c => c.SendCoreAsync("JS.EndUpdateRootComponents", It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Never);
            provider.Verify(p => p.PersistCircuitAsync(It.IsAny<CircuitId>(), It.IsAny<PersistedCircuitState>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.Equal("Exceeded the maximum number of allowed server interactive root components.",
                Assert.IsType<InvalidOperationException>(Assert.Single(errors)).Message);
        }
        finally
        {
            await host.DisposeAsync();
            release.TrySetResult();
            await initial.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task UpdateRootComponents_ReportsDetachedAddValidationFailure()
    {
        var sink = new TestSink();
        var circuitHost = TestCircuitHost.Create(
            remoteRenderer: GetRemoteRenderer(),
            logger: new TestLoggerFactory(sink, enabled: true).CreateLogger<CircuitHost>());
        await AddComponentAsync<DynamicallyAddedComponent>(circuitHost, 1);
        var error = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task pause = Task.CompletedTask;
        circuitHost.UnhandledException += (_, args) =>
        {
            pause = circuitHost.Renderer.Dispatcher.InvokeAsync(() => circuitHost.PrepareForPauseAsync());
            error.TrySetResult(args.ExceptionObject);
        };

        await AddComponentAsync<DynamicallyAddedComponent>(circuitHost, 1);

        var exception = Assert.IsType<InvalidOperationException>(await error.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("A root component with SSR component ID 1 already exists.", exception.Message);
        Assert.Same(exception, Assert.Single(sink.Writes, entry => entry.EventId.Name == "UpdateRootComponentsFailed").Exception);
        Assert.DoesNotContain(sink.Writes, entry => entry.LogLevel >= LogLevel.Warning);
        await Assert.ThrowsAsync<InvalidOperationException>(() => pause);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateRootComponents_ReportsOperationFailureBeforeInitialQuiescence(bool failInboundHandler)
    {
        var renderer = GetRemoteRenderer();
        var handler = new Mock<CircuitHandler>();
        var activities = 0;
        var expected = new InvalidOperationException("Inbound activity failed.");
        handler.Setup(h => h.CreateInboundActivityHandler(It.IsAny<Func<CircuitInboundActivityContext, Task>>()))
            .Returns((Func<CircuitInboundActivityContext, Task> next) => context =>
            {
                if (++activities == 2 && failInboundHandler)
                {
                    throw expected;
                }

                return next(context);
            });
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<ComponentStatePersistenceManager>()
            .AddSingleton<CircuitHandler>(handler.Object)
            .BuildServiceProvider();
        var host = TestCircuitHost.Create(remoteRenderer: renderer, serviceScope: services.CreateAsyncScope());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new TestComponentApplicationStore(new() { ["unconsumed"] = [1] });
        store.Continue();
        var errors = new List<object>();
        host.UnhandledException += (_, args) => errors.Add(args.ExceptionObject);
        var initial = host.UpdateRootComponents(new()
        {
            Operations = [CreateGatedAddOperation(1, release.Task, entered, new(), disposal: release)],
        }, store, false, CancellationToken.None);
        Task failed = Task.CompletedTask;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            failed = host.UpdateRootComponents(new()
            {
                Operations = [new() { Type = RootComponentOperationType.Remove, SsrComponentId = 99 }],
            }, null, false, CancellationToken.None);

            await failed.WaitAsync(TimeSpan.FromSeconds(10));
            var error = Assert.IsType<InvalidOperationException>(Assert.Single(errors));
            if (failInboundHandler)
            {
                Assert.Same(expected, error);
            }
            else
            {
                Assert.Equal("No root component exists with SSR component ID 99.", error.Message);
            }
            Assert.False(initial.IsCompleted);
            Assert.False(store.Cleared);
        }
        finally
        {
            await host.DisposeAsync();
            release.TrySetResult();
            await Task.WhenAll(initial, failed).WaitAsync(TimeSpan.FromSeconds(10));
        }

        Assert.True(store.Cleared);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateRootComponents_PreservesInboundContextDuringDeferredActivation(bool replaceRoot)
    {
        var context = new AsyncLocal<string>();
        var handler = new Mock<CircuitHandler>();
        var activities = 0;
        handler.Setup(h => h.CreateInboundActivityHandler(It.IsAny<Func<CircuitInboundActivityContext, Task>>()))
            .Returns((Func<CircuitInboundActivityContext, Task> next) => async activity =>
            {
                context.Value = $"activity-{++activities}";
                await next(activity);
                context.Value = null;
            });
        var services = new ServiceCollection()
            .AddSingleton(context)
            .AddSingleton<IJSRuntime>(Mock.Of<IJSRuntime>())
            .AddTransient(_ => new ActivationContextService(context.Value))
            .AddSingleton<CircuitHandler>(handler.Object)
            .BuildServiceProvider();
        var renderer = new TestRemoteRenderer(services, Mock.Of<ISingleClientProxy>());
        var host = TestCircuitHost.Create(remoteRenderer: renderer, serviceScope: services.CreateAsyncScope());
        if (replaceRoot)
        {
            await AddComponentAsync<ActivationContextComponent>(host, 1, new() { [nameof(ActivationContextComponent.Message)] = "initial" });
            await UpdateComponentAsync<ActivationContextComponent>(host, 1, new() { [nameof(ActivationContextComponent.Message)] = "replacement" });
        }
        else
        {
            await AddComponentAsync<DynamicallyAddedComponent>(host, 0);
            await AddComponentAsync<ActivationContextComponent>(host, 1);
        }

        await renderer.Dispatcher.InvokeAsync(() =>
        {
            var component = Assert.IsType<ActivationContextComponent>(renderer.GetTestComponentState(1).Component);
            Assert.Equal("activity-2", component.FactoryContext);
            Assert.Equal("activity-2", component.ConstructorContext);
            Assert.Equal("activity-2", component.AttachContext);
        });
        Assert.Null(context.Value);
        await host.DisposeAsync();
    }

    [Fact]
    public async Task PauseCircuit_PreservesQueuedRootStateWithoutWaitingForInitialQuiescence()
    {
        var source = CreatePersistenceHost();
        var initialSourceStore = new TestComponentApplicationStore(new());
        initialSourceStore.Continue();
        await AddComponentAsync<PersistentRootComponent>(source.Host, 1, store: initialSourceStore);
        var navigationState = new Dictionary<string, byte[]>();
        await source.Renderer.Dispatcher.InvokeAsync(async () =>
        {
            var component = Assert.IsType<PersistentRootComponent>(source.Renderer.GetTestComponentState(0).Component);
            component.Value = "navigation value";
            await source.Persistence.PersistStateAsync(new TestComponentApplicationStore(navigationState), source.Renderer);
        });
        await source.Host.DisposeAsync();

        var active = CreatePersistenceHost();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var initialStore = new TestComponentApplicationStore(new() { ["unconsumed"] = [1] });
        initialStore.Continue();
        var initial = active.Host.UpdateRootComponents(new()
        {
            Operations = [CreateGatedAddOperation(0, release.Task, entered, new())],
        }, initialStore, false, CancellationToken.None);
        Task navigation = Task.CompletedTask;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var navigationStore = new TestComponentApplicationStore(navigationState);
            navigationStore.Continue();
            navigation = active.Host.UpdateRootComponents(new()
            {
                Operations =
                [
                    new()
                    {
                        Type = RootComponentOperationType.Add,
                        SsrComponentId = 1,
                        Marker = CreateMarker(typeof(PersistentRootComponent), "1"),
                        Descriptor = new(typeof(PersistentRootComponent), WebRootComponentParameters.Empty),
                    },
                    new() { Type = RootComponentOperationType.Remove, SsrComponentId = 0 },
                ],
            }, navigationStore, false, CancellationToken.None);
            await active.Renderer.Dispatcher.InvokeAsync(() => { });
            Assert.False(navigation.IsCompleted);

            PersistedCircuitState snapshot = null;
            var provider = new Mock<ICircuitPersistenceProvider>();
            provider.Setup(p => p.PersistCircuitAsync(It.IsAny<CircuitId>(), It.IsAny<PersistedCircuitState>(), It.IsAny<CancellationToken>()))
                .Callback((CircuitId id, PersistedCircuitState state, CancellationToken cancellation) => snapshot = state)
                .Returns(Task.CompletedTask);
            var persistence = new CircuitPersistenceManager(
                Options.Create(new CircuitOptions()),
                new ServerComponentSerializer(_ephemeralDataProtectionProvider),
                provider.Object,
                _ephemeralDataProtectionProvider);

            await persistence.PauseCircuitAsync(active.Host).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(release.Task.IsCompleted);
            Assert.NotNull(snapshot);
            Assert.Contains(snapshot.ApplicationState.Values, value => JsonSerializer.Deserialize<string>(value) == "navigation value");
            Assert.True(initialStore.Cleared);
            provider.Setup(p => p.RestoreCircuitAsync(active.Host.CircuitId, It.IsAny<CancellationToken>())).ReturnsAsync(snapshot);
            var restored = await persistence.ResumeCircuitAsync(active.Host.CircuitId);
            var marker = Assert.Single(JsonSerializer.Deserialize<Dictionary<int, ComponentMarker>>(restored.RootComponents));
            Assert.Equal(1, marker.Key);
            Assert.True(CreateDeserializer().TryDeserializeWebRootComponentDescriptor(marker.Value, out var descriptor));
            await active.Host.DisposeAsync();

            var resumed = CreatePersistenceHost();
            try
            {
                var store = new TestComponentApplicationStore(new Dictionary<string, byte[]>(restored.ApplicationState));
                store.Continue();
                await resumed.Host.UpdateRootComponents(new()
                {
                    Operations =
                    [
                        new()
                        {
                            Type = RootComponentOperationType.Add,
                            SsrComponentId = 1,
                            Marker = marker.Value,
                            Descriptor = descriptor,
                        },
                    ],
                }, store, isRestore: true, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
                await resumed.Renderer.Dispatcher.InvokeAsync(() =>
                    Assert.Equal("navigation value", Assert.IsType<PersistentRootComponent>(resumed.Renderer.GetTestComponentState(0).Component).Value));
            }
            finally
            {
                await resumed.Host.DisposeAsync();
            }
        }
        finally
        {
            await active.Host.DisposeAsync();
            release.TrySetResult();
            await Task.WhenAll(initial, navigation).WaitAsync(TimeSpan.FromSeconds(10));
        }

        (CircuitHost Host, TestRemoteRenderer Renderer, ComponentStatePersistenceManager Persistence) CreatePersistenceHost()
        {
            var services = new ServiceCollection()
                .AddLogging()
                .AddSingleton<IJSRuntime>(Mock.Of<IJSRuntime>())
                .AddSupplyValueFromPersistentComponentStateProvider()
                .AddSingleton<ComponentStatePersistenceManager>()
                .AddSingleton(sp => sp.GetRequiredService<ComponentStatePersistenceManager>().State)
                .BuildServiceProvider();
            var renderer = new TestRemoteRenderer(services, Mock.Of<ISingleClientProxy>());
            var host = TestCircuitHost.Create(serviceScope: services.CreateAsyncScope(), remoteRenderer: renderer);
            return (host, renderer, services.GetRequiredService<ComponentStatePersistenceManager>());
        }
    }

    private RootComponentOperation CreateGatedAddOperation(int ssrComponentId, Task gate, TaskCompletionSource entered, TaskCompletionSource rendered, TaskCompletionSource disposal = null)
    {
        return new()
        {
            Type = RootComponentOperationType.Add,
            SsrComponentId = ssrComponentId,
            Marker = CreateMarker(typeof(GatedComponent), ssrComponentId.ToString(CultureInfo.InvariantCulture)),
            Descriptor = new(typeof(GatedComponent), new WebRootComponentParameters(ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(GatedComponent.Gate)] = gate,
                [nameof(GatedComponent.Entered)] = entered,
                [nameof(GatedComponent.Rendered)] = rendered,
                [nameof(GatedComponent.Disposal)] = disposal,
            }), [], [])),
        };
    }

    private async Task AddComponentAsync<TComponent>(CircuitHost circuitHost, int ssrComponentId, Dictionary<string, object> parameters = null, string componentKey = "", IClearableStore store = null)
        where TComponent : IComponent
    {
        // Add component
        await circuitHost.UpdateRootComponents(new() { Operations = [CreateAddOperation<TComponent>(ssrComponentId, parameters, componentKey)] }, store, false, CancellationToken.None);
    }

    private RootComponentOperation CreateAddOperation<TComponent>(int ssrComponentId, Dictionary<string, object> parameters = null, string componentKey = "")
        where TComponent : IComponent
        => new()
        {
            Type = RootComponentOperationType.Add,
            SsrComponentId = ssrComponentId,
            Marker = CreateMarker(typeof(TComponent), ssrComponentId.ToString(CultureInfo.InvariantCulture), parameters, componentKey),
            Descriptor = new(
                componentType: typeof(TComponent),
                parameters: CreateWebRootComponentParameters(parameters)),
        };

    private async Task UpdateComponentAsync<TComponent>(CircuitHost circuitHost, int ssrComponentId, Dictionary<string, object> parameters = null, string componentKey = "")
    {
        var updateOperation = new RootComponentOperation
        {
            Type = RootComponentOperationType.Update,
            SsrComponentId = ssrComponentId,
            Marker = CreateMarker(typeof(TComponent), ssrComponentId.ToString(CultureInfo.InvariantCulture), parameters, componentKey),
            Descriptor = new(
                componentType: typeof(TComponent),
                parameters: CreateWebRootComponentParameters(parameters)),
        };

        // Update component
        await circuitHost.UpdateRootComponents(new() { Operations = [updateOperation] }, null, false, CancellationToken.None);
    }

    private async Task RemoveComponentAsync(CircuitHost circuitHost, int ssrComponentId)
    {
        var removeOperation = new RootComponentOperation
        {
            Type = RootComponentOperationType.Remove,
            SsrComponentId = ssrComponentId,
        };

        // Remove component
        await circuitHost.UpdateRootComponents(new() { Operations = [removeOperation] }, null, false, CancellationToken.None);
    }

    private ProtectedPrerenderComponentApplicationStore CreateStore()
    {
        return new ProtectedPrerenderComponentApplicationStore(_ephemeralDataProtectionProvider);
    }

    private ServerComponentDeserializer CreateDeserializer()
    {
        return new ServerComponentDeserializer(_ephemeralDataProtectionProvider, NullLogger<ServerComponentDeserializer>.Instance, new RootTypeCache(), new ComponentParameterDeserializer(NullLogger<ComponentParameterDeserializer>.Instance, new ComponentParametersTypeCache()));
    }

    private static TestRemoteRenderer GetRemoteRenderer()
    {
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddSingleton(new Mock<IJSRuntime>().Object);
        return new TestRemoteRenderer(
            serviceCollection.BuildServiceProvider(),
            Mock.Of<ISingleClientProxy>());
    }

    private static void SetupMockInboundActivityHandlers(MockSequence sequence, params Mock<CircuitHandler>[] circuitHandlers)
    {
        for (var i = circuitHandlers.Length - 1; i >= 0; i--)
        {
            circuitHandlers[i]
                .InSequence(sequence)
                .Setup(h => h.CreateInboundActivityHandler(It.IsAny<Func<CircuitInboundActivityContext, Task>>()))
                .Returns((Func<CircuitInboundActivityContext, Task> next) => next)
                .Verifiable();
        }
    }

    private static void SetupMockInboundActivityHandler(Mock<CircuitHandler> circuitHandler)
    {
        circuitHandler
            .Setup(h => h.CreateInboundActivityHandler(It.IsAny<Func<CircuitInboundActivityContext, Task>>()))
            .Returns((Func<CircuitInboundActivityContext, Task> next) => next)
            .Verifiable();
    }

    private ComponentMarker CreateMarker(Type type, string locationHash, Dictionary<string, object> parameters = null, string componentKey = "")
    {
        var serializer = new ServerComponentSerializer(_ephemeralDataProtectionProvider);
        var key = new ComponentMarkerKey(locationHash, componentKey);
        var marker = ComponentMarker.Create(ComponentMarker.ServerMarkerType, false, key);
        serializer.SerializeInvocation(
            ref marker,
            _invocationSequence,
            type,
            parameters is null ? ParameterView.Empty : ParameterView.FromDictionary(parameters));
        return marker;
    }

    private static WebRootComponentParameters CreateWebRootComponentParameters(IDictionary<string, object> parameters = null)
    {
        if (parameters is null)
        {
            return WebRootComponentParameters.Empty;
        }

        var parameterView = ParameterView.FromDictionary(parameters);
        var (parameterDefinitions, parameterValues) = ComponentParameter.FromParameterView(parameterView);
        for (var i = 0; i < parameterValues.Count; i++)
        {
            // WebRootComponentParameters expects serialized parameter values to be JsonElements.
            var jsonElement = JsonSerializer.SerializeToElement(parameterValues[i]);
            parameterValues[i] = jsonElement;
        }
        return new WebRootComponentParameters(
            parameterView,
            parameterDefinitions.AsReadOnly(),
            parameterValues.AsReadOnly());
    }

    private class TestRemoteRenderer : RemoteRenderer
    {
        public TestRemoteRenderer(IServiceProvider serviceProvider, ISingleClientProxy client)
            : base(
                  serviceProvider,
                  NullLoggerFactory.Instance,
                  new CircuitOptions(),
                  new CircuitClientProxy(client, "connection"),
                  new TestServerComponentDeserializer(),
                  NullLogger.Instance,
                  CreateJSRuntime(new CircuitOptions()),
                  new CircuitJSComponentInterop(new CircuitOptions()))
        {
        }

        public ComponentState GetTestComponentState(int id)
            => base.GetComponentState(id);

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
        }

        private static RemoteJSRuntime CreateJSRuntime(CircuitOptions options)
            => new RemoteJSRuntime(Options.Create(options), Options.Create(new HubOptions<ComponentHub>()), null);
    }

    private sealed class ThrowingInboundActivityCircuitHandler : CircuitHandler
    {
        public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(
            Func<CircuitInboundActivityContext, Task> next)
            => _ => throw new InvalidTimeZoneException();
    }

    private class DispatcherComponent : ComponentBase, IDisposable
    {
        public DispatcherComponent(Dispatcher dispatcher)
        {
            Dispatcher = dispatcher;
        }

        public Dispatcher Dispatcher { get; }
        public bool Called { get; private set; }

        public void Dispose()
        {
            Called = true;
            Assert.Same(Dispatcher, SynchronizationContext.Current);
        }
    }

    private class ThrowOnDisposeComponent : IComponent, IDisposable
    {
        public bool DidCallDispose { get; private set; }
        public void Attach(RenderHandle renderHandle) { }

        public Task SetParametersAsync(ParameterView parameters)
            => Task.CompletedTask;

        public void Dispose()
        {
            DidCallDispose = true;
            throw new InvalidFilterCriteriaException();
        }
    }

    private class RenderInParallelComponent : IComponent, IDisposable
    {
        private static TaskCompletionSource[] _renderTcsArray;
        private static int _instanceCount = 0;

        private readonly int _id;

        public static void Setup(int numComponents)
        {
            if (_instanceCount > 0)
            {
                throw new InvalidOperationException(
                    $"Cannot call '{nameof(Setup)}' when there are still " +
                    $"{nameof(RenderInParallelComponent)} instances active.");
            }

            _renderTcsArray = new TaskCompletionSource[numComponents];

            for (int i = 0; i < _renderTcsArray.Length; i++)
            {
                _renderTcsArray[i] = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        public RenderInParallelComponent()
        {
            if (_instanceCount >= _renderTcsArray.Length)
            {
                throw new InvalidOperationException("Created more test component instances than expected.");
            }

            _id = _instanceCount++;
        }

        public void Attach(RenderHandle renderHandle)
        {
        }

        public async Task SetParametersAsync(ParameterView parameters)
        {
            _renderTcsArray[_id].SetResult();
            await Task.WhenAll(_renderTcsArray.Select(tcs => tcs.Task));
        }

        public void Dispose()
        {
            _instanceCount--;
        }
    }

    private class PerformJSInteropOnDisposeComponent : IComponent, IAsyncDisposable
    {
        private readonly IJSRuntime _js;

        public PerformJSInteropOnDisposeComponent(IJSRuntime jsRuntime)
        {
            _js = jsRuntime ?? throw new ArgumentNullException(nameof(jsRuntime));
        }

        public Exception ExceptionDuringDisposeAsync { get; private set; }

        public void Attach(RenderHandle renderHandle)
        {
        }

        public Task SetParametersAsync(ParameterView parameters)
            => Task.CompletedTask;

        public async ValueTask DisposeAsync()
        {
            try
            {
                await _js.InvokeVoidAsync("SomeJsCleanupCode");
            }
            catch (Exception ex)
            {
                ExceptionDuringDisposeAsync = ex;
                throw;
            }
        }
    }

    private class TestServerComponentDeserializer : IServerComponentDeserializer
    {
        public bool TryDeserializeComponentDescriptorCollection(string serializedComponentRecords, out List<ComponentDescriptor> descriptors)
        {
            descriptors = default;
            return true;
        }

        public bool TryDeserializeRootComponentOperations(string serializedComponentOperations, out RootComponentOperationBatch operationBatch, bool deserializeDescriptors = true)
        {
            operationBatch = default;
            return true;
        }

        public bool TryDeserializeWebRootComponentDescriptor(ComponentMarker record, [NotNullWhen(true)] out WebRootComponentDescriptor result)
        {
            result = default;
            return true;
        }
    }

    private class DynamicallyAddedComponent : IComponent, IDisposable
    {
        private readonly TaskCompletionSource _disposeTcs = new();
        private RenderHandle _renderHandle;

        [Parameter]
        public string Message { get; set; } = "Default message";

        public ManualResetEvent Updated { get; set; }

        private void Render(RenderTreeBuilder builder)
        {
            builder.AddContent(0, Message);
        }

        public void Attach(RenderHandle renderHandle)
        {
            _renderHandle = renderHandle;
        }

        public Task SetParametersAsync(ParameterView parameters)
        {
            if (parameters.TryGetValue<string>(nameof(Message), out var message))
            {
                Message = message;
            }

            TriggerRender();
            Updated?.Set();
            return Task.CompletedTask;
        }

        public void TriggerRender()
        {
            var task = _renderHandle.Dispatcher.InvokeAsync(() => _renderHandle.Render(Render));
            Assert.True(task.IsCompletedSuccessfully);
        }

        public Task WaitForDisposeAsync()
            => _disposeTcs.Task;

        public void Dispose()
        {
            _disposeTcs.SetResult();
        }
    }

    private sealed class MissingServiceInjectedComponent : ComponentBase
    {
        [Inject]
        public MissingService Service { get; set; } = default!;
    }

    private sealed class MissingService;

    [method: ActivatorUtilitiesConstructor]
    private class TestComponent() : IComponent, IHandleAfterRender
    {
        private RenderHandle _renderHandle;
        private readonly RenderFragment _renderFragment = (builder) =>
        {
            builder.OpenElement(0, "my element");
            builder.AddContent(1, "some text");
            builder.CloseElement();
        };

        public TestComponent(RenderFragment renderFragment) : this() => _renderFragment = renderFragment;

        public Action OnAfterRenderComplete { get; set; }

        public void Attach(RenderHandle renderHandle) => _renderHandle = renderHandle;

        public Task OnAfterRenderAsync()
        {
            OnAfterRenderComplete?.Invoke();
            return Task.CompletedTask;
        }

        public Task SetParametersAsync(ParameterView parameters)
        {
            TriggerRender();
            return Task.CompletedTask;
        }

        public void TriggerRender()
        {
            var task = _renderHandle.Dispatcher.InvokeAsync(() => _renderHandle.Render(_renderFragment));
            Assert.True(task.IsCompletedSuccessfully);
        }
    }

    private sealed class ParameterCancellationState
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource UpdatedRender { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int RenderedId { get; set; }
        public string InitialValue { get; set; }
        public string ValueDuringParameterUpdate { get; set; }
    }

    private sealed class ParameterCancellationComponent(ParameterCancellationState state, PersistentComponentState persistentState) : ComponentBase, IDisposable
    {
        private CancellationTokenSource _request;

        [Parameter]
        public int Id { get; set; }

        protected override async Task OnParametersSetAsync()
        {
            if (Id == 2)
            {
                persistentState.TryTakeFromJson<string>("initial", out var value);
                state.ValueDuringParameterUpdate = value;
            }
            _request?.Cancel();
            _request?.Dispose();
            _request = new CancellationTokenSource();
            var request = _request;
            if (Id == 1)
            {
                if (persistentState.TryTakeFromJson<string>("initial", out var value))
                {
                    state.InitialValue = value;
                }
                state.Started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, request.Token);
                }
                catch (OperationCanceledException) when (request.IsCancellationRequested)
                {
                    state.Cancelled.TrySetResult();
                }
            }
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.AddContent(0, Id);
            state.RenderedId = Id;
            if (Id == 2)
            {
                state.UpdatedRender.TrySetResult();
            }
        }

        public void Dispose()
        {
            _request?.Cancel();
            _request?.Dispose();
        }
    }

    private sealed class StateConsumingParent : ComponentBase
    {
        [Parameter]
        public bool ShowChild { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (ShowChild)
            {
                builder.OpenComponent<StateConsumingChild>(0);
                builder.CloseComponent();
            }
        }
    }

    private sealed class StateConsumingChild(PersistentComponentState state) : ComponentBase
    {
        public string Value { get; private set; }

        protected override void OnInitialized()
        {
            state.TryTakeFromJson<string>("token", out var value);
            Value = value;
        }
    }

    private sealed class BatchParameterComponent(PersistentComponentState state) : IComponent
    {
        [Parameter]
        public string Message { get; set; }

        public List<(string Message, string Token)> Observations { get; } = [];

        public void Attach(RenderHandle renderHandle)
        {
        }

        public Task SetParametersAsync(ParameterView parameters)
        {
            parameters.SetParameterProperties(this);
            state.TryTakeFromJson<string>("token", out var token);
            Observations.Add((Message, token));
            return Task.CompletedTask;
        }
    }

    private sealed class PersistentRootComponent : IComponent
    {
        [PersistentState(AllowUpdates = true)]
        public string Value { get; set; }

        public void Attach(RenderHandle renderHandle)
        {
        }

        public Task SetParametersAsync(ParameterView parameters)
        {
            parameters.SetParameterProperties(this);
            Value ??= "default";
            return Task.CompletedTask;
        }
    }

    private sealed record ActivationContextService(string Value);

    private sealed class ActivationContextComponent(AsyncLocal<string> context, ActivationContextService service) : IComponent
    {
        public string FactoryContext { get; } = service.Value;
        public string ConstructorContext { get; } = context.Value;
        public string AttachContext { get; private set; }

        [Parameter]
        public string Message { get; set; }

        public void Attach(RenderHandle renderHandle) => AttachContext = context.Value;

        public Task SetParametersAsync(ParameterView parameters)
        {
            parameters.SetParameterProperties(this);
            return Task.CompletedTask;
        }
    }

    private class GatedComponent : IComponent, IDisposable
    {
        private RenderHandle _renderHandle;
        private bool _disposed;

        [Parameter]
        public Task Gate { get; set; }

        [Parameter]
        public TaskCompletionSource Entered { get; set; }

        [Parameter]
        public TaskCompletionSource Rendered { get; set; }

        [Parameter]
        public TaskCompletionSource Disposal { get; set; }

        public void Attach(RenderHandle renderHandle) => _renderHandle = renderHandle;

        public async Task SetParametersAsync(ParameterView parameters)
        {
            parameters.SetParameterProperties(this);
            Entered.TrySetResult();
            await Gate;
            if (!_disposed)
            {
                _renderHandle.Render(builder =>
                {
                    builder.AddContent(0, "Rendered");
                    Rendered.TrySetResult();
                });
            }
        }

        public void Dispose()
        {
            _disposed = true;
            Disposal?.TrySetResult();
        }
    }

    private class TestComponentApplicationStore(Dictionary<string, byte[]> dictionary) : IPersistentComponentStateStore, IClearableStore
    {
        private readonly TaskCompletionSource _tcs = new();

        public TaskCompletionSource RestoreStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Cleared { get; private set; }
        public bool IsEmpty => dictionary.Count == 0;

        public void Clear()
        {
            Cleared = true;
            dictionary.Clear();
        }

        public async Task<IDictionary<string, byte[]>> GetPersistedStateAsync()
        {
            RestoreStarted.TrySetResult();
            await _tcs.Task;
            return dictionary;
        }

        public Task PersistStateAsync(IReadOnlyDictionary<string, byte[]> state)
        {
            foreach (var (key, value) in state)
            {
                dictionary.Add(key, value);
            }

            return Task.CompletedTask;
        }
        internal void Continue() => _tcs.SetResult();
        internal void Fail(Exception exception) => _tcs.SetException(exception);
    }
}
