// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Globalization;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Components.Server.BlazorPack;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;

namespace Microsoft.AspNetCore.Components.Web.Rendering;

public class RemoteRendererTest
{
    private const int MaxInteractiveServerRootComponentCount = 3;
    private const int TransportPauseThreshold = 1024;
    private const string QueuedBatchText = "first-circuit-second-batch";
    private const string OtherCircuitText = "other-circuit-data";

    private readonly IDataProtectionProvider _ephemeralDataProtectionProvider = new EphemeralDataProtectionProvider();

    [Fact]
    public void WritesAreBufferedWhenTheClientIsOffline()
    {
        // Arrange
        var serviceProvider = CreateServiceProvider();
        var renderer = GetRemoteRenderer(serviceProvider);
        var component = new TestComponent(builder =>
        {
            builder.OpenElement(0, "my element");
            builder.AddContent(1, "some text");
            builder.CloseElement();
        });

        // Act
        var componentId = renderer.AssignRootComponentId(component);
        component.TriggerRender();
        component.TriggerRender();

        // Assert
        Assert.Equal(2, renderer._unacknowledgedRenderBatches.Count);
    }

    [Fact]
    public void NotAcknowledgingRenders_ProducesBatches_UpToTheLimit()
    {
        var serviceProvider = CreateServiceProvider();
        var renderer = GetRemoteRenderer(serviceProvider);
        var component = new TestComponent(builder =>
        {
            builder.OpenElement(0, "my element");
            builder.AddContent(1, "some text");
            builder.CloseElement();
        });

        // Act
        var componentId = renderer.AssignRootComponentId(component);
        for (int i = 0; i < 20; i++)
        {
            component.TriggerRender();

        }

        // Assert
        Assert.Equal(10, renderer._unacknowledgedRenderBatches.Count);
    }

    [Fact]
    public async Task NoNewBatchesAreCreated_WhenThereAreNoPendingRenderRequestsFromComponents()
    {
        var serviceProvider = CreateServiceProvider();
        var renderer = GetRemoteRenderer(serviceProvider);
        var component = new TestComponent(builder =>
        {
            builder.OpenElement(0, "my element");
            builder.AddContent(1, "some text");
            builder.CloseElement();
        });

        // Act
        var componentId = renderer.AssignRootComponentId(component);
        for (var i = 0; i < 10; i++)
        {
            component.TriggerRender();
        }

        await renderer.OnRenderCompletedAsync(2, null);

        // Assert
        Assert.Equal(9, renderer._unacknowledgedRenderBatches.Count);
    }

    [Fact]
    public async Task ProducesNewBatch_WhenABatchGetsAcknowledged()
    {
        var serviceProvider = CreateServiceProvider();
        var renderer = GetRemoteRenderer(serviceProvider);
        var i = 0;
        var component = new TestComponent(builder =>
        {
            builder.AddContent(0, $"Value {i}");
        });

        // Act
        var componentId = renderer.AssignRootComponentId(component);
        for (i = 0; i < 20; i++)
        {
            component.TriggerRender();
        }
        Assert.Equal(10, renderer._unacknowledgedRenderBatches.Count);

        await renderer.OnRenderCompletedAsync(2, null);

        // Assert
        Assert.Equal(10, renderer._unacknowledgedRenderBatches.Count);
    }

    [Fact]
    public async Task ProcessBufferedRenderBatches_WritesRenders()
    {
        // Arrange
        var serviceProvider = CreateServiceProvider();
        var renderIds = new List<long>();

        var firstBatchTCS = new TaskCompletionSource();
        var secondBatchTCS = new TaskCompletionSource();
        var thirdBatchTCS = new TaskCompletionSource();

        var initialClient = new Mock<ISingleClientProxy>();
        initialClient.Setup(c => c.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Callback((string name, object[] value, CancellationToken token) => renderIds.Add((long)value[0]))
            .Returns(firstBatchTCS.Task);
        var circuitClient = new CircuitClientProxy(initialClient.Object, "connection0");
        var renderer = GetRemoteRenderer(serviceProvider, circuitClient);
        var component = new TestComponent(builder =>
        {
            builder.OpenElement(0, "my element");
            builder.AddContent(1, "some text");
            builder.CloseElement();
        });

        var client = new Mock<ISingleClientProxy>();
        client.Setup(c => c.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Callback((string name, object[] value, CancellationToken token) => renderIds.Add((long)value[0]))
            .Returns<string, object[], CancellationToken>((n, v, t) => (long)v[0] == 3 ? secondBatchTCS.Task : thirdBatchTCS.Task);

        var componentId = renderer.AssignRootComponentId(component);
        component.TriggerRender();
        _ = renderer.OnRenderCompletedAsync(2, null);

        firstBatchTCS.SetResult();

        // After SetResult, async continuations are queued on the renderer's
        // dispatcher. Run the remaining setup on the dispatcher so that:
        // 1) All prior queued work drains before our callback executes, and
        // 2) TriggerRender runs with CheckAccess() == true, bypassing the
        //    internal task queue and executing the render synchronously.
        await renderer.Dispatcher.InvokeAsync(() =>
        {
            circuitClient.SetDisconnected();
            component.TriggerRender();
            component.TriggerRender();
        });

        // Act
        circuitClient.Transfer(client.Object, "new-connection");
        var task = renderer.ProcessBufferedRenderBatches();

        foreach (var id in renderIds.ToArray())
        {
            _ = renderer.OnRenderCompletedAsync(id, null);
        }

        secondBatchTCS.SetResult();
        thirdBatchTCS.SetResult();

        // Assert
        Assert.Equal(new long[] { 2, 3, 4 }, renderIds);
#pragma warning disable xUnit1031 // Do not use blocking task operations in test method
        Assert.True(task.Wait(3000), "One or more render batches weren't acknowledged");
#pragma warning restore xUnit1031 // Do not use blocking task operations in test method

        await task;
    }

    [Fact]
    public async Task OnRenderCompletedAsync_DoesNotThrowWhenReceivedDuplicateAcks()
    {
        // Arrange
        var serviceProvider = CreateServiceProvider();
        var firstBatchTCS = new TaskCompletionSource();
        var secondBatchTCS = new TaskCompletionSource();
        var offlineClient = new CircuitClientProxy(new Mock<ISingleClientProxy>(MockBehavior.Strict).Object, "offline-client");
        offlineClient.SetDisconnected();
        var renderer = GetRemoteRenderer(serviceProvider, offlineClient);
        RenderFragment initialContent = (builder) =>
        {
            builder.OpenElement(0, "my element");
            builder.AddContent(1, "some text");
            builder.CloseElement();
        };
        var trigger = new Trigger();
        var renderIds = new List<long>();
        var onlineClient = new Mock<ISingleClientProxy>();
        onlineClient.Setup(c => c.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Callback((string name, object[] value, CancellationToken token) => renderIds.Add((long)value[1]))
            .Returns<string, object[], CancellationToken>((n, v, t) => (long)v[1] == 2 ? firstBatchTCS.Task : secondBatchTCS.Task);

        // This produces the initial batch (id = 2)
        await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<AutoParameterTestComponent>(
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(AutoParameterTestComponent.Content)] = initialContent,
                [nameof(AutoParameterTestComponent.Trigger)] = trigger
            })));
        trigger.Component.Content = (builder) =>
        {
            builder.OpenElement(0, "offline element");
            builder.AddContent(1, "offline text");
            builder.CloseElement();
        };
        // This produces an additional batch (id = 3)
        trigger.TriggerRender();
        var originallyQueuedBatches = renderer._unacknowledgedRenderBatches.Count;

