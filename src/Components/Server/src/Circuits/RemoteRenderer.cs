// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Internal;
using Microsoft.Extensions.Logging;
using static Microsoft.AspNetCore.Internal.LinkerFlags;

namespace Microsoft.AspNetCore.Components.Server.Circuits;

#pragma warning disable CA1852 // Seal internal types
internal partial class RemoteRenderer : WebRenderer
#pragma warning restore CA1852 // Seal internal types
{
    private static readonly Task CanceledTask = Task.FromCanceled(new CancellationToken(canceled: true));
    private static readonly RendererInfo _componentPlatform = new("Server", isInteractive: true);

    private readonly CircuitClientProxy _client;
    private readonly CircuitOptions _options;
    private readonly IServerComponentDeserializer _serverComponentDeserializer;
    private readonly ILogger _logger;
    private readonly ResourceAssetCollection _resourceCollection;
    internal readonly ConcurrentQueue<UnacknowledgedRenderBatch> _unacknowledgedRenderBatches = new ConcurrentQueue<UnacknowledgedRenderBatch>();
    private readonly Lock _unacknowledgedRenderBatchesLock = new();
    private long _nextRenderId = 1;
    private long _lastAcknowledgedRenderId = 1;
    private readonly Queue<(long BatchId, TaskCompletionSource Completion)> _renderAcknowledgementWaiters = new();
    private bool _disposing;

    // Reused for every batch of this renderer. Batches are serialized one at a time on the renderer's
    // dispatcher, and the writer resets its string table after each batch, so between batches it holds
    // no strings or pooled buffers. Each batch still gets its own output buffer, because that buffer is
    // kept until the client acknowledges the batch.
    private ArrayBuilderMemoryStream? _renderBatchStream;
    private RenderBatchWriter? _renderBatchWriter;

    /// <summary>
    /// Notifies when a rendering exception occurred.
    /// </summary>
    public event EventHandler<Exception>? UnhandledException;

    /// <summary>
    /// Creates a new <see cref="RemoteRenderer"/>.
    /// </summary>
    public RemoteRenderer(
        IServiceProvider serviceProvider,
        ILoggerFactory loggerFactory,
        CircuitOptions options,
        CircuitClientProxy client,
        IServerComponentDeserializer serverComponentDeserializer,
        ILogger logger,
        RemoteJSRuntime jsRuntime,
        CircuitJSComponentInterop jsComponentInterop,
        ResourceAssetCollection resourceCollection = null)
        : base(serviceProvider, loggerFactory, jsRuntime.ReadJsonSerializerOptions(), jsComponentInterop)
    {
        _client = client;
        _options = options;
        _serverComponentDeserializer = serverComponentDeserializer;
        _logger = logger;
        _resourceCollection = resourceCollection;

        ElementReferenceContext = jsRuntime.ElementReferenceContext;
    }

    public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

    protected override ResourceAssetCollection Assets => _resourceCollection ?? base.Assets;

    protected override RendererInfo RendererInfo => _componentPlatform;

    protected override IComponentRenderMode? GetComponentRenderMode(IComponent component) => RenderMode.InteractiveServer;

    public Task AddComponentAsync(Type componentType, ParameterView parameters, string domElementSelector)
    {
        var componentId = AddRootComponent(componentType, domElementSelector);
        return RenderRootComponentAsync(componentId, parameters);
    }

    protected override int GetWebRendererId() => (int)WebRendererId.Server;

    protected override void AttachRootComponentToBrowser(int componentId, string domElementSelector)
    {
        var attachComponentTask = _client.SendAsync("JS.AttachComponent", componentId, domElementSelector);
        _ = CaptureAsyncExceptions(attachComponentTask);
    }

    internal Type GetExistingComponentType(int componentId) =>
        GetComponentState(componentId).Component.GetType();

    protected override void ProcessPendingRender()
    {
        if (_unacknowledgedRenderBatches.Count >= _options.MaxBufferedUnacknowledgedRenderBatches)
        {
            // If we got here it means we are at max capacity, so we don't want to actually process the queue,
            // as we have a client that is not acknowledging render batches fast enough (something we consider needs
            // to be fast).
            // The result is something as follows:
            // Lets imagine an extreme case where the server produces a new batch every millisecond.
            // Lets say the client is able to ACK a batch every 100 milliseconds.
            // When the app starts the client might see the sequence 0->(MaxUnacknowledgedRenderBatches-1) and then
            // after 100 milliseconds it sees it jump to 1xx, then to 2xx where xx is something between {0..99} the
            // reason for this is that the server slows down rendering new batches to as fast as the client can consume
            // them.
            // Similarly, if a client were to send events at a faster pace than the server can consume them, the server
            // would still process the events, but would not produce new renders until it gets an ack that frees up space
            // for a new render.
            // We should never see UnacknowledgedRenderBatches.Count > _options.MaxBufferedUnacknowledgedRenderBatches

            // But if we do, it's safer to simply disable the rendering in that case too instead of allowing batches to
            Log.FullUnacknowledgedRenderBatchesQueue(_logger);

            return;
        }

        base.ProcessPendingRender();
    }

    /// <inheritdoc />
    protected override void HandleException(Exception exception)
    {
        if (exception is AggregateException aggregateException)
        {
            foreach (var innerException in aggregateException.Flatten().InnerExceptions)
            {
                Log.UnhandledExceptionRenderingComponent(_logger, innerException);
            }
        }
        else
        {
            Log.UnhandledExceptionRenderingComponent(_logger, exception);
        }

        UnhandledException?.Invoke(this, exception);
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        List<UnacknowledgedRenderBatch> batches = new();
        lock (_unacknowledgedRenderBatchesLock)
        {
            _disposing = true;
            while (_unacknowledgedRenderBatches.TryDequeue(out var entry))
            {
                batches.Add(entry);
            }
        }

        foreach (var entry in batches)
        {
            entry.CompletionSource.TrySetCanceled();
            _ = entry.RetireAsync(this);
        }
        while (_renderAcknowledgementWaiters.TryDequeue(out var waiter))
        {
            waiter.Completion.TrySetCanceled();
        }
        base.Dispose(true);
    }

    internal async Task WaitForRenderAcknowledgementsAsync()
    {
        Dispatcher.AssertAccess();
        while (_nextRenderId > _lastAcknowledgedRenderId)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _renderAcknowledgementWaiters.Enqueue((_nextRenderId, completion));

            // Acknowledgements can release backpressure and produce further queued renders.
            await completion.Task;
        }
    }

    /// <inheritdoc />
    protected override Task UpdateDisplayAsync(in Microsoft.AspNetCore.Components.RenderTree.RenderBatch batch)
    {
        if (_disposing)
        {
            // We are being disposed, so do no work.
            return CanceledTask;
        }

        // Note that we have to capture the data as a byte[] synchronously here, because
        // SignalR's SendAsync can wait an arbitrary duration before serializing the params.
        // The RenderBatch buffer will get reused by subsequent renders, so we need to
        // snapshot its contents now.
        var arrayBuilder = new ArrayBuilder<byte>(2048);
        UnacknowledgedRenderBatch pendingRender;
        try
        {
            if (_renderBatchWriter is null)
            {
                _renderBatchStream = new ArrayBuilderMemoryStream(arrayBuilder);
                _renderBatchWriter = new RenderBatchWriter(_renderBatchStream, leaveOpen: true);
            }
            else
            {
                _renderBatchStream!.ArrayBuilder = arrayBuilder;
            }

            _renderBatchWriter.Write(in batch);

            var renderId = Interlocked.Increment(ref _nextRenderId);

            pendingRender = new UnacknowledgedRenderBatch(
                renderId,
                arrayBuilder,
                new TaskCompletionSource(),
                ValueStopwatch.StartNew());

            // Buffer the rendered batches no matter what. We'll send it down immediately when the client
            // is connected or right after the client reconnects.

            _unacknowledgedRenderBatches.Enqueue(pendingRender);
        }
        catch
        {
            // if we throw prior to queueing the write, dispose the builder.
            arrayBuilder.Dispose();
            throw;
        }

        // Fire and forget the initial send for this batch (if connected). Otherwise it will be sent
        // as soon as the client reconnects.
        var _ = WriteBatchBytesAsync(pendingRender);

        return pendingRender.CompletionSource.Task;
    }

    public Task ProcessBufferedRenderBatches()
    {
        // All the batches are sent in order based on the fact that SignalR
        // provides ordering for the underlying messages and that the batches
        // are always in order.
        return Task.WhenAll(_unacknowledgedRenderBatches.Select(WriteBatchBytesAsync));
    }

    private Task WriteBatchBytesAsync(UnacknowledgedRenderBatch pending)
        => pending.SendAsync(this);

    private async Task WriteBatchBytesCoreAsync(UnacknowledgedRenderBatch pending, ArraySegment<byte> segment, CancellationToken cancellationToken)
    {
        // Send the render batch to the client
        // If the "send" operation fails (synchronously or asynchronously) or the client
        // gets disconnected simply give up. This likely means that
        // the circuit went offline while sending the data, so simply wait until the
        // client reconnects back or the circuit gets evicted because it stayed
        // disconnected for too long.

        try
        {
            if (!_client.Connected)
            {
                // If we detect that the client is offline. Simply stop trying to send the payload.
                // When the client reconnects we'll resend it.
                return;
            }

            Log.BeginUpdateDisplayAsync(_logger, pending.BatchId, segment.Count, _client.ConnectionId);
            await _client.SendAsync("JS.RenderBatch", pending.BatchId, segment, cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Acknowledgement or disposal canceled the send.
        }
        catch (Exception e)
        {
            Log.SendBatchDataFailed(_logger, e);
        }

        // We don't have to remove the entry from the list of pending batches if we fail to send it or the client fails to
        // acknowledge that it received it. We simply keep it in the queue until we receive another ack from the client for
        // a later batch (clientBatchId > thisBatchId) or the circuit becomes disconnected and we ultimately get evicted and
        // disposed.
    }

    public Task OnRenderCompletedAsync(long incomingBatchId, string? errorMessageOrNull)
    {
        // When clients send acks we know for sure they received and applied the batch.
        // We send batches right away, and hold them in memory until we receive an ACK.
        // If one or more client ACKs get lost (e.g., with long polling, client->server delivery is not guaranteed)
        // we might receive an ack for a higher batch.
        // We confirm all previous batches at that point (because receiving an ack is guarantee
        // from the client that it has received and successfully applied all batches up to that point).

        // If receive an ack for a previously acknowledged batch, its an error, as the messages are
        // guaranteed to be delivered in order, so a message for a render batch of 2 will never arrive
        // after a message for a render batch for 3.
        // If that were to be the case, it would just be enough to relax the checks here and simply skip
        // the message.

        // A batch might get lost when we send it to the client, because the client might disconnect before receiving and processing it.
        // In this case, once it reconnects the server will re-send any unacknowledged batches, some of which the
        // client might have received and even believe it did send back an acknowledgement for. The client handles
        // those by re-acknowledging.

        // Acknowledgements run outside the renderer's dispatcher, and acknowledgements for one circuit can run concurrently.
        // Claim batches under the same lock as Dispose, so another acknowledgement or Dispose can't remove the peeked batch before we dequeue it.
        // Complete and retire the claimed batches outside the lock, because completing a render can run application code.
        UnacknowledgedRenderBatch? firstAcknowledgedBatch = null;
        List<UnacknowledgedRenderBatch>? additionalAcknowledgedBatches = null;
        var lastBatchId = 0L;
        lock (_unacknowledgedRenderBatchesLock)
        {
            if (_disposing)
            {
                // Disposing so don't do work.
                return Task.CompletedTask;
            }

            if (_unacknowledgedRenderBatches.TryPeek(out var nextUnacknowledgedBatch) && incomingBatchId >= nextUnacknowledgedBatch.BatchId)
            {
                lastBatchId = nextUnacknowledgedBatch.BatchId;
                // Order is important here so that we don't prematurely dequeue the last nextUnacknowledgedBatch
                while (_unacknowledgedRenderBatches.TryPeek(out nextUnacknowledgedBatch) && nextUnacknowledgedBatch.BatchId <= incomingBatchId)
                {
                    lastBatchId = nextUnacknowledgedBatch.BatchId;
                    // At this point the queue is definitely not full, we have at least emptied one slot, so we allow a further
                    // full queue log entry the next time it fills up.
                    _unacknowledgedRenderBatches.TryDequeue(out _);
                    if (firstAcknowledgedBatch is null)
                    {
                        firstAcknowledgedBatch = nextUnacknowledgedBatch;
                    }
                    else
                    {
                        (additionalAcknowledgedBatches ??= new()).Add(nextUnacknowledgedBatch);
                    }
                }
            }
        }

        if (firstAcknowledgedBatch is null)
        {
            Log.ReceivedDuplicateBatchAck(_logger, incomingBatchId);
            return Task.CompletedTask;
        }
        else
        {
            ProcessPendingBatch(errorMessageOrNull, firstAcknowledgedBatch);
            if (additionalAcknowledgedBatches is not null)
            {
                foreach (var entry in additionalAcknowledgedBatches)
                {
                    ProcessPendingBatch(errorMessageOrNull, entry);
                }
            }

            if (lastBatchId < incomingBatchId)
            {
                // This exception is due to a bad client input, so we mark it as such to prevent logging it as a warning and
                // flooding the logs with warnings.
                throw new InvalidOperationException($"Received an acknowledgement for batch with id '{incomingBatchId}' when the last batch produced was '{lastBatchId}'.");
            }

            // Normally we will not have pending renders, but it might happen that we reached the limit of
            // available buffered renders and new renders got queued.
            // Invoke ProcessBufferedRenderRequests so that we might produce any additional batch that is
            // missing.

            // We return the task in here, but the caller doesn't await it.
            return Dispatcher.InvokeAsync(() =>
            {
                // Now we're on the sync context, check again whether we got disposed since this
                // work item was queued. If so there's nothing to do.
                if (!_disposing)
                {
                    ProcessPendingRender();
                    // Display completion has already queued the synchronous OnAfterRender callbacks
                    // ahead of this dispatcher work item, including navigation-prompt registration.
                    _lastAcknowledgedRenderId = lastBatchId;
                    while (_renderAcknowledgementWaiters.TryPeek(out var waiter) && waiter.BatchId <= lastBatchId)
                    {
                        _renderAcknowledgementWaiters.Dequeue();
                        if (errorMessageOrNull is null)
                        {
                            waiter.Completion.TrySetResult();
                        }
                        else
                        {
                            waiter.Completion.TrySetException(new InvalidOperationException(errorMessageOrNull));
                        }
                    }
                }
            });
        }
    }

    protected override IComponent ResolveComponentForRenderMode([DynamicallyAccessedMembers(Component)] Type componentType, int? parentComponentId, IComponentActivator componentActivator, IComponentRenderMode renderMode)
        => renderMode switch
        {
            InteractiveServerRenderMode or InteractiveAutoRenderMode => componentActivator.CreateInstance(componentType),
            _ => throw new NotSupportedException($"Cannot create a component of type '{componentType}' because its render mode '{renderMode}' is not supported by interactive server-side rendering."),
        };

    protected override ComponentState CreateComponentState(int componentId, IComponent component, ComponentState? parentComponentState)
    {
        return new RemoteComponentState(this, componentId, component, parentComponentState);
    }

    internal ComponentMarkerKey GetMarkerKey(RemoteComponentState remoteComponentState)
    {
        return remoteComponentState.ParentComponentState != null ?
            default :
            _webRootComponentManager!.GetRootComponentKey(remoteComponentState.ComponentId);
    }

    private void ProcessPendingBatch(string? errorMessageOrNull, UnacknowledgedRenderBatch entry)
    {
        var elapsedTime = entry.ValueStopwatch.GetElapsedTime();
        if (errorMessageOrNull == null)
        {
            Log.CompletingBatchWithoutError(_logger, entry.BatchId, elapsedTime);
        }
        else
        {
            Log.CompletingBatchWithError(_logger, entry.BatchId, errorMessageOrNull, elapsedTime);
        }

        _ = entry.RetireAsync(this);
        CompleteRender(entry.CompletionSource, errorMessageOrNull);
    }

    private static void CompleteRender(TaskCompletionSource pendingRenderInfo, string? errorMessageOrNull)
    {
        if (errorMessageOrNull == null)
        {
            pendingRenderInfo.TrySetResult();
        }
        else
        {
            pendingRenderInfo.TrySetException(new InvalidOperationException(errorMessageOrNull));
        }
    }

    internal sealed class UnacknowledgedRenderBatch
    {
        // The buffer is rented from a pool shared by all circuits, so it must not be read after it goes back to the pool.
        // Only SendAsync and RetireAsync use it, and RetireAsync returns it only after every send of the batch has completed.
        private readonly ArrayBuilder<byte> _data;
        private readonly CancellationTokenSource _sendCancellationTokenSource = new();
        private Task _sendTask = Task.CompletedTask;
        // Set under the batch lock to prevent new sends. Sends that already started may still read the buffer.
        private bool _isRetired;

        public UnacknowledgedRenderBatch(long batchId, ArrayBuilder<byte> data, TaskCompletionSource completionSource, ValueStopwatch valueStopwatch)
        {
            BatchId = batchId;
            _data = data;
            CompletionSource = completionSource;
            ValueStopwatch = valueStopwatch;
        }

        public long BatchId { get; }
        public TaskCompletionSource CompletionSource { get; }
        public ValueStopwatch ValueStopwatch { get; }

        public Task SendAsync(RemoteRenderer renderer)
        {
            // Check for retirement, start the send and track it under one lock,
            // so retirement either prevents the send or waits for it.
            lock (this)
            {
                if (_isRetired)
                {
                    return Task.CompletedTask;
                }

                var segment = new ArraySegment<byte>(_data.Buffer, 0, _data.Count);
                var sendTask = renderer.WriteBatchBytesCoreAsync(
                    this,
                    segment,
                    _sendCancellationTokenSource.Token);

                // Reconnection can resend a batch while an earlier send is still pending.
                // Each send returns its own task, but retirement must wait for all the sends that can read the buffer.
                // WhenAll combines the previously tracked task with this send. It doesn't start another send.
                _sendTask = _sendTask.IsCompletedSuccessfully ?
                    sendTask :
                    Task.WhenAll(_sendTask, sendTask);

                return sendTask;
            }
        }

        // Prevents new sends, cancels the pending ones and returns the buffer to the pool once every send has completed.
        // Only the first call does anything. Callers don't observe the returned task, so exceptions are reported to the renderer.
        public async Task RetireAsync(RemoteRenderer renderer)
        {
            // The lock is reentrant. Retiring from inside one of this batch's sends on the same thread
            // would miss that send, because SendAsync tracks it only after the send method returns.
            Debug.Assert(!Monitor.IsEntered(this), "A render batch must not be retired from inside one of its sends.");

            Task sendTask;
            lock (this)
            {
                if (_isRetired)
                {
                    return;
                }

                _isRetired = true;
                sendTask = _sendTask;
            }

            try
            {
                // Cancel runs every registered callback before it throws, so the sends are canceled even if a callback fails.
                _sendCancellationTokenSource.Cancel();
            }
            catch (Exception exception)
            {
                renderer.UnhandledException?.Invoke(renderer, exception);
            }

            try
            {
                // Cancellation doesn't interrupt a send that is already reading the buffer.
                await sendTask;
            }
            catch (Exception exception)
            {
                renderer.UnhandledException?.Invoke(renderer, exception);
            }
            finally
            {
                _data.Dispose();
                _sendCancellationTokenSource.Dispose();
            }
        }
    }

    private async Task CaptureAsyncExceptions(Task task)
    {
        try
        {
            await task;
        }
        catch (Exception exception)
        {
            UnhandledException?.Invoke(this, exception);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(100, LogLevel.Warning, "Unhandled exception rendering component: {Message}", EventName = "ExceptionRenderingComponent")]
        private static partial void UnhandledExceptionRenderingComponent(ILogger logger, string message, Exception exception);

        public static void UnhandledExceptionRenderingComponent(ILogger logger, Exception exception)
            => UnhandledExceptionRenderingComponent(logger, exception.Message, exception);

        [LoggerMessage(101, LogLevel.Debug, "Sending render batch {BatchId} of size {DataLength} bytes to client {ConnectionId}.", EventName = "BeginUpdateDisplayAsync")]
        public static partial void BeginUpdateDisplayAsync(ILogger logger, long batchId, int dataLength, string connectionId);

        [LoggerMessage(102, LogLevel.Debug, "Buffering remote render because the client on connection {ConnectionId} is disconnected.", EventName = "SkipUpdateDisplayAsync")]
        public static partial void BufferingRenderDisconnectedClient(ILogger logger, string connectionId);

        [LoggerMessage(103, LogLevel.Information, "Sending data for batch failed: {Message}", EventName = "SendBatchDataFailed")]
        private static partial void SendBatchDataFailed(ILogger logger, string message, Exception exception);

        public static void SendBatchDataFailed(ILogger logger, Exception exception)
            => SendBatchDataFailed(logger, exception.Message, exception);

        [LoggerMessage(104, LogLevel.Debug, "Completing batch {BatchId} with error: {ErrorMessage} in {ElapsedMilliseconds}ms.", EventName = "CompletingBatchWithError")]
        private static partial void CompletingBatchWithError(ILogger logger, long batchId, string errorMessage, double elapsedMilliseconds);

        public static void CompletingBatchWithError(ILogger logger, long batchId, string errorMessage, TimeSpan elapsedTime)
            => CompletingBatchWithError(logger, batchId, errorMessage, elapsedTime.TotalMilliseconds);

        [LoggerMessage(105, LogLevel.Debug, "Completing batch {BatchId} without error in {ElapsedMilliseconds}ms.", EventName = "CompletingBatchWithoutError")]
        private static partial void CompletingBatchWithoutError(ILogger logger, long batchId, double elapsedMilliseconds);

        public static void CompletingBatchWithoutError(ILogger logger, long batchId, TimeSpan elapsedTime)
            => CompletingBatchWithoutError(logger, batchId, elapsedTime.TotalMilliseconds);

        [LoggerMessage(106, LogLevel.Debug, "Received a duplicate ACK for batch id '{IncomingBatchId}'.", EventName = "ReceivedDuplicateBatchAcknowledgement")]
        public static partial void ReceivedDuplicateBatchAck(ILogger logger, long incomingBatchId);

        [LoggerMessage(107, LogLevel.Debug, "The queue of unacknowledged render batches is full.", EventName = "FullUnacknowledgedRenderBatchesQueue")]
        public static partial void FullUnacknowledgedRenderBatchesQueue(ILogger logger);
    }
}

internal readonly struct PendingRender
{
    public PendingRender(int componentId, RenderFragment renderFragment)
    {
        ComponentId = componentId;
        RenderFragment = renderFragment;
    }

    public int ComponentId { get; }
    public RenderFragment RenderFragment { get; }
}
