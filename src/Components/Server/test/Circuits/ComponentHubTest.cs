// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;

namespace Microsoft.AspNetCore.Components.Server;

public class ComponentHubTest
{
    [Fact]
    public async Task CannotStartMultipleCircuits()
    {
        var (mockClientProxy, hub) = InitializeComponentHub();
        var circuitSecret = await hub.StartCircuit("https://localhost:5000", "https://localhost:5000/subdir", "{}", null);
        Assert.NotNull(circuitSecret);

        var circuit2Secret = await hub.StartCircuit("https://localhost:5000", "https://localhost:5000/subdir", "{}", null);
        Assert.Null(circuit2Secret);

        var errorMessage = "The circuit host '.*?' has already been initialized.";
        mockClientProxy.Verify(m => m.SendCoreAsync("JS.Error", It.Is<object[]>(s => Regex.Match((string)s[0], errorMessage).Success), It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task StartCircuitFailsWithNullData()
    {
        var (mockClientProxy, hub) = InitializeComponentHub();
        var circuitSecret = await hub.StartCircuit(null, null, "foo", null);

        Assert.Null(circuitSecret);
        var errorMessage = "The uris provided are invalid.";
        mockClientProxy.Verify(m => m.SendCoreAsync("JS.Error", new[] { errorMessage }, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task CannotInvokeJSInteropBeforeInitialization()
    {
        var (mockClientProxy, hub) = InitializeComponentHub();

        await hub.BeginInvokeDotNetFromJS("", "", "", 0, "");

        var errorMessage = "Circuit not initialized.";
        mockClientProxy.Verify(m => m.SendCoreAsync("JS.Error", new[] { errorMessage }, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task CannotInvokeJSInteropCallbackCompletionsBeforeInitialization()
    {
        var (mockClientProxy, hub) = InitializeComponentHub();

        await hub.EndInvokeJSFromDotNet(3, true, "[]");

        var errorMessage = "Circuit not initialized.";
        mockClientProxy.Verify(m => m.SendCoreAsync("JS.Error", new[] { errorMessage }, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task CannotInvokeOnRenderCompletedBeforeInitialization()
    {
        var (mockClientProxy, hub) = InitializeComponentHub();

        await hub.OnRenderCompleted(5, null);

        var errorMessage = "Circuit not initialized.";
        mockClientProxy.Verify(m => m.SendCoreAsync("JS.Error", new[] { errorMessage }, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task CannotInvokeOnLocationChangedBeforeInitialization()
    {
        var (mockClientProxy, hub) = InitializeComponentHub();

        await hub.OnLocationChanged("https://localhost:5000/subdir/page", null, false);

        var errorMessage = "Circuit not initialized.";
        mockClientProxy.Verify(m => m.SendCoreAsync("JS.Error", new[] { errorMessage }, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task CannotInvokeOnLocationChangingBeforeInitialization()
    {
        var (mockClientProxy, hub) = InitializeComponentHub();

        await hub.OnLocationChanging(0, "https://localhost:5000/subdir/page", null, false);

        var errorMessage = "Circuit not initialized.";
        mockClientProxy.Verify(m => m.SendCoreAsync("JS.Error", new[] { errorMessage }, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task CannotCallUpdateRootComponentsBeforeInitialization()
    {
        var (mockClientProxy, hub) = InitializeComponentHub();
        await hub.UpdateRootComponents("""{ batchId: 1, operations: [] }""", "");
        var errorMessage = "Circuit not initialized.";
        mockClientProxy.Verify(m => m.SendCoreAsync("JS.Error", new[] { errorMessage }, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task CanCallUpdateRootComponents()
    {
        var called = false;
        var deserializer = new TestServerComponentDeserializer();
        deserializer.OnTryDeserializeTestComponentOperations =
            (serializedComponentOperations, out operationsWithDescriptors, deserializeDescriptors) =>
            {
                called = true;
                operationsWithDescriptors = new RootComponentOperationBatch
                {
                    BatchId = 1,
                    Operations = []
                };
                return true;
            };
        var (mockClientProxy, hub) = InitializeComponentHub(deserializer);
        var circuitSecret = await hub.StartCircuit("https://localhost:5000", "https://localhost:5000/subdir", "[]", null);
        Assert.NotNull(circuitSecret);
        await hub.UpdateRootComponents("""{ batchId: 1, operations: [] }""", "");
        Assert.True(called);
    }

    [Fact]
    public async Task UpdateRootComponents_OperationLimitRejectionDoesNotLogError()
    {
        var deserializer = new TestServerComponentDeserializer();
        deserializer.OnTryDeserializeTestComponentOperations =
            (serializedComponentOperations, out operationsWithDescriptors, deserializeDescriptors) =>
            {
                var key1 = new ComponentMarkerKey("1", "");
                var key2 = new ComponentMarkerKey("2", "");
                operationsWithDescriptors = new RootComponentOperationBatch
                {
                    BatchId = 1,
                    Operations =
                    [
                        new RootComponentOperation
                        {
                            Type = RootComponentOperationType.Add,
                            SsrComponentId = 1,
                            Marker = ComponentMarker.Create(ComponentMarker.ServerMarkerType, prerendered: false, key1),
                            Descriptor = new(typeof(TestComponent), WebRootComponentParameters.Empty),
                        },
                        new RootComponentOperation
                        {
                            Type = RootComponentOperationType.Add,
                            SsrComponentId = 2,
                            Marker = ComponentMarker.Create(ComponentMarker.ServerMarkerType, prerendered: false, key2),
                            Descriptor = new(typeof(TestComponent), WebRootComponentParameters.Empty),
                        },
                    ],
                };
                return true;
            };
        var options = new CircuitOptions();
        options.RootComponents.MaxJSRootComponents = 1;
        var sink = new TestSink();
        var loggerFactory = new TestLoggerFactory(sink, enabled: true);
        var circuitHost = TestCircuitHost.Create(
            logger: loggerFactory.CreateLogger<CircuitHost>(),
            options: options,
            clientProxy: new CircuitClientProxy(Mock.Of<ISingleClientProxy>(), "123"));
        var circuitFactory = new Mock<ICircuitFactory>();
        circuitFactory
            .Setup(factory => factory.CreateCircuitHostAsync(
                It.IsAny<IReadOnlyList<ComponentDescriptor>>(),
                It.IsAny<CircuitClientProxy>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<ClaimsPrincipal>(),
                It.IsAny<IPersistentComponentStateStore>(),
                It.IsAny<ResourceAssetCollection>()))
            .ReturnsAsync(circuitHost);
        var exceptionSource = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        circuitHost.UnhandledException += (_, eventArgs) => exceptionSource.SetResult((Exception)eventArgs.ExceptionObject);
        var (_, hub) = InitializeComponentHub(deserializer, circuitFactory: circuitFactory.Object);
        await hub.StartCircuit("https://localhost:5000", "https://localhost:5000/subdir", "[]", null);

        await hub.UpdateRootComponents("""{"batchId":1,"operations":[]}""", "");
        var exception = await exceptionSource.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("Exceeded the maximum number of allowed server interactive root components.", exception.Message);
        Assert.DoesNotContain(sink.Writes, write => write.LogLevel == LogLevel.Error);
    }

    [Fact]
    public async Task UpdateRootComponents_ResumedCircuitMissingMarkerKeyDoesNotLogError()
    {
        var dataProtectionProvider = new EphemeralDataProtectionProvider();
        var deserializer = new ServerComponentDeserializer(
            dataProtectionProvider,
            NullLogger<ServerComponentDeserializer>.Instance,
            new RootTypeCache(),
            new ComponentParameterDeserializer(
                NullLogger<ComponentParameterDeserializer>.Instance,
                new ComponentParametersTypeCache()));
        var sink = new TestSink();
        var loggerFactory = new TestLoggerFactory(sink, enabled: true);
        var circuitHost = TestCircuitHost.Create(
            logger: loggerFactory.CreateLogger<CircuitHost>(),
            clientProxy: new CircuitClientProxy(Mock.Of<ISingleClientProxy>(), "123"));
        circuitHost.AttachPersistedState(new ResumedPersistedCircuitState
        {
            ApplicationState = ReadOnlyDictionary<string, byte[]>.Empty,
            RootComponentDescriptors = new Dictionary<int, WebRootComponentDescriptor>
            {
                [1] = new(typeof(TestComponent), WebRootComponentParameters.Empty),
            },
        });
        var handleRegistry = new TestCircuitHandleRegistry();
        handleRegistry.SetCircuit(new Dictionary<object, object>(), new object(), circuitHost);
        var exceptionSource = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        circuitHost.UnhandledException += (_, eventArgs) => exceptionSource.SetResult((Exception)eventArgs.ExceptionObject);
        var (_, hub) = InitializeComponentHub(deserializer, handleRegistry);
        var operations = new RootComponentOperationBatch
        {
            BatchId = 1,
            Operations =
            [
                new RootComponentOperation
                {
                    Type = RootComponentOperationType.Add,
                    SsrComponentId = 1,
                    Marker = ComponentMarker.Create(ComponentMarker.ServerMarkerType, prerendered: false, key: null),
                },
            ],
        };
        var serializedOperations = JsonSerializer.Serialize(operations, ServerComponentSerializationSettings.JsonSerializationOptions);

        await hub.UpdateRootComponents(serializedOperations, "");
        var exception = await exceptionSource.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("An invalid component marker key was provided.", exception.Message);
        Assert.DoesNotContain(sink.Writes, write => write.LogLevel == LogLevel.Error);
    }

    [Fact]
    public async Task CanCallUpdateRootComponentsOnResumedCircuit()
    {
        var deserializer = new TestServerComponentDeserializer();
        deserializer.OnTryDeserializeTestComponentOperations =
            (serializedComponentOperations, out operationsWithDescriptors, deserializeDescriptors) =>
            {
                operationsWithDescriptors = new RootComponentOperationBatch
                {
                    BatchId = 1,
                    Operations = []
                };
                return true;
            };

        var handleRegistryMock = new Mock<ICircuitHandleRegistry>();
        CircuitHost lastCircuit = null;
        handleRegistryMock.Setup(m => m.SetCircuit(It.IsAny<IDictionary<object, object>>(), It.IsAny<object>(), It.IsAny<CircuitHost>()))
            .Callback<IDictionary<object, object>, object, CircuitHost>((circuitHandles, circuitKey, circuitHost) =>
            {
                lastCircuit = circuitHost;
            });
        handleRegistryMock.Setup(m => m.GetCircuit(It.IsAny<IDictionary<object, object>>(), It.IsAny<object>()))
            .Returns(() => lastCircuit);
        handleRegistryMock.Setup(m => m.GetCircuitHandle(It.IsAny<IDictionary<object, object>>(), It.IsAny<object>()))
            .Returns(() => lastCircuit.Handle);

        var providerMock = new Mock<ICircuitPersistenceProvider>();
        providerMock.Setup(m => m.RestoreCircuitAsync(It.IsAny<CircuitId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PersistedCircuitState
            {
                RootComponents = [.. """{}"""u8],
                ApplicationState = ReadOnlyDictionary<string, byte[]>.Empty
            });

        var (mockClientProxy, hub) = InitializeComponentHub(deserializer, handleRegistryMock.Object, providerMock.Object);
        var circuitSecret = await hub.StartCircuit("https://localhost:5000", "https://localhost:5000/subdir", "[]", null);
        lastCircuit = null;
        var result = await hub.ResumeCircuit(circuitSecret, "https://localhost:5000", "https://localhost:5000/subdir", "[]", "");
        await hub.UpdateRootComponents("""{ batchId: 1, operations: [] }""", "");
        Assert.False(lastCircuit.HasPendingPersistedCircuitState);
    }

    [Fact]
    public async Task CannotCallResumeCircuitWithInvalidId()
    {
        var (mockClientProxy, hub) = InitializeComponentHub();
        var invalidCircuitId = "invalid-circuit-id";
        var result = await hub.ResumeCircuit(invalidCircuitId, null, null, null, null);
        Assert.Null(result);
    }

    [Fact]
    public async Task CannotResumeConnectedCircuit()
    {
        var (mockClientProxy, hub) = InitializeComponentHub();
        var circuitSecret = await hub.StartCircuit("https://localhost:5000", "https://localhost:5000/subdir", "{}", null);
        Assert.NotNull(circuitSecret);
        var result = await hub.ResumeCircuit(circuitSecret, null, null, null, null);
        Assert.Null(result);
        var errorMessage = "The circuit host '.*?' has already been initialized.";
        mockClientProxy.Verify(m => m.SendCoreAsync("JS.Error", It.Is<object[]>(s => Regex.Match((string)s[0], errorMessage).Success), It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task CannotResumeInvalidUrls()
    {
        var handleRegistryMock = new Mock<ICircuitHandleRegistry>();
        var (mockClientProxy, hub) = InitializeComponentHub(null, handleRegistryMock.Object);
        var circuitSecret = await hub.StartCircuit("https://localhost:5000", "https://localhost:5000/subdir", "{}", null);
        var result = await hub.ResumeCircuit(circuitSecret, null, null, null, null);
        Assert.Null(result);
        var errorMessage = "The uris provided are invalid.";
        mockClientProxy.Verify(m => m.SendCoreAsync("JS.Error", new[] { errorMessage }, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task CannotResumeWithRootComponentsButWithoutAppState(string appState)
    {
        var handleRegistryMock = new Mock<ICircuitHandleRegistry>();
        var (mockClientProxy, hub) = InitializeComponentHub(null, handleRegistryMock.Object);
        var circuitSecret = await hub.StartCircuit("https://localhost:5000", "https://localhost:5000/subdir", "{}", null);
        var result = await hub.ResumeCircuit(circuitSecret, "https://localhost:5000", "https://localhost:5000/subdir", "unused", appState);
        Assert.Null(result);
        var errorMessage = "The application state provided is invalid.";
        mockClientProxy.Verify(m => m.SendCoreAsync("JS.Error", new[] { errorMessage }, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("[]")]
    public async Task CannotResumeWithAppStateButWithoutRootComponents(string rootComponents)
    {
        var handleRegistryMock = new Mock<ICircuitHandleRegistry>();
        var (mockClientProxy, hub) = InitializeComponentHub(null, handleRegistryMock.Object);
        var circuitSecret = await hub.StartCircuit("https://localhost:5000", "https://localhost:5000/subdir", "{}", null);
        var result = await hub.ResumeCircuit(circuitSecret, "https://localhost:5000", "https://localhost:5000/subdir", rootComponents, "app-state");
        Assert.Null(result);
        var errorMessage = "The root components provided are invalid.";
        mockClientProxy.Verify(m => m.SendCoreAsync("JS.Error", new[] { errorMessage }, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task CannotResumeAppWhenPersistedComponentStateIsNotAvailable()
    {
        var handleRegistryMock = new Mock<ICircuitHandleRegistry>();
        var (mockClientProxy, hub) = InitializeComponentHub(null, handleRegistryMock.Object);
        var circuitSecret = await hub.StartCircuit("https://localhost:5000", "https://localhost:5000/subdir", "{}", null);
        var result = await hub.ResumeCircuit(circuitSecret, "https://localhost:5000", "https://localhost:5000/subdir", "[]", "");
        Assert.Null(result);
    }

    [Fact]
    public async Task CanResumeAppWhenPersistedComponentStateIsAvailable()
    {
        var handleRegistryMock = new Mock<ICircuitHandleRegistry>();
        CircuitHost lastCircuit = null;
        handleRegistryMock.Setup(m => m.SetCircuit(It.IsAny<IDictionary<object, object>>(), It.IsAny<object>(), It.IsAny<CircuitHost>()))
            .Callback<IDictionary<object, object>, object, CircuitHost>((circuitHandles, circuitKey, circuitHost) =>
            {
                lastCircuit = circuitHost;
            });
        var providerMock = new Mock<ICircuitPersistenceProvider>();
        providerMock.Setup(m => m.RestoreCircuitAsync(It.IsAny<CircuitId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PersistedCircuitState
            {
                RootComponents = [.. """{}"""u8],
                ApplicationState = ReadOnlyDictionary<string, byte[]>.Empty,
            });

        var (mockClientProxy, hub) = InitializeComponentHub(null, handleRegistryMock.Object, providerMock.Object);
        var circuitSecret = await hub.StartCircuit("https://localhost:5000", "https://localhost:5000/subdir", "{}", null);
        var result = await hub.ResumeCircuit(circuitSecret, "https://localhost:5000", "https://localhost:5000/subdir", "[]", "");
        Assert.NotNull(result);
        Assert.NotEqual(circuitSecret, result);
        Assert.True(lastCircuit.HasPendingPersistedCircuitState);
    }

    [Fact]
    public async Task StartCircuitFailsWithUnresolvedCircuitHandlerDependency_NotifiesClientToCheckServerLogs()
    {
        var circuitFactoryMock = new Mock<ICircuitFactory>();
        circuitFactoryMock
            .Setup(m => m.CreateCircuitHostAsync(
                It.IsAny<IReadOnlyList<ComponentDescriptor>>(),
                It.IsAny<CircuitClientProxy>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<ClaimsPrincipal>(),
                It.IsAny<IPersistentComponentStateStore>(),
                It.IsAny<ResourceAssetCollection>()))
            .ThrowsAsync(new InvalidOperationException("Unable to resolve service for type 'IMyUnresolvedDependency'."));

        var (mockClientProxy, hub) = InitializeComponentHub(circuitFactory: circuitFactoryMock.Object);
        var circuitSecret = await hub.StartCircuit("https://localhost:5000", "https://localhost:5000/subdir", "{}", null);

        Assert.Null(circuitSecret);
        var errorMessage = "The circuit failed to initialize. See the server logs for more information.";
        mockClientProxy.Verify(m => m.SendCoreAsync("JS.Error", new[] { errorMessage }, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task ResumeCircuitFailsWithUnresolvedCircuitHandlerDependency_NotifiesClientToCheckServerLogs()
    {
        var handleRegistryMock = new Mock<ICircuitHandleRegistry>();
        var providerMock = new Mock<ICircuitPersistenceProvider>();
        providerMock.Setup(m => m.RestoreCircuitAsync(It.IsAny<CircuitId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PersistedCircuitState
            {
                RootComponents = [.. """{}"""u8],
                ApplicationState = ReadOnlyDictionary<string, byte[]>.Empty,
            });

        var circuitFactoryMock = new Mock<ICircuitFactory>();
        circuitFactoryMock
            .Setup(m => m.CreateCircuitHostAsync(
                It.IsAny<IReadOnlyList<ComponentDescriptor>>(),
                It.IsAny<CircuitClientProxy>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<ClaimsPrincipal>(),
                It.IsAny<IPersistentComponentStateStore>(),
                It.IsAny<ResourceAssetCollection>()))
            .ThrowsAsync(new InvalidOperationException("Unable to resolve service for type 'IMyUnresolvedDependency'."));

        var (mockClientProxy, hub) = InitializeComponentHub(
            deserializer: null,
            handleRegistry: handleRegistryMock.Object,
            provider: providerMock.Object,
            circuitFactory: circuitFactoryMock.Object);
        var circuitSecret = await hub.StartCircuit("https://localhost:5000", "https://localhost:5000/subdir", "{}", null);
        var result = await hub.ResumeCircuit(circuitSecret, "https://localhost:5000", "https://localhost:5000/subdir", "[]", "");

        Assert.Null(result);
        var errorMessage = "The circuit failed to initialize. See the server logs for more information.";
        mockClientProxy.Verify(m => m.SendCoreAsync("JS.Error", new[] { errorMessage }, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task OnConnectedAsyncReplacesSignalRUserRefreshPolicy()
    {
        var userRefreshFeature = new Mock<IConnectionAuthenticationRefreshFeature>();
        userRefreshFeature.SetupAllProperties();
        userRefreshFeature.Object.OnAuthenticationRefresh = static _ => Task.FromResult(false);
        var (_, hub) = InitializeComponentHub(userRefreshFeature: userRefreshFeature.Object);

        await hub.OnConnectedAsync();

        var callback = userRefreshFeature.Object.OnAuthenticationRefresh;
        Assert.NotNull(callback);
        var context = new AuthenticationRefreshContext
        {
            HttpContext = new DefaultHttpContext(),
            ConnectionId = "123",
            PreviousUser = new ClaimsPrincipal(),
            NewUser = new ClaimsPrincipal(),
            NewExpiration = null,
        };
        Assert.True(await callback(context));
    }

    [Fact]
    public async Task OnAuthenticationRefreshedAsyncUpdatesCircuitUser()
    {
        var authenticationStateProvider = new ServerAuthenticationStateProvider();
        var services = new ServiceCollection()
            .AddSingleton<AuthenticationStateProvider>(authenticationStateProvider)
            .BuildServiceProvider();
        var circuitHost = TestCircuitHost.Create(serviceScope: services.CreateAsyncScope());

        var handleRegistryMock = new Mock<ICircuitHandleRegistry>();
        handleRegistryMock.Setup(m => m.GetCircuit(It.IsAny<IDictionary<object, object>>(), It.IsAny<object>()))
            .Returns(circuitHost);

        var refreshedUser = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, "refreshed-user")],
            "TestAuthType"));
        var (_, hub) = InitializeComponentHub(handleRegistry: handleRegistryMock.Object, user: refreshedUser);

        await hub.OnAuthenticationRefreshedAsync();

        var authenticationState = await authenticationStateProvider.GetAuthenticationStateAsync();
        Assert.Same(refreshedUser, authenticationState.User);
    }

    [Fact]
    public async Task OnAuthenticationRefreshedAsyncWithoutCircuitDoesNotThrow()
    {
        var (_, hub) = InitializeComponentHub();

        await hub.OnAuthenticationRefreshedAsync();
    }

    [Fact]
    public async Task InboundMonitoredHubMethodsReturnBeforeSynchronousWorkCompletes()
    {
        using var gate = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var executionOrder = new List<string>();
        var allCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = new AsyncLocal<string>();
        var handler = new BlockingInboundCircuitHandler(gate, started, executionOrder, expectedCount: 3, allCompleted, operation);
        var circuitHost = TestCircuitHost.Create(handlers: [handler], clientProxy: new CircuitClientProxy(Mock.Of<ISingleClientProxy>(), "123"));
        await circuitHost.InitializeAsync(
            new ProtectedPrerenderComponentApplicationStore(Mock.Of<IDataProtectionProvider>()),
            default,
            CancellationToken.None);
        handler.Arm();

        var handleRegistry = new TestCircuitHandleRegistry();
        handleRegistry.SetCircuit(new Dictionary<object, object>(), new object(), circuitHost);
        var (_, hub) = InitializeComponentHub(handleRegistry: handleRegistry);

        operation.Value = "first interaction";
        try
        {
            // Run on a separate task so a regression to synchronous dispatch fails the timeout instead of hanging this stack.
            var firstCall = Task.Run(() => hub.BeginInvokeDotNetFromJS("1", "TestAssembly", "SyncWork", 0, "[]").AsTask());
            await firstCall.WaitAsync(TimeSpan.FromSeconds(5));
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Second and third hub calls must return while the first synchronous handler is still blocked.
            operation.Value = "location changed";
            await hub.OnLocationChanged("https://localhost:5000/next", null, true);
            operation.Value = "location changing";
            await hub.OnLocationChanging(2, "https://localhost:5000/next", null, true);

            Assert.Single(executionOrder);
        }
        finally
        {
            gate.Set();
        }

        await allCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new[] { "first interaction", "location changed", "location changing" }, executionOrder);
    }

    [Fact]
    public async Task OnRenderCompletedDoesNotOvertakeEarlierQueuedBeginInvokeDotNetFromJS()
    {
        using var gate = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var executionOrder = new List<string>();
        var allCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = new AsyncLocal<string>();
        var handler = new BlockingInboundCircuitHandler(gate, started, executionOrder, expectedCount: 3, allCompleted, operation);
        var circuitHost = TestCircuitHost.Create(handlers: [handler], clientProxy: new CircuitClientProxy(Mock.Of<ISingleClientProxy>(), "123"));
        await circuitHost.InitializeAsync(
            new ProtectedPrerenderComponentApplicationStore(Mock.Of<IDataProtectionProvider>()),
            default,
            CancellationToken.None);
        handler.Arm();

        var handleRegistry = new TestCircuitHandleRegistry();
        handleRegistry.SetCircuit(new Dictionary<object, object>(), new object(), circuitHost);
        var (_, hub) = InitializeComponentHub(handleRegistry: handleRegistry);

        operation.Value = "first interaction";
        try
        {
            // Run on a separate task so a regression to synchronous dispatch fails the timeout instead of hanging this stack.
            var firstCall = Task.Run(() => hub.BeginInvokeDotNetFromJS("1", "TestAssembly", "SyncWork", 0, "[]").AsTask());
            await firstCall.WaitAsync(TimeSpan.FromSeconds(5));
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Enqueue a click followed by a render acknowledgement while the first interaction holds the queue.
            operation.Value = "click";
            await hub.BeginInvokeDotNetFromJS("2", "TestAssembly", "ClickHandler", 0, "[]");
            operation.Value = "render completed";
            await hub.OnRenderCompleted(1, null);
            Assert.Single(executionOrder);
        }
        finally
        {
            gate.Set();
        }

        await allCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new[] { "first interaction", "click", "render completed" }, executionOrder);
    }

    [Fact]
    public async Task BackpressuredUploadChunkDoesNotBlockConcurrentHubAcknowledgements()
    {
        var mockClientProxy = new Mock<ISingleClientProxy>();
        var ackSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        long? expectedStreamId = null;
        CircuitHost circuitHost = null;
        mockClientProxy
            .Setup(c => c.SendCoreAsync("JS.BeginInvokeJS", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Callback<string, object[], CancellationToken>((_, args, _) =>
            {
                var asyncHandle = (long)args[0];
                var result = (string)args[1] == "getStream"
                    ? """{"__jsObjectId":1,"__jsStreamReferenceLength":131072}"""
                    : "null";
                _ = circuitHost.EndInvokeJSFromDotNet(asyncHandle, true, $"[{asyncHandle}, true, {result}]");
            })
            .Returns(Task.CompletedTask);
        mockClientProxy
            .Setup(c => c.SendCoreAsync("JS.EndReceiveJSDataChunk", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Callback<string, object[], CancellationToken>((_, args, _) =>
            {
                if (expectedStreamId is long sid && args.Length == 3 && (long)args[0] == sid && (long)args[1] == 1L && (bool)args[2])
                {
                    ackSent.TrySetResult();
                }
            })
            .Returns(Task.CompletedTask);

        var concurrentCallEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = new AsyncLocal<string>();
        var handler = new NotifyInboundActivityHandler(() =>
        {
            if (operation.Value == "interaction")
            {
                concurrentCallEntered.TrySetResult();
            }
        });
        circuitHost = TestCircuitHost.Create(handlers: [handler], clientProxy: new CircuitClientProxy(mockClientProxy.Object, "123"));
        circuitHost.JSRuntime.Initialize(circuitHost.Client);
        await circuitHost.InitializeAsync(
            new ProtectedPrerenderComponentApplicationStore(Mock.Of<IDataProtectionProvider>()),
            default,
            CancellationToken.None);
        var jsStreamRef = await circuitHost.JSRuntime.InvokeAsync<IJSStreamReference>("getStream", []);
        await using var stream = await RemoteJSDataStream.CreateRemoteJSDataStreamAsync(
            circuitHost.JSRuntime,
            jsStreamRef,
            totalLength: 128 * 1024,
            signalRMaximumIncomingBytes: 64 * 1024,
            jsInteropDefaultCallTimeout: TimeSpan.FromSeconds(30));
        var streamId = circuitHost.JSRuntime.RemoteJSDataStreamInstances.Single().Key;
        expectedStreamId = streamId;
        handler.Arm();

        var handleRegistry = new TestCircuitHandleRegistry();
        handleRegistry.SetCircuit(new Dictionary<object, object>(), new object(), circuitHost);
        var (_, hub) = InitializeComponentHub(handleRegistry: handleRegistry);

        // Fill the default 64 KB Pipe pauseWriterThreshold so chunk 1 awaits backpressure.
        var chunk = new byte[48 * 1024];
        await hub.ReceiveJSDataChunk(streamId, 0, chunk, null, acknowledge: false);
        await hub.ReceiveJSDataChunk(streamId, 1, chunk, null, acknowledge: true);

        // Stream flow-control ack must wait until the slow reader drains the pipe.
        Assert.False(ackSent.Task.IsCompleted);

        // Concurrent interaction must still return immediately and execute on the circuit while the upload is backpressured.
        operation.Value = "interaction";
        await hub.BeginInvokeDotNetFromJS("99", "TestAssembly", "ClickWhileUploading", 0, "[]");
        await concurrentCallEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(ackSent.Task.IsCompleted);

        // Draining the pipe unblocks the upload and sends JS.EndReceiveJSDataChunk.
        var buffer = new byte[64 * 1024];
        var totalRead = 0;
        while (totalRead < 96 * 1024)
        {
            var read = await stream.ReadAsync(buffer);
            Assert.True(read > 0);
            totalRead += read;
        }

        await ackSent.Task.WaitAsync(TimeSpan.FromSeconds(5));
        mockClientProxy.Verify(
            c => c.SendCoreAsync(
                "JS.EndReceiveJSDataChunk",
                It.Is<object[]>(args => args.Length == 3 && (long)args[0] == streamId && (long)args[1] == 1L && (bool)args[2]),
                It.IsAny<CancellationToken>()),
            Times.Once());
    }

    [Fact]
    public async Task UploadChunksRetainArrivalOrderAcrossAsyncInboundHandler()
    {
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var interactionEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = new AsyncLocal<string>();
        var handler = new Mock<CircuitHandler>();
        handler.Setup(h => h.CreateInboundActivityHandler(It.IsAny<Func<CircuitInboundActivityContext, Task>>()))
            .Returns((Func<CircuitInboundActivityContext, Task> next) => async context =>
            {
                if (operation.Value == "chunk 0")
                {
                    firstEntered.SetResult();
                    await releaseFirst.Task;
                }
                else if (operation.Value == "interaction")
                {
                    interactionEntered.SetResult();
                }

                await next(context);
            });
        var client = new Mock<ISingleClientProxy>();
        CircuitHost circuitHost = null;
        client.Setup(c => c.SendCoreAsync("JS.BeginInvokeJS", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Callback<string, object[], CancellationToken>((_, args, _) =>
            {
                var handle = (long)args[0];
                var result = (string)args[1] == "getStream"
                    ? """{"__jsObjectId":1,"__jsStreamReferenceLength":2}"""
                    : "null";
                _ = circuitHost.EndInvokeJSFromDotNet(handle, true, $"[{handle}, true, {result}]");
            })
            .Returns(Task.CompletedTask);
        circuitHost = TestCircuitHost.Create(handlers: [handler.Object], clientProxy: new CircuitClientProxy(client.Object, "123"));
        circuitHost.JSRuntime.Initialize(circuitHost.Client);
        await circuitHost.InitializeAsync(
            new ProtectedPrerenderComponentApplicationStore(Mock.Of<IDataProtectionProvider>()), default, CancellationToken.None);
        var jsStreamRef = await circuitHost.JSRuntime.InvokeAsync<IJSStreamReference>("getStream", []);
        await using var stream = await RemoteJSDataStream.CreateRemoteJSDataStreamAsync(
            circuitHost.JSRuntime, jsStreamRef, 2, 2048, TimeSpan.FromSeconds(30));
        var streamId = circuitHost.JSRuntime.RemoteJSDataStreamInstances.Single().Key;
        var registry = new TestCircuitHandleRegistry();
        registry.SetCircuit(new Dictionary<object, object>(), new object(), circuitHost);
        var (_, hub) = InitializeComponentHub(handleRegistry: registry);

        operation.Value = "chunk 0";
        await hub.ReceiveJSDataChunk(streamId, 0, [10], null);
        try
        {
            await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            operation.Value = "chunk 1";
            await hub.ReceiveJSDataChunk(streamId, 1, [20], null);
            operation.Value = "interaction";
            await hub.ReceiveByteArray(0, [30]);
            await interactionEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            releaseFirst.SetResult();
        }

        var received = new byte[2];
        await stream.ReadExactlyAsync(received).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new byte[] { 10, 20 }, received);
        client.Verify(c => c.SendCoreAsync("JS.Error", It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SupersededConnectionCannotDispatchInboundWork(bool queuedBeforeReconnect)
    {
        using var gate = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var executionOrder = new List<string>();
        var operation = new AsyncLocal<string>();
        var handler = new BlockingInboundCircuitHandler(gate, started, executionOrder, 2, completed, operation);
        var client = new CircuitClientProxy(Mock.Of<ISingleClientProxy>(), "123");
        var circuitHost = TestCircuitHost.Create(handlers: [handler], clientProxy: client);
        await circuitHost.InitializeAsync(
            new ProtectedPrerenderComponentApplicationStore(Mock.Of<IDataProtectionProvider>()), default, CancellationToken.None);
        handler.Arm();
        var registry = new TestCircuitHandleRegistry();
        registry.SetCircuit(new Dictionary<object, object>(), new object(), circuitHost);
        var (_, oldHub) = InitializeComponentHub(handleRegistry: registry);
        var (_, newHub) = InitializeComponentHub(handleRegistry: registry);
        Mock.Get(newHub.Context).Setup(c => c.ConnectionId).Returns("replacement");

        operation.Value = "first interaction";
        await oldHub.BeginInvokeDotNetFromJS("1", "Assembly", "Method", 0, "[]");
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            operation.Value = "superseded interaction";
            if (queuedBeforeReconnect)
            {
                await oldHub.BeginInvokeDotNetFromJS("2", "Assembly", "Method", 0, "[]");
            }

            client.Transfer(Mock.Of<ISingleClientProxy>(), "replacement");
            if (!queuedBeforeReconnect)
            {
                // Models an old Long Polling POST reaching the hub after ownership transfer.
                await oldHub.BeginInvokeDotNetFromJS("2", "Assembly", "Method", 0, "[]");
            }

            operation.Value = "replacement interaction";
            await newHub.BeginInvokeDotNetFromJS("3", "Assembly", "Method", 0, "[]");
        }
        finally
        {
            gate.Set();
        }

        await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        // A queue barrier ensures the assertion includes all accepted work, not just the first two entries.
        var drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        circuitHost.EnqueueInboundCall("replacement", () =>
        {
            drained.SetResult();
            return Task.CompletedTask;
        });
        await drained.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new[] { "first interaction", "replacement interaction" }, executionOrder);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdmittedJSInteropCompletionSurvivesDisconnectAndTransferWhileRejectingRetiredConnection(bool transferConnection)
    {
        var oldClient = new Mock<ISingleClientProxy>();
        var handles = new Dictionary<string, TaskCompletionSource<long>>
        {
            ["admittedCall"] = new(TaskCreationOptions.RunContinuationsAsynchronously),
            ["lateCall"] = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        oldClient.Setup(c => c.SendCoreAsync("JS.BeginInvokeJS", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Callback<string, object[], CancellationToken>((_, args, _) =>
                handles[(string)args[1]].TrySetResult((long)args[0]))
            .Returns(Task.CompletedTask);
        var client = new CircuitClientProxy(oldClient.Object, "123");
        var circuitHost = TestCircuitHost.Create(clientProxy: client);
        circuitHost.JSRuntime.Initialize(client);
        await circuitHost.InitializeAsync(
            new ProtectedPrerenderComponentApplicationStore(Mock.Of<IDataProtectionProvider>()), default, CancellationToken.None);
        var registry = new TestCircuitHandleRegistry();
        registry.SetCircuit(new Dictionary<object, object>(), new object(), circuitHost);
        var (_, oldHub) = InitializeComponentHub(handleRegistry: registry);
        var (_, newHub) = InitializeComponentHub(handleRegistry: registry);
        Mock.Get(newHub.Context).Setup(c => c.ConnectionId).Returns("replacement");

        var admittedTask = circuitHost.JSRuntime.InvokeAsync<byte[]>("admittedCall", []).AsTask();
        var lateTask = circuitHost.JSRuntime.InvokeAsync<byte[]>("lateCall", []).AsTask();
        var admittedHandle = await handles["admittedCall"].Task.WaitAsync(TimeSpan.FromSeconds(5));
        var lateHandle = await handles["lateCall"].Task.WaitAsync(TimeSpan.FromSeconds(5));

        using var gate = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        circuitHost.EnqueueInboundCall("123", () =>
        {
            started.SetResult();
            gate.Wait();
            return Task.CompletedTask;
        });

        var skippedLateDirectEnqueue = false;
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await oldHub.ReceiveByteArray(0, [1, 2, 3, 4]);
            await oldHub.EndInvokeJSFromDotNet(admittedHandle, succeeded: true, $"[{admittedHandle}, true, {{\"__byte[]\":0}}]");

            if (transferConnection)
            {
                client.Transfer(Mock.Of<ISingleClientProxy>(), "replacement");
            }
            else
            {
                client.SetDisconnected();
            }

            // New completions or byte arrays from the retired connection must still be rejected.
            await oldHub.ReceiveByteArray(0, [9, 9]);
            await oldHub.EndInvokeJSFromDotNet(lateHandle, succeeded: true, $"[{lateHandle}, true, {{\"__byte[]\":0}}]");
            circuitHost.EnqueueInboundCall("123", () => Task.CompletedTask, survivesReconnect: true, skipped: () => skippedLateDirectEnqueue = true);
        }
        finally
        {
            gate.Set();
        }

        Assert.Equal(new byte[] { 1, 2, 3, 4 }, await admittedTask.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(lateTask.IsCompleted);
        Assert.True(skippedLateDirectEnqueue);
        Mock.Get(oldHub.Context).Verify(c => c.Abort(), Times.Exactly(2));

        if (!transferConnection)
        {
            client.Transfer(Mock.Of<ISingleClientProxy>(), "replacement");
        }

        await newHub.ReceiveByteArray(0, [5, 6]);
        await newHub.EndInvokeJSFromDotNet(lateHandle, succeeded: true, $"[{lateHandle}, true, {{\"__byte[]\":0}}]");
        Assert.Equal(new byte[] { 5, 6 }, await lateTask.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task EnqueueInboundCall_RejectsWorkBeyondPendingCallLimit()
    {
        var circuitHost = TestCircuitHost.Create(clientProxy: new CircuitClientProxy(Mock.Of<ISingleClientProxy>(), "123"));
        await circuitHost.InitializeAsync(
            new ProtectedPrerenderComponentApplicationStore(Mock.Of<IDataProtectionProvider>()), default, CancellationToken.None);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        for (var i = 0; i < CircuitHost.MaxPendingInboundCalls; i++)
        {
            Assert.True(circuitHost.EnqueueInboundCall("123", () => gate.Task));
        }

        Assert.False(circuitHost.EnqueueInboundCall("123", () => Task.CompletedTask));
        gate.SetResult();
    }

    [Fact]
    public async Task EnqueueInboundCall_RejectsWorkBeyondPendingByteLimit()
    {
        var circuitHost = TestCircuitHost.Create(clientProxy: new CircuitClientProxy(Mock.Of<ISingleClientProxy>(), "123"));
        await circuitHost.InitializeAsync(
            new ProtectedPrerenderComponentApplicationStore(Mock.Of<IDataProtectionProvider>()), default, CancellationToken.None);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Assert.True(circuitHost.EnqueueInboundCall("123", () => gate.Task, CircuitHost.MaxPendingInboundBytes));
        Assert.False(circuitHost.EnqueueInboundCall("123", () => Task.CompletedTask, pendingBytes: 1));
        gate.SetResult();
    }

    [Fact]
    public async Task EnqueueInboundCall_SurvivesReconnectOnlyWhenRequested()
    {
        var client = new CircuitClientProxy(Mock.Of<ISingleClientProxy>(), "123");
        var circuitHost = TestCircuitHost.Create(clientProxy: client);
        await circuitHost.InitializeAsync(
            new ProtectedPrerenderComponentApplicationStore(Mock.Of<IDataProtectionProvider>()), default, CancellationToken.None);
        using var gate = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var executed = new List<string>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        circuitHost.EnqueueInboundCall("123", () =>
        {
            started.SetResult();
            gate.Wait();
            return Task.CompletedTask;
        });
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            circuitHost.EnqueueInboundCall("123", () => { executed.Add("dropped"); return Task.CompletedTask; });
            circuitHost.EnqueueInboundCall("123", () => { executed.Add("root batch"); return Task.CompletedTask; }, survivesReconnect: true);
            client.Transfer(Mock.Of<ISingleClientProxy>(), "replacement");
        }
        finally
        {
            gate.Set();
        }
        circuitHost.EnqueueInboundCall("replacement", () => { done.SetResult(); return Task.CompletedTask; });
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(new[] { "root batch" }, executed);
    }

    [Fact]
    public async Task EnqueueInboundCall_ReportsSkippedWorkWhenClientDisconnects()
    {
        var client = new CircuitClientProxy(Mock.Of<ISingleClientProxy>(), "123");
        var circuitHost = TestCircuitHost.Create(clientProxy: client);
        await circuitHost.InitializeAsync(
            new ProtectedPrerenderComponentApplicationStore(Mock.Of<IDataProtectionProvider>()), default, CancellationToken.None);
        using var gate = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var skipped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        circuitHost.EnqueueInboundCall("123", () =>
        {
            started.SetResult();
            gate.Wait();
            return Task.CompletedTask;
        });
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            circuitHost.EnqueueInboundCall("123", () => Task.CompletedTask, skipped: () => skipped.SetResult());
            client.SetDisconnected();
        }
        finally
        {
            gate.Set();
        }

        await skipped.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PauseCircuitAcknowledgesAdmissionBeforeClaimingQueuedPause(bool disconnectedBeforeClaim)
    {
        var client = new CircuitClientProxy(Mock.Of<ISingleClientProxy>(), "123");
        var circuitHost = TestCircuitHost.Create(
            circuitId: TestCircuitIdFactory.Instance.CreateCircuitId(), clientProxy: client);
        var factory = new Mock<ICircuitFactory>();
        factory.Setup(f => f.CreateCircuitHostAsync(
            It.IsAny<IReadOnlyList<ComponentDescriptor>>(), It.IsAny<CircuitClientProxy>(),
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ClaimsPrincipal>(),
            It.IsAny<IPersistentComponentStateStore>(), It.IsAny<ResourceAssetCollection>()))
            .Returns(ValueTask.FromResult<CircuitHost>(circuitHost));
        var registry = new TestCircuitHandleRegistry();
        var (caller, hub) = InitializeComponentHub(handleRegistry: registry, circuitFactory: factory.Object);
        Assert.NotNull(await hub.StartCircuit("https://localhost:5000", "https://localhost:5000/subdir", "[]", null));
        var notification = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        caller.Setup(c => c.SendCoreAsync("JS.EndPauseCircuit", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Callback<string, object[], CancellationToken>((_, args, _) => notification.TrySetResult((bool)args[0]))
            .Returns(Task.CompletedTask);
        using var gate = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        circuitHost.EnqueueInboundCall("123", () =>
        {
            started.SetResult();
            gate.Wait();
            return Task.CompletedTask;
        });
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(await hub.PauseCircuit().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
            await hub.ReceiveByteArray(0, [10]).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(notification.Task.IsCompleted);
            if (disconnectedBeforeClaim)
            {
                client.SetDisconnected();
            }
        }
        finally
        {
            gate.Set();
        }

        Assert.Equal(!disconnectedBeforeClaim, await notification.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        caller.Verify(c => c.SendCoreAsync("JS.EndPauseCircuit", new object[] { !disconnectedBeforeClaim }, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task RejectedRootComponentBatchPreventsReattachment()
    {
        var circuitHost = TestCircuitHost.Create(
            circuitId: TestCircuitIdFactory.Instance.CreateCircuitId(),
            clientProxy: new CircuitClientProxy(Mock.Of<ISingleClientProxy>(), "123"));
        var factory = new Mock<ICircuitFactory>();
        factory.Setup(f => f.CreateCircuitHostAsync(
            It.IsAny<IReadOnlyList<ComponentDescriptor>>(), It.IsAny<CircuitClientProxy>(),
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ClaimsPrincipal>(),
            It.IsAny<IPersistentComponentStateStore>(), It.IsAny<ResourceAssetCollection>()))
            .Returns(ValueTask.FromResult<CircuitHost>(circuitHost));
        var deserializer = new TestServerComponentDeserializer();
        deserializer.OnTryDeserializeTestComponentOperations =
            (serializedComponentOperations, out operationsWithDescriptors, deserializeDescriptors) =>
            {
                operationsWithDescriptors = new RootComponentOperationBatch { BatchId = 1, Operations = [] };
                return true;
            };
        var registry = new TestCircuitHandleRegistry();
        var (_, hub) = InitializeComponentHub(deserializer, handleRegistry: registry, circuitFactory: factory.Object);
        var secret = await hub.StartCircuit("https://localhost:5000", "https://localhost:5000/subdir", "[]", null);
        Assert.NotNull(secret);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            for (var i = 0; i < CircuitHost.MaxPendingInboundCalls; i++)
            {
                Assert.True(circuitHost.EnqueueInboundCall("123", () => release.Task));
            }

            await hub.UpdateRootComponents("""{"batchId":1,"operations":[]}""", "");
            Mock.Get(hub.Context).Verify(c => c.Abort(), Times.Once());
            Assert.False(await hub.ConnectCircuit(secret));
        }
        finally
        {
            release.SetResult();
        }
    }

    private sealed class NotifyInboundActivityHandler(Action onInboundActivity) : CircuitHandler
    {
        private bool _armed;

        public void Arm() => _armed = true;

        public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(Func<CircuitInboundActivityContext, Task> next)
            => context =>
            {
                if (_armed)
                {
                    onInboundActivity();
                }

                return next(context);
            };
    }

    private sealed class BlockingInboundCircuitHandler(
        ManualResetEventSlim gate,
        TaskCompletionSource started,
        List<string> executionOrder,
        int expectedCount,
        TaskCompletionSource allCompleted,
        AsyncLocal<string> operation) : CircuitHandler
    {
        private bool _armed;
        private int _sequence;

        public void Arm() => _armed = true;

        public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(Func<CircuitInboundActivityContext, Task> next)
            => context =>
            {
                if (!_armed)
                {
                    return next(context);
                }

                var current = Interlocked.Increment(ref _sequence);
                lock (executionOrder)
                {
                    executionOrder.Add(operation.Value);
                    if (executionOrder.Count == expectedCount)
                    {
                        allCompleted.TrySetResult();
                    }
                }

                if (current == 1)
                {
                    started.TrySetResult();
                    gate.Wait();
                }

                return next(context);
            };
    }

    private static (Mock<ISingleClientProxy>, ComponentHub) InitializeComponentHub(
        IServerComponentDeserializer deserializer = null,
        ICircuitHandleRegistry handleRegistry = null,
        ICircuitPersistenceProvider provider = null,
        ICircuitFactory circuitFactory = null,
        ClaimsPrincipal user = null,
        IConnectionAuthenticationRefreshFeature userRefreshFeature = null)
    {
        deserializer ??= new TestServerComponentDeserializer();
        var ephemeralDataProtectionProvider = new EphemeralDataProtectionProvider();
        var circuitPersistenceManager = new CircuitPersistenceManager(
            Options.Create(new CircuitOptions()),
            new Endpoints.ServerComponentSerializer(ephemeralDataProtectionProvider),
            provider ?? Mock.Of<ICircuitPersistenceProvider>(),
            ephemeralDataProtectionProvider);

        var circuitIdFactory = TestCircuitIdFactory.Instance;
        var circuitFactoryInstance = circuitFactory ?? new TestCircuitFactory(
            new Mock<IServiceScopeFactory>().Object,
            NullLoggerFactory.Instance,
            circuitIdFactory,
            Options.Create(new CircuitOptions()));
        var circuitRegistry = new CircuitRegistry(
            Options.Create(new CircuitOptions()),
            NullLogger<CircuitRegistry>.Instance,
            circuitIdFactory, circuitPersistenceManager);
        var circuitHandleRegistry = handleRegistry ?? new TestCircuitHandleRegistry();
        var hub = new ComponentHub(
            serializer: deserializer,
            dataProtectionProvider: ephemeralDataProtectionProvider,
            circuitFactory: circuitFactoryInstance,
            circuitIdFactory: circuitIdFactory,
            circuitRegistry: circuitRegistry,
            circuitPersistenceProvider: circuitPersistenceManager,
            circuitHandleRegistry: circuitHandleRegistry,
            logger: NullLogger<ComponentHub>.Instance);

        // Here we mock out elements of the Hub that are typically configured
        // by SignalR as clients connect to the hub.
        var mockCaller = new Mock<IHubCallerClients>();
        var mockClientProxy = new Mock<ISingleClientProxy>();
        mockCaller.Setup(x => x.Caller).Returns(mockClientProxy.Object);
        hub.Clients = mockCaller.Object;
        var mockContext = new Mock<HubCallerContext>();
        var items = new Dictionary<object, object>();
        mockContext.Setup(x => x.Items).Returns(items);
        var feature = new FeatureCollection();
        var httpContextFeature = new Mock<IHttpContextFeature>();
        httpContextFeature.Setup(x => x.HttpContext).Returns(() => new DefaultHttpContext());
        feature.Set(httpContextFeature.Object);
        if (userRefreshFeature is not null)
        {
            feature.Set(userRefreshFeature);
        }
        mockContext.Setup(x => x.Features).Returns(feature);
        mockContext.Setup(x => x.ConnectionId).Returns("123");
        mockContext.Setup(x => x.User).Returns(user ?? new ClaimsPrincipal());
        hub.Context = mockContext.Object;

        return (mockClientProxy, hub);
    }

    private class TestCircuitHandleRegistry : ICircuitHandleRegistry
    {
        private bool circuitSet = false;
        private CircuitHost _circuitHost;
        private CircuitHandle _circuitHandle;

        public CircuitHandle GetCircuitHandle(IDictionary<object, object> circuitHandles, object circuitKey)
        {
            return _circuitHandle;
        }

        public CircuitHost GetCircuit(IDictionary<object, object> circuitHandles, object circuitKey)
        {
            if (circuitSet)
            {
                return _circuitHost;
            }
            return null;
        }

        public void SetCircuit(IDictionary<object, object> circuitHandles, object circuitKey, CircuitHost circuitHost)
        {
            circuitSet = true;
            _circuitHost = circuitHost;
            _circuitHandle = new CircuitHandle { CircuitHost = circuitHost };

            return;
        }
    }

    private class TestServerComponentDeserializer : IServerComponentDeserializer
    {
        public delegate bool TestTryDeserializeRootComponentOperations(string serializedComponentOperations, out RootComponentOperationBatch operationsWithDescriptors, bool deserializeDescriptors = true);
        public delegate bool TestTryDeserializeWebRootComponentDescriptor(ComponentMarker record, [NotNullWhen(true)] out WebRootComponentDescriptor result);

        public TestTryDeserializeRootComponentOperations OnTryDeserializeTestComponentOperations { get; set; }

        public bool TryDeserializeComponentDescriptorCollection(string serializedComponentRecords, out List<ComponentDescriptor> descriptors)
        {
            descriptors = default;
            return true;
        }

        public bool TryDeserializeRootComponentOperations(string serializedComponentOperations, out RootComponentOperationBatch operationsWithDescriptors, bool deserializeDescriptors = true)
        {
            if (OnTryDeserializeTestComponentOperations != null)
            {
                return OnTryDeserializeTestComponentOperations(serializedComponentOperations, out operationsWithDescriptors, deserializeDescriptors);
            }
            else
            {
                operationsWithDescriptors = default;
                return true;
            }
        }

        public bool TryDeserializeWebRootComponentDescriptor(ComponentMarker record, [NotNullWhen(true)] out WebRootComponentDescriptor result)
        {
            result = default;
            return true;
        }
    }

    private class TestCircuitFactory : ICircuitFactory
    {
        public TestCircuitFactory(
        IServiceScopeFactory scopeFactory,
        ILoggerFactory loggerFactory,
        CircuitIdFactory circuitIdFactory,
        IOptions<CircuitOptions> options)
        { }

        // Implement a `CreateCircuitHostAsync` that mocks the construction
        // of the CircuitHost.
        public ValueTask<CircuitHost> CreateCircuitHostAsync(
            IReadOnlyList<ComponentDescriptor> components,
            CircuitClientProxy client,
            string baseUri,
            string uri,
            ClaimsPrincipal user,
            IPersistentComponentStateStore store,
            ResourceAssetCollection resourceCollection)
        {
            var clientProxy = new CircuitClientProxy(Mock.Of<ISingleClientProxy>(), "123");

            var serviceScope = new Mock<IServiceScope>();
            var circuitHost = TestCircuitHost.Create(
                circuitId: TestCircuitIdFactory.Instance.CreateCircuitId(),
                serviceScope: new AsyncServiceScope(serviceScope.Object),
                clientProxy: clientProxy);
            return ValueTask.FromResult(circuitHost);
        }
    }

    private sealed class TestComponent : ComponentBase;
}