        // Act
        offlineClient.Transfer(onlineClient.Object, "new-connection");
        var task = renderer.ProcessBufferedRenderBatches();
        var exceptions = new List<Exception>();
        renderer.UnhandledException += (sender, e) =>
        {
            exceptions.Add(e);
        };

        // Receive the ack for the initial batch
        _ = renderer.OnRenderCompletedAsync(2, null);
        // Receive the ack for the second batch
        _ = renderer.OnRenderCompletedAsync(3, null);

        firstBatchTCS.SetResult();
        secondBatchTCS.SetResult();
        // Repeat the ack for the third batch
        _ = renderer.OnRenderCompletedAsync(3, null);

        // Assert
        Assert.Empty(exceptions);
    }

    [Fact]
    public async Task OnRenderCompletedAsync_DoesNotThrowWhenThereAreNoPendingBatchesToAck()
    {
        // Arrange
        var serviceProvider = CreateServiceProvider();
        var firstBatchTCS = new TaskCompletionSource();
        var secondBatchTCS = new TaskCompletionSource();
        var offlineClient = new CircuitClientProxy(new Mock<ISingleClientProxy>(MockBehavior.Strict).Object, "offline-client");
        offlineClient.SetDisconnected();
        var renderer = GetRemoteRenderer(serviceProvider, offlineClient);
        RenderFragment initialContent = (builder) =>
        {
            builder.OpenElement(0, "my element");
            builder.AddContent(1, "some text");
            builder.CloseElement();
        };
        var trigger = new Trigger();
        var renderIds = new List<long>();
        var onlineClient = new Mock<ISingleClientProxy>();
        onlineClient.Setup(c => c.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Callback((string name, object[] value, CancellationToken token) => renderIds.Add((long)value[1]))
            .Returns<string, object[], CancellationToken>((n, v, t) => (long)v[1] == 2 ? firstBatchTCS.Task : secondBatchTCS.Task);

        // This produces the initial batch (id = 2)
        await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<AutoParameterTestComponent>(
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(AutoParameterTestComponent.Content)] = initialContent,
                [nameof(AutoParameterTestComponent.Trigger)] = trigger
            })));
        trigger.Component.Content = (builder) =>
        {
            builder.OpenElement(0, "offline element");
            builder.AddContent(1, "offline text");
            builder.CloseElement();
        };
        // This produces an additional batch (id = 3)
        trigger.TriggerRender();
        var originallyQueuedBatches = renderer._unacknowledgedRenderBatches.Count;

        // Act
        offlineClient.Transfer(onlineClient.Object, "new-connection");
        var task = renderer.ProcessBufferedRenderBatches();
        var exceptions = new List<Exception>();
        renderer.UnhandledException += (sender, e) =>
        {
            exceptions.Add(e);
        };

        // Receive the ack for the initial batch
        _ = renderer.OnRenderCompletedAsync(2, null);
        // Receive the ack for the second batch
        _ = renderer.OnRenderCompletedAsync(2, null);

        firstBatchTCS.SetResult();
        secondBatchTCS.SetResult();
        // Repeat the ack for the third batch
        _ = renderer.OnRenderCompletedAsync(3, null);

        // Assert
        Assert.Empty(exceptions);
    }

    [Fact]
    public async Task ConsumesAllPendingBatchesWhenReceivingAHigherSequenceBatchId()
    {
        // Arrange
        var serviceProvider = CreateServiceProvider();
        var firstBatchTCS = new TaskCompletionSource();
        var secondBatchTCS = new TaskCompletionSource();
        var renderIds = new List<long>();

        var onlineClient = new Mock<ISingleClientProxy>();
        onlineClient.Setup(c => c.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Callback((string name, object[] value, CancellationToken token) => renderIds.Add((long)value[1]))
            .Returns<string, object[], CancellationToken>((n, v, t) => (long)v[1] == 2 ? firstBatchTCS.Task : secondBatchTCS.Task);

        var renderer = GetRemoteRenderer(serviceProvider, new CircuitClientProxy(onlineClient.Object, "online-client"));
        RenderFragment initialContent = (builder) =>
        {
            builder.OpenElement(0, "my element");
            builder.AddContent(1, "some text");
            builder.CloseElement();
        };
        var trigger = new Trigger();

        // This produces the initial batch (id = 2)
        await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<AutoParameterTestComponent>(
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(AutoParameterTestComponent.Content)] = initialContent,
                [nameof(AutoParameterTestComponent.Trigger)] = trigger
            })));
        trigger.Component.Content = (builder) =>
        {
            builder.OpenElement(0, "offline element");
            builder.AddContent(1, "offline text");
            builder.CloseElement();
        };
        // This produces an additional batch (id = 3)
        trigger.TriggerRender();
        var originallyQueuedBatches = renderer._unacknowledgedRenderBatches.Count;

        // Act
        var exceptions = new List<Exception>();
        renderer.UnhandledException += (sender, e) =>
        {
            exceptions.Add(e);
        };

        // Pretend that we missed the ack for the initial batch
        _ = renderer.OnRenderCompletedAsync(3, null);
        firstBatchTCS.SetResult();
        secondBatchTCS.SetResult();

        // Assert
        Assert.Empty(exceptions);
        Assert.Empty(renderer._unacknowledgedRenderBatches);
    }

    [Fact]
    public async Task ThrowsIfWeReceivedAnAcknowledgeForANeverProducedBatch()
    {
        // Arrange
        var serviceProvider = CreateServiceProvider();
        var firstBatchTCS = new TaskCompletionSource();
        var secondBatchTCS = new TaskCompletionSource();
        var renderIds = new List<long>();

        var onlineClient = new Mock<ISingleClientProxy>();
        onlineClient.Setup(c => c.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Callback((string name, object[] value, CancellationToken token) => renderIds.Add((long)value[1]))
            .Returns<string, object[], CancellationToken>((n, v, t) => (long)v[1] == 2 ? firstBatchTCS.Task : secondBatchTCS.Task);

        var renderer = GetRemoteRenderer(serviceProvider, new CircuitClientProxy(onlineClient.Object, "online-client"));
        RenderFragment initialContent = (builder) =>
        {
            builder.OpenElement(0, "my element");
            builder.AddContent(1, "some text");
            builder.CloseElement();
        };
        var trigger = new Trigger();

        // This produces the initial batch (id = 2)
        await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<AutoParameterTestComponent>(
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(AutoParameterTestComponent.Content)] = initialContent,
                [nameof(AutoParameterTestComponent.Trigger)] = trigger
            })));
        trigger.Component.Content = (builder) =>
        {
            builder.OpenElement(0, "offline element");
            builder.AddContent(1, "offline text");
            builder.CloseElement();
        };
        // This produces an additional batch (id = 3)
        trigger.TriggerRender();
        var originallyQueuedBatches = renderer._unacknowledgedRenderBatches.Count;

        // Act
        var exceptions = new List<Exception>();
        renderer.UnhandledException += (sender, e) =>
        {
            exceptions.Add(e);
        };

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => renderer.OnRenderCompletedAsync(4, null));
        firstBatchTCS.SetResult();
        secondBatchTCS.SetResult();

        // Assert
        Assert.Equal(
            "Received an acknowledgement for batch with id '4' when the last batch produced was '3'.",
            exception.Message);
    }

    [Fact]
    public async Task QueuedRenderBatch_DoesNotContainAnotherCircuitsData_WhenRendererIsDisposed()
    {
        await using var connection = await TestConnection.CreateAsync();
        var renderer = GetRemoteRenderer(CreateServiceProvider(), connection.ClientProxy);
        var otherCircuitComponent = AddRootComponent(GetRemoteRenderer(CreateServiceProvider()), OtherCircuitText);

        // The first batch is larger than the transport buffer, so its flush waits for the client.
        // SignalR queues the second batch without serializing it.
        AddRootComponent(renderer, new string('a', 4 * TransportPauseThreshold)).TriggerRender();
        AddRootComponent(renderer, LongText(QueuedBatchText)).TriggerRender();

        await renderer.Dispatcher.InvokeAsync(() =>
        {
            // The circuit is torn down while its connection is open, for example when the client asks the server to close it.
            renderer.Dispose();

            // Another circuit renders on the same thread.
            otherCircuitComponent.TriggerRender();
        });

        connection.SendSentinel();
        var received = await connection.ReadUntilAsync(text => text.Contains(TestConnection.SentinelMethod));

        Assert.DoesNotContain(OtherCircuitText, received);

        // Dispose cancels the queued send, but SignalR can still send it. Either way the client receives the batch intact or not at all.
        var queuedBatchCount = CountOccurrences(received, QueuedBatchText);
        Assert.InRange(queuedBatchCount, 0, 1);
        Assert.Equal(queuedBatchCount, CountOccurrences(received, LongText(QueuedBatchText)));
    }

    [Fact]
    public async Task QueuedResendOfRenderBatch_DoesNotContainAnotherCircuitsData_WhenBatchIsAcknowledged()
    {
        await using var connection = await TestConnection.CreateAsync();
        var renderer = GetRemoteRenderer(CreateServiceProvider(), connection.ClientProxy);
        var otherCircuitComponent = AddRootComponent(GetRemoteRenderer(CreateServiceProvider()), OtherCircuitText);

        // Batch 2 waits in its flush and batch 3 is queued.
        AddRootComponent(renderer, new string('a', 4 * TransportPauseThreshold)).TriggerRender();
        AddRootComponent(renderer, LongText(QueuedBatchText)).TriggerRender();

        // Resend the unacknowledged batches, as when the client calls ConnectCircuit again on the same connection.
        // The resends are queued behind the original sends.
        _ = renderer.Dispatcher.InvokeAsync(renderer.ProcessBufferedRenderBatches);

        // The client reads the original batches 2 and 3 and the resent batch 2, whose flush waits again.
        // The resent batch 3 stays queued.
        await connection.ReadUntilAsync(text => CountOccurrences(text, "JS.RenderBatch") == 3, consume: false);

        // The client applied batches 2 and 3 from the original sends and acknowledges them.
        // SignalR processes the acknowledgement on a hub thread, outside the renderer's dispatcher.
        _ = renderer.OnRenderCompletedAsync(3, errorMessageOrNull: null);
        Assert.Empty(renderer._unacknowledgedRenderBatches);

        // Another circuit renders on the same thread.
        otherCircuitComponent.TriggerRender();

        connection.SendSentinel();
        var received = await connection.ReadUntilAsync(text => text.Contains(TestConnection.SentinelMethod));

        Assert.DoesNotContain(OtherCircuitText, received);

        // The client already received the original batch 3. The acknowledgement cancels the queued resend,
        // but SignalR can still send it. Either way the client receives the resend intact or not at all.
        var queuedBatchCount = CountOccurrences(received, QueuedBatchText);
        Assert.InRange(queuedBatchCount, 1, 2);
        Assert.Equal(queuedBatchCount, CountOccurrences(received, LongText(QueuedBatchText)));
    }

    // Retiring a batch cancels its sends, and depending on timing SignalR then skips them. So the tests above don't reliably
    // catch a buffer that goes back to the pool too early. This test controls the sends to check when the buffer goes back.
    // Reconnection can resend a batch while an earlier send of it is still pending, so retirement must wait for every send.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RenderBatch_RetirementWaitsForEverySendBeforeReturningBuffer(bool dispose)
    {
        var sends = new[] { new TaskCompletionSource(), new TaskCompletionSource() };
        var tokens = new List<CancellationToken>();
        var proxy = new Mock<ISingleClientProxy>();
        proxy.Setup(client => client.SendCoreAsync("JS.RenderBatch", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Returns((string method, object[] args, CancellationToken token) =>
            {
                tokens.Add(token);
                return sends[tokens.Count - 1].Task;
            });
        var renderer = GetRemoteRenderer(CreateServiceProvider(), new CircuitClientProxy(proxy.Object, "connection"));
        var pool = new TrackingArrayPool();
        var batch = EnqueueBatch(renderer, pool, batchId: 2);

        // The initial send and a resend are both pending.
        var initialSend = renderer.ProcessBufferedRenderBatches();
        var resend = renderer.ProcessBufferedRenderBatches();
        Assert.Equal(2, tokens.Count);

        if (dispose)
        {
            await renderer.Dispatcher.InvokeAsync(renderer.Dispose);
        }
        else
        {
            await renderer.OnRenderCompletedAsync(2, errorMessageOrNull: null);
        }

        Assert.Equal(0, pool.ReturnCount);
        Assert.Empty(renderer._unacknowledgedRenderBatches);
        Assert.Equal(dispose, batch.CompletionSource.Task.IsCanceled);
        Assert.Equal(!dispose, batch.CompletionSource.Task.IsCompletedSuccessfully);
        Assert.All(tokens, token => Assert.True(token.IsCancellationRequested));

        // A resend that read the queue before the batch was removed starts no send.
        await batch.SendAsync(renderer);
        Assert.Equal(2, tokens.Count);

        sends[1].SetResult();
        await resend.DefaultTimeout();
        Assert.Equal(0, pool.ReturnCount);

        sends[0].SetResult();
        await initialSend.DefaultTimeout();
        await pool.AllReturned.Task.DefaultTimeout();
    }

    // Callbacks registered on a send's cancellation token can throw, for example in a custom HubLifetimeManager.
    // Retirement must still wait for the sends before it returns the buffers, and retire every batch.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RenderBatch_RetirementWaitsForSends_WhenCancellationCallbackThrows(bool dispose)
    {
        var send = new TaskCompletionSource();
        var proxy = new Mock<ISingleClientProxy>();
        proxy.Setup(client => client.SendCoreAsync("JS.RenderBatch", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
            .Returns((string method, object[] args, CancellationToken token) =>
            {
                token.Register(() => throw new InvalidOperationException("A cancellation callback failed."));
                return send.Task;
            });
        var renderer = GetRemoteRenderer(CreateServiceProvider(), new CircuitClientProxy(proxy.Object, "connection"));
        var pool = new TrackingArrayPool(expectedReturns: 2);
        var batches = new[] { EnqueueBatch(renderer, pool, batchId: 2), EnqueueBatch(renderer, pool, batchId: 3) };
        var sending = renderer.ProcessBufferedRenderBatches();

        if (dispose)
        {
            await renderer.Dispatcher.InvokeAsync(renderer.Dispose);
        }
        else
        {
            await renderer.OnRenderCompletedAsync(3, errorMessageOrNull: null);
        }

        Assert.Equal(0, pool.ReturnCount);
        send.SetResult();
        await sending.DefaultTimeout();
        await pool.AllReturned.Task.DefaultTimeout();

        Assert.Equal(2, pool.ReturnCount);
        Assert.All(batches, batch => Assert.Equal(dispose, batch.CompletionSource.Task.IsCanceled));
        Assert.All(batches, batch => Assert.Equal(!dispose, batch.CompletionSource.Task.IsCompletedSuccessfully));
    }

    [Fact]
    public async Task WebRootComponentManager_AddRootComponentAsync_Throws_IfMaxInteractiveServerComponentCountIsExceeded()
    {
        // Arrange
        var serviceProvider = CreateServiceProvider();
        var renderer = GetRemoteRenderer(serviceProvider);

        // Act
        for (var i = 0; i < MaxInteractiveServerRootComponentCount; i++)
        {
            await AddWebRootComponentAsync(renderer, i);
        }

        // Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => AddWebRootComponentAsync(renderer, MaxInteractiveServerRootComponentCount));

        Assert.Equal("Exceeded the maximum number of allowed server interactive root components.", ex.Message);
    }

    [Fact]
    public async Task WebRootComponentManager_AddRootComponentAsync_Throws_IfDuplicateSsrComponentIdIsProvided()
    {
        // Arrange
        var serviceProvider = CreateServiceProvider();
        var renderer = GetRemoteRenderer(serviceProvider);

        // Act
        await AddWebRootComponentAsync(renderer, 0);

        // Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => AddWebRootComponentAsync(renderer, 0));

        Assert.Equal("A root component with SSR component ID 0 already exists.", ex.Message);
    }

    [Fact]
    public async Task WebRootComponentManager_AddRootComponentAsync_Throws_IfKeyIsInvalid()
    {
        // Arrange
        var serviceProvider = CreateServiceProvider();
        var renderer = GetRemoteRenderer(serviceProvider);

        // Act/assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            var webRootComponentManager = renderer.GetOrCreateWebRootComponentManager();
            await webRootComponentManager.AddRootComponentAsync(
                0,
                typeof(TestComponent),
                default, // Invalid key
                WebRootComponentParameters.Empty);
        });

        Assert.Equal("An invalid component marker key was provided.", ex.Message);
    }

    [Fact]
    public async Task WebRootComponentManager_AddRootComponentAsync_CanAddAndRenderRootComponent()
    {
        // Arrange
        var serviceProvider = CreateServiceProvider();
        var renderer = GetRemoteRenderer(serviceProvider);

        // Act
        await AddWebRootComponentAsync(renderer, 0);

        // Assert
        Assert.Single(renderer._unacknowledgedRenderBatches);
    }

    [Fact]
    public async Task WebRootComponentManager_UpdateRootComponentAsync_Throws_IfSsrComponentIdIsInvalid()
    {
        // Arrange
        var serviceProvider = CreateServiceProvider();
        var renderer = GetRemoteRenderer(serviceProvider);

        // Act
        var key = await AddWebRootComponentAsync(renderer, 0);

        // Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            var webRootComponentManager = renderer.GetOrCreateWebRootComponentManager();
            await webRootComponentManager.UpdateRootComponentAsync(1, typeof(TestComponent), key, WebRootComponentParameters.Empty);
        });

        Assert.Equal($"No root component exists with SSR component ID 1.", ex.Message);
    }

    [Fact]
    public async Task WebRootComponentManager_UpdateRootComponentAsync_Throws_IfKeyDoesNotMatch()
    {
        // Arrange
        var serviceProvider = CreateServiceProvider();
        var renderer = GetRemoteRenderer(serviceProvider);

        // Act
        await AddWebRootComponentAsync(renderer, 0);

        // Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            var webRootComponentManager = renderer.GetOrCreateWebRootComponentManager();
            await webRootComponentManager.UpdateRootComponentAsync(0, typeof(TestComponent), new("1", null), WebRootComponentParameters.Empty);
        });

        Assert.Equal("Cannot update components with mismatching keys.", ex.Message);
    }

    [Fact]
    public async Task WebRootComponentManager_UpdateRootComponentAsync_Works_IfComponentKeyWasSupplied()
    {
        // Arrange
        var serviceProvider = CreateServiceProvider();
        var renderer = GetRemoteRenderer(serviceProvider);

        // Act
        var key = await AddWebRootComponentAsync(renderer, 0, "mykey");
        await renderer.Dispatcher.InvokeAsync(() =>
        {
            var webRootComponentManager = renderer.GetOrCreateWebRootComponentManager();
            var parameters = new Dictionary<string, object> { ["Name"] = "value" };
            webRootComponentManager.UpdateRootComponentAsync(0, typeof(TestComponent), key, CreateWebRootComponentParameters(parameters));
        });

        // Assert
        Assert.Equal(2, renderer._unacknowledgedRenderBatches.Count); // Initial render, re-render
    }

    [Fact]
    public async Task WebRootComponentManager_UpdateRootComponentAsync_DoesNothing_IfNoComponentKeyWasSuppliedAndParametersDidNotChange()
    {
        // Arrange
        var serviceProvider = CreateServiceProvider();
        var renderer = GetRemoteRenderer(serviceProvider);

        // Act
        var key = await AddWebRootComponentAsync(renderer, 0);
        await renderer.Dispatcher.InvokeAsync(() =>
        {
            var webRootComponentManager = renderer.GetOrCreateWebRootComponentManager();
            webRootComponentManager.UpdateRootComponentAsync(0, typeof(TestComponent), key, WebRootComponentParameters.Empty);
        });

        // Assert
        Assert.Single(renderer._unacknowledgedRenderBatches);
    }

    [Fact]
    public async Task WebRootComponentManager_UpdateRootComponentAsync_ReinitializesComponent_IfNoComponentKeyWasSuppliedAndParameterChanged()
    {
        // Arrange
        var serviceProvider = CreateServiceProvider();
        var renderer = GetRemoteRenderer(serviceProvider);

        // Act
        var key = await AddWebRootComponentAsync(renderer, 0);
        await renderer.Dispatcher.InvokeAsync(() =>
        {
            var webRootComponentManager = renderer.GetOrCreateWebRootComponentManager();
            var parameters = new Dictionary<string, object> { ["Name"] = "value" };
            webRootComponentManager.UpdateRootComponentAsync(0, typeof(TestComponent), key, CreateWebRootComponentParameters(parameters));
        });

        // Assert
        Assert.Equal(3, renderer._unacknowledgedRenderBatches.Count); // Initial render, dispose, and re-initialize
    }

    [Fact]
    public async Task WebRootComponentManager_RemoveRootComponent_Throws_IfSsrComponentIdIsInvalid()
    {
        // Arrange
        var serviceProvider = CreateServiceProvider();
        var renderer = GetRemoteRenderer(serviceProvider);

        // Act
        var key = await AddWebRootComponentAsync(renderer, 0);

        // Assert
        var ex = Assert.Throws<InvalidOperationException>(() => renderer.GetOrCreateWebRootComponentManager().RemoveRootComponent(1));

        Assert.Equal($"No root component exists with SSR component ID 1.", ex.Message);
    }

    [Fact]
    public async Task WebRootComponentManager_RemoveRootComponent_Works()
    {
        // Arrange
        var serviceProvider = CreateServiceProvider();
        var renderer = GetRemoteRenderer(serviceProvider);

        // Act
        var key = await AddWebRootComponentAsync(renderer, 0);
        await renderer.Dispatcher.InvokeAsync(() =>
        {
            var webRootComponentManager = renderer.GetOrCreateWebRootComponentManager();
            webRootComponentManager.RemoveRootComponent(0);
        });

        // Assert
        Assert.Equal(2, renderer._unacknowledgedRenderBatches.Count); // Initial render, dispose
    }

    [Fact]
    public async Task WebRootComponentManager_RemoveRootComponent_WaitsForDescendantsAndReportsDisposalFailure()
    {
        var control = new AsyncDisposalControl();
        var serviceProvider = new ServiceCollection()
            .AddSingleton(new Mock<IJSRuntime>().Object)
            .AddSingleton(control)
            .BuildServiceProvider();
        var client = new DisposalNotificationClient();
        var renderer = GetRemoteRenderer(serviceProvider, client.Proxy);
        var error = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        renderer.UnhandledException += (_, exception) => error.TrySetResult(exception);
        await renderer.Dispatcher.InvokeAsync(() => renderer.GetOrCreateWebRootComponentManager().AddRootComponentAsync(
            0, typeof(AsyncDisposalComponent), new ComponentMarkerKey("0", null), WebRootComponentParameters.Empty));

        await renderer.Dispatcher.InvokeAsync(() =>
        {
            control.ShowChild = false;
            ((AsyncDisposalComponent)renderer.GetComponentState(0).Component).Render();
        });
        await control.ChildDisposalStarted.Task.DefaultTimeout();
        await renderer.Dispatcher.InvokeAsync(() => renderer.GetOrCreateWebRootComponentManager().RemoveRootComponent(0));
        await control.RootDisposalStarted.Task.DefaultTimeout();
        await renderer.Dispatcher.InvokeAsync(() => renderer.GetOrCreateWebRootComponentManager().RemoveRootComponent(0, allowMissing: true));
        Assert.False(client.Notification.Task.IsCompleted);

        var disposalException = new InvalidOperationException("Disposal failed.");
        await renderer.Dispatcher.InvokeAsync(() => control.RootDisposal.SetException(disposalException));
        Assert.Same(disposalException, (await error.Task.DefaultTimeout()).GetBaseException());
        Assert.False(client.Notification.Task.IsCompleted);
        await renderer.Dispatcher.InvokeAsync(() => control.ChildDisposal.SetResult());
        Assert.Equal(0, await client.Notification.Task.DefaultTimeout());
    }

    [Fact]
    public async Task WebRootComponentManager_RemoveRootComponent_NotifiesClientWhenRootWasNeverAdded()
    {
        var client = new DisposalNotificationClient();
        var renderer = GetRemoteRenderer(CreateServiceProvider(), client.Proxy);

        await renderer.Dispatcher.InvokeAsync(() => renderer.GetOrCreateWebRootComponentManager().RemoveRootComponent(1, allowMissing: true));

        Assert.Equal(1, Assert.Single(client.Notifications));
    }

    [Fact]
    public async Task WebRootComponentManager_RemoveRootComponent_ReplaysUntilDisposalNotificationIsAcknowledged()
    {
        var control = new AsyncDisposalControl { ShowChild = false };
        var serviceProvider = new ServiceCollection()
            .AddSingleton(new Mock<IJSRuntime>().Object)
            .AddSingleton(control)
            .BuildServiceProvider();
        var client = new DisposalNotificationClient();
        var renderer = GetRemoteRenderer(serviceProvider, client.Proxy);
        await renderer.Dispatcher.InvokeAsync(() => renderer.GetOrCreateWebRootComponentManager().AddRootComponentAsync(
            0, typeof(AsyncDisposalComponent), new ComponentMarkerKey("0", null), WebRootComponentParameters.Empty));
        await renderer.Dispatcher.InvokeAsync(() =>
        {
            renderer.GetOrCreateWebRootComponentManager().RemoveRootComponent(0);
            client.Proxy.SetDisconnected();
            control.RootDisposal.SetResult();
        });
        await renderer.Dispatcher.InvokeAsync(renderer.ProcessBufferedRenderBatches);
        Assert.Empty(client.Notifications);

        client.Proxy.Transfer(client.Client.Object, "reconnected");
        await renderer.Dispatcher.InvokeAsync(renderer.ProcessBufferedRenderBatches);
        Assert.Equal(0, await client.Notification.Task.DefaultTimeout());
        Assert.Equal(0, Assert.Single(client.Notifications));

        await renderer.AcknowledgeRootComponentDisposalAsync(1);
        client.Proxy.SetDisconnected();
        client.Proxy.Transfer(client.Client.Object, "reconnected");
        await renderer.Dispatcher.InvokeAsync(renderer.ProcessBufferedRenderBatches);
        Assert.Equal(new[] { 0, 0 }, client.Notifications);

        await renderer.AcknowledgeRootComponentDisposalAsync(0);
        await renderer.AcknowledgeRootComponentDisposalAsync(0);
        await renderer.Dispatcher.InvokeAsync(renderer.ProcessBufferedRenderBatches);
        Assert.Equal(new[] { 0, 0 }, client.Notifications);
    }

    private IServiceProvider CreateServiceProvider()
    {
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddSingleton(new Mock<IJSRuntime>().Object);
        return serviceCollection.BuildServiceProvider();
    }

    private TestRemoteRenderer GetRemoteRenderer(IServiceProvider serviceProvider, CircuitClientProxy circuitClient = null)
    {
        var serverComponentDeserializer = new ServerComponentDeserializer(
            _ephemeralDataProtectionProvider,
            NullLogger<ServerComponentDeserializer>.Instance,
            new RootTypeCache(),
            new ComponentParameterDeserializer(
                NullLogger<ComponentParameterDeserializer>.Instance,
                new ComponentParametersTypeCache()));

        return new TestRemoteRenderer(
            serviceProvider,
            NullLoggerFactory.Instance,
            new CircuitOptions
            {
                RootComponents =
                {
                    MaxJSRootComponents = MaxInteractiveServerRootComponentCount
                },
            },
            circuitClient ?? new CircuitClientProxy(),
            serverComponentDeserializer,
            NullLogger.Instance);
    }

    private static Task<ComponentMarkerKey> AddWebRootComponentAsync(RemoteRenderer renderer, int ssrComponentId, string componentKey = null)
        => renderer.Dispatcher.InvokeAsync(async () =>
        {
            var webRootComponentManager = renderer.GetOrCreateWebRootComponentManager();
            var componentMarkerKey = new ComponentMarkerKey()
            {
                LocationHash = ssrComponentId.ToString(CultureInfo.CurrentCulture),
                FormattedComponentKey = componentKey,
            };
            await webRootComponentManager.AddRootComponentAsync(
                ssrComponentId,
                typeof(TestComponent),
                componentMarkerKey,
                WebRootComponentParameters.Empty);
            return componentMarkerKey;
        });

    private static WebRootComponentParameters CreateWebRootComponentParameters(IDictionary<string, object> parameters)
    {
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

    private static TestComponent AddRootComponent(TestRemoteRenderer renderer, string text)
    {
        var component = new TestComponent(builder => builder.AddContent(0, text));
        renderer.AssignRootComponentId(component);
        return component;
    }

    // Long enough that the queued batch is larger than the other circuit's batch,
    // so the other circuit's data falls within the bytes the queued send reads.
    private static string LongText(string marker) => marker + new string('b', 256);

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static RemoteRenderer.UnacknowledgedRenderBatch EnqueueBatch(TestRemoteRenderer renderer, ArrayPool<byte> pool, long batchId)
    {
        var data = new ArrayBuilder<byte>(minCapacity: 16, pool);
        data.Append(42);
        var batch = new RemoteRenderer.UnacknowledgedRenderBatch(batchId, data, new TaskCompletionSource(), Microsoft.Extensions.Internal.ValueStopwatch.StartNew());
        renderer._unacknowledgedRenderBatches.Enqueue(batch);
        return batch;
    }

    private class TestRemoteRenderer : RemoteRenderer
    {
        public TestRemoteRenderer(IServiceProvider serviceProvider, ILoggerFactory loggerFactory, CircuitOptions options, CircuitClientProxy client, IServerComponentDeserializer serverComponentDeserializer, ILogger logger)
            : base(serviceProvider, loggerFactory, options, client, serverComponentDeserializer, logger, CreateJSRuntime(options), new CircuitJSComponentInterop(options))
        {
        }

        public async Task RenderComponentAsync<TComponent>(ParameterView initialParameters)
        {
            var component = InstantiateComponent(typeof(TComponent));
            var componentId = AssignRootComponentId(component);
            await RenderRootComponentAsync(componentId, initialParameters);
        }

        protected override void AttachRootComponentToBrowser(int componentId, string domElementSelector)
        {
        }

        public new ComponentState GetComponentState(int componentId)
        {
            return base.GetComponentState(componentId);
        }

        private static RemoteJSRuntime CreateJSRuntime(CircuitOptions options)
            => new RemoteJSRuntime(Options.Create(options), Options.Create(new HubOptions<ComponentHub>()), null);
    }

    private sealed class AsyncDisposalControl
    {
        public bool ShowChild { get; set; } = true;
        public TaskCompletionSource RootDisposalStarted { get; } = new();
        public TaskCompletionSource ChildDisposalStarted { get; } = new();
        public TaskCompletionSource RootDisposal { get; } = new();
        public TaskCompletionSource ChildDisposal { get; } = new();
    }

    private sealed class AsyncDisposalComponent : ComponentBase, IAsyncDisposable
    {
        [Inject]
        public AsyncDisposalControl Control { get; set; }

        [Parameter]
        public bool IsChild { get; set; }

        public void Render() => StateHasChanged();

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (!IsChild && Control.ShowChild)
            {
                builder.OpenComponent<AsyncDisposalComponent>(0);
                builder.AddComponentParameter(1, nameof(IsChild), true);
                builder.CloseComponent();
            }
        }

        public ValueTask DisposeAsync()
        {
            if (IsChild)
            {
                Control.ChildDisposalStarted.SetResult();
                return new(Control.ChildDisposal.Task);
            }

            Control.RootDisposalStarted.SetResult();
            return new(Control.RootDisposal.Task);
        }
    }

    private sealed class DisposalNotificationClient
    {
        public Mock<ISingleClientProxy> Client { get; } = new();
        public CircuitClientProxy Proxy { get; }
        public TaskCompletionSource<int> Notification { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<int> Notifications { get; } = new();

        public DisposalNotificationClient()
        {
            Proxy = new(Client.Object, "initial");
            Client.Setup(client => client.SendCoreAsync("JS.EndDisposeRootComponent", It.IsAny<object[]>(), It.IsAny<CancellationToken>()))
                .Callback<string, object[], CancellationToken>((_, args, _) =>
                {
                    var ssrComponentId = Assert.IsType<int>(Assert.Single(args));
                    Notifications.Add(ssrComponentId);
                    Notification.TrySetResult(ssrComponentId);
                })
                .Returns(Task.CompletedTask);
        }
    }

    private class TestComponent : IComponent, IHandleAfterRender
    {
        private RenderHandle _renderHandle;
        private readonly RenderFragment _renderFragment = (builder) =>
        {
            builder.OpenElement(0, "my element");
            builder.AddContent(1, "some text");
            builder.CloseElement();
        };

        public TestComponent()
        {
        }

        internal TestComponent(RenderFragment renderFragment)
        {
            _renderFragment = renderFragment;
        }

        public Action OnAfterRenderComplete { get; set; }

        public void Attach(RenderHandle renderHandle)
        {
            _renderHandle = renderHandle;
        }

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

            // Log the task state for debugging purposes.
            var status = task.Status;
            var innerException = task.Exception?.InnerException;
            var message = $"Render task should succeed synchronously.\nStatus: '{status}'\nInner exception: '{innerException}'";

            Assert.True(task.IsCompletedSuccessfully, message);
        }
    }

    private class AutoParameterTestComponent : IComponent
    {
        private RenderHandle _renderHandle;

        [Parameter] public RenderFragment Content { get; set; }

        [Parameter] public Trigger Trigger { get; set; }

        public void Attach(RenderHandle renderHandle)
        {
            _renderHandle = renderHandle;
        }

        public Task SetParametersAsync(ParameterView parameters)
        {
            Content = parameters.GetValueOrDefault<RenderFragment>(nameof(Content));
            Trigger ??= parameters.GetValueOrDefault<Trigger>(nameof(Trigger));
            Trigger.Component = this;
            TriggerRender();
            return Task.CompletedTask;
        }

        public void TriggerRender()
        {
            var task = _renderHandle.Dispatcher.InvokeAsync(() => _renderHandle.Render(Content));
            Assert.True(task.IsCompletedSuccessfully);
        }
    }

    private class Trigger
    {
        public AutoParameterTestComponent Component { get; set; }
        public void TriggerRender()
        {
            Component.TriggerRender();
        }
    }

    // A real SignalR connection whose transport is a pipe that stops accepting writes while more than TransportPauseThreshold bytes
    // wait to be read by the client. While a flush waits, SignalR queues later messages and serializes them only once the client
    // reads, after RemoteRenderer's send call returned.
    private sealed class TestConnection : IAsyncDisposable
    {
        public const string SentinelMethod = "Test.Sentinel";
        private const string ConnectionId = "test-connection";

        private readonly Pipe _transportOutput = new(new PipeOptions(
            pauseWriterThreshold: TransportPauseThreshold,
            resumeWriterThreshold: TransportPauseThreshold / 2,
            useSynchronizationContext: false));
        private readonly Pipe _transportInput = new(new PipeOptions(useSynchronizationContext: false));
        private readonly DefaultHubLifetimeManager<ComponentHub> _lifetimeManager = new(NullLogger<DefaultHubLifetimeManager<ComponentHub>>.Instance);
        private readonly StringBuilder _consumedText = new();
        private HubConnectionContext _connection;

        public CircuitClientProxy ClientProxy { get; private set; }

        public static async Task<TestConnection> CreateAsync()
        {
            var testConnection = new TestConnection();
            var connectionContext = new DefaultConnectionContext(
                ConnectionId,
                new DuplexPipe(testConnection._transportInput.Reader, testConnection._transportOutput.Writer),
                new DuplexPipe(testConnection._transportOutput.Reader, testConnection._transportInput.Writer));

            testConnection._connection = new HubConnectionContext(connectionContext, new HubConnectionContextOptions(), NullLoggerFactory.Instance)
            {
                Protocol = new BlazorPackHubProtocol(),
            };

            await testConnection._lifetimeManager.OnConnectedAsync(testConnection._connection);
            testConnection.ClientProxy = new CircuitClientProxy(new SingleClientProxy(testConnection._lifetimeManager, ConnectionId), ConnectionId);
            return testConnection;
        }

        // Queued behind every message sent before it, so reading it means all earlier messages were written.
        public void SendSentinel() => _ = _lifetimeManager.SendConnectionAsync(ConnectionId, SentinelMethod, []);

        // Reads what the client receives until the condition holds for everything read so far.
        // With consume: false the last read is left in the transport, so a flush waiting for it keeps waiting.
        public async Task<string> ReadUntilAsync(Func<string, bool> condition, bool consume = true)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (true)
            {
                var result = await _transportOutput.Reader.ReadAsync(timeout.Token);
                var bufferText = Encoding.Latin1.GetString(result.Buffer);
                var text = _consumedText + bufferText;

                if (condition(text) && !consume)
                {
                    _transportOutput.Reader.AdvanceTo(result.Buffer.Start);
                    return text;
                }

                _consumedText.Append(bufferText);
                _transportOutput.Reader.AdvanceTo(result.Buffer.End);

                if (condition(text))
                {
                    return text;
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            _connection.Abort();
            await _lifetimeManager.OnDisconnectedAsync(_connection);
            _transportOutput.Reader.Complete();
            _transportInput.Writer.Complete();
        }
    }

    // Same as SignalR's internal SingleClientProxy, which ComponentHub gets from Clients.Caller.
    private sealed class SingleClientProxy(HubLifetimeManager<ComponentHub> lifetimeManager, string connectionId) : ISingleClientProxy
    {
        public Task SendCoreAsync(string method, object[] args, CancellationToken cancellationToken = default)
            => lifetimeManager.SendConnectionAsync(connectionId, method, args, cancellationToken);

        public Task<T> InvokeCoreAsync<T>(string method, object[] args, CancellationToken cancellationToken = default)
            => lifetimeManager.InvokeConnectionAsync<T>(connectionId, method, args, cancellationToken);
    }

    private sealed class DuplexPipe(PipeReader input, PipeWriter output) : IDuplexPipe
    {
        public PipeReader Input { get; } = input;

        public PipeWriter Output { get; } = output;
    }

    private sealed class TrackingArrayPool(int expectedReturns = 1) : ArrayPool<byte>
    {
        private int _returnCount;

        public int ReturnCount => Volatile.Read(ref _returnCount);

        public TaskCompletionSource AllReturned { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override byte[] Rent(int minimumLength) => new byte[minimumLength];

        public override void Return(byte[] array, bool clearArray = false)
        {
            if (Interlocked.Increment(ref _returnCount) == expectedReturns)
            {
                AllReturned.TrySetResult();
            }
        }
    }
}
