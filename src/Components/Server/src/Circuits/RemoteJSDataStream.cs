// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO.Pipelines;
using Microsoft.JSInterop;

namespace Microsoft.AspNetCore.Components.Server.Circuits;

internal enum RemoteJSDataStreamResult
{
    StreamDisposed,
    ChunkAccepted,
    StreamPaused,
}

internal sealed class RemoteJSDataStream : Stream
{
    private readonly RemoteJSRuntime _runtime;
    private readonly long _streamId;
    private readonly long _totalLength;
    private readonly int _chunkSize;
    private readonly TimeSpan _jsInteropDefaultCallTimeout;
    private readonly CancellationToken _streamCancellationToken;
    private readonly CancellationTokenSource _streamCancellationTokenSource;
    private readonly CancellationTokenSource _timeoutCancellationTokenSource = new();
    private readonly Stream _pipeReaderStream;
    private readonly Pipe _pipe;
    private long _bytesRead;
    private long _expectedChunkId;
    private DateTimeOffset _lastDataReceivedTime;
    private Task<FlushResult>? _pendingFlushTask;
    private Task? _resumeTask;
    private bool _backpressureObserved;
    private int _pipeCompleted;
    private bool _disposed;

    public static async Task<RemoteJSDataStreamResult> ReceiveData(RemoteJSRuntime runtime, long streamId, long chunkId, byte[] chunk, string error)
    {
        if (!runtime.RemoteJSDataStreamInstances.TryGetValue(streamId, out var instance))
        {
            // There is no data stream with the given identifier. It may have already been disposed.
            // We notify JS that the stream has been cancelled/disposed.
            return RemoteJSDataStreamResult.StreamDisposed;
        }

        return await instance.ReceiveData(chunkId, chunk, error);
    }

    public static async ValueTask<RemoteJSDataStream> CreateRemoteJSDataStreamAsync(
        RemoteJSRuntime runtime,
        IJSStreamReference jsStreamReference,
        long totalLength,
        long signalRMaximumIncomingBytes,
        TimeSpan jsInteropDefaultCallTimeout,
        CancellationToken cancellationToken = default)
    {
        // Enforce minimum 1 kb, maximum 50 kb, SignalR message size.
        // We budget 512 bytes overhead for the transfer, thus leaving at least 512 bytes for data
        // transfer per chunk with a 1 kb message size.
        // Additionally, to maintain interactivity, we put an upper limit of 50 kb on the message size.
        var chunkSize = signalRMaximumIncomingBytes > 1024 ?
            (int)Math.Min(signalRMaximumIncomingBytes, 50 * 1024) - 512 :
            throw new ArgumentException($"SignalR MaximumIncomingBytes must be at least 1 kb.");

        var streamId = runtime.RemoteJSDataStreamNextInstanceId++;
        var remoteJSDataStream = new RemoteJSDataStream(runtime, streamId, totalLength, chunkSize, jsInteropDefaultCallTimeout, cancellationToken);

        try
        {
            await runtime.InvokeVoidAsync("Blazor._internal.sendJSDataStream", jsStreamReference, streamId, chunkSize);
            return remoteJSDataStream;
        }
        catch
        {
            await remoteJSDataStream.CompletePipeAndDisposeStream();
            throw;
        }
    }

    private RemoteJSDataStream(
        RemoteJSRuntime runtime,
        long streamId,
        long totalLength,
        int chunkSize,
        TimeSpan jsInteropDefaultCallTimeout,
        CancellationToken cancellationToken)
    {
        _runtime = runtime;
        _streamId = streamId;
        _totalLength = totalLength;
        _chunkSize = chunkSize;
        _jsInteropDefaultCallTimeout = jsInteropDefaultCallTimeout;
        _streamCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _streamCancellationToken = _streamCancellationTokenSource.Token;

        _lastDataReceivedTime = DateTimeOffset.UtcNow;

        _pipe = new Pipe();
        _pipeReaderStream = _pipe.Reader.AsStream();
        PipeReader = _pipe.Reader;

        _runtime.RemoteJSDataStreamInstances.Add(_streamId, this);
        _ = MonitorForTimeoutAsync();
    }

    /// <summary>
    /// Gets a <see cref="PipeReader"/> to directly read data sent by the JavaScript client.
    /// </summary>
    public PipeReader PipeReader { get; }

    private async Task<RemoteJSDataStreamResult> ReceiveData(long chunkId, byte[] chunk, string error)
    {
        try
        {
            if (!string.IsNullOrEmpty(error))
            {
                throw new InvalidOperationException($"An error occurred while reading the remote stream: {error}");
            }

            if (_backpressureObserved && chunkId > _expectedChunkId)
            {
                _lastDataReceivedTime = DateTimeOffset.UtcNow;
                return RemoteJSDataStreamResult.StreamPaused;
            }

            if (chunkId != _expectedChunkId)
            {
                throw new EndOfStreamException($"Out of sequence chunk received, expected {_expectedChunkId}, but received {chunkId}.");
            }

            if (_pendingFlushTask is not null)
            {
                if (!_pendingFlushTask.IsCompleted)
                {
                    _backpressureObserved = true;
                    _lastDataReceivedTime = DateTimeOffset.UtcNow;
                    _resumeTask ??= ResumeAfterFlushAsync(_pendingFlushTask);
                    return RemoteJSDataStreamResult.StreamPaused;
                }

                await _pendingFlushTask;
                _pendingFlushTask = null;
                _resumeTask = null;
            }

            _backpressureObserved = false;
            ++_expectedChunkId;

            if (chunk.Length == 0)
            {
                throw new EndOfStreamException("The incoming data chunk cannot be empty.");
            }

            if (chunk.Length > _chunkSize)
            {
                throw new EndOfStreamException("The incoming data chunk exceeded the permitted length.");
            }

            _bytesRead += chunk.Length;

            if (_bytesRead > _totalLength)
            {
                throw new EndOfStreamException($"The incoming data stream declared a length {_totalLength}, but {_bytesRead} bytes were sent.");
            }

            // Start timeout _after_ performing validations on data.
            _lastDataReceivedTime = DateTimeOffset.UtcNow;

            chunk.CopyTo(_pipe.Writer.GetMemory(chunk.Length));
            _pipe.Writer.Advance(chunk.Length);
            var flushTask = _pipe.Writer.FlushAsync(_streamCancellationToken);
            if (flushTask.IsCompletedSuccessfully)
            {
                flushTask.GetAwaiter().GetResult();
            }
            else
            {
                _pendingFlushTask = flushTask.AsTask();
            }

            if (_bytesRead == _totalLength)
            {
                if (_pendingFlushTask is null)
                {
                    await CompletePipeAndDisposeStream();
                }
                else
                {
                    _ = CompletePipeAfterFlushAsync(_pendingFlushTask);
                }
            }

            return RemoteJSDataStreamResult.ChunkAccepted;
        }
        catch (Exception e)
        {
            await CompletePipeAndDisposeStream(e);

            // Fatal exception, crush the circuit. A well behaved client
            // should not result in this type of exception.
            if (e is EndOfStreamException)
            {
                throw;
            }

            return RemoteJSDataStreamResult.StreamDisposed;
        }
    }

    private async Task CompletePipeAfterFlushAsync(Task<FlushResult> pendingFlushTask)
    {
        Exception? exception = null;

        try
        {
            await pendingFlushTask;
        }
        catch (Exception ex)
        {
            exception = ex;
        }

        await CompletePipeAndDisposeStream(exception);
    }

    private async Task ResumeAfterFlushAsync(Task<FlushResult> pendingFlushTask)
    {
        try
        {
            await pendingFlushTask;
        }
        catch (Exception)
        {
            // The retried chunk observes the pending flush failure and completes the pipe.
        }

        _lastDataReceivedTime = DateTimeOffset.UtcNow;
        try
        {
            await _runtime.ResumeJSDataStreamAsync(_streamId);
        }
        catch (Exception ex)
        {
            if (!_disposed)
            {
                await CompletePipeAndDisposeStream(ex);
            }
        }
    }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => _totalLength;

    public override long Position
    {
        get => _pipeReaderStream.Position;
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
        // No-op
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override int Read(byte[] buffer, int offset, int count)
        => throw new NotSupportedException("Synchronous reads are not supported.");

    public override long Seek(long offset, SeekOrigin origin)
        => throw new NotSupportedException();

    public override void SetLength(long value)
        => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
        => throw new NotSupportedException();

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        using var linkedCts = ValueLinkedCancellationTokenSource.Create(_streamCancellationToken, cancellationToken);
        return await _pipeReaderStream.ReadAsync(buffer.AsMemory(offset, count), linkedCts.Token);
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        using var linkedCts = ValueLinkedCancellationTokenSource.Create(_streamCancellationToken, cancellationToken);
        return await _pipeReaderStream.ReadAsync(buffer, linkedCts.Token);
    }

    private async Task MonitorForTimeoutAsync()
    {
        try
        {
            if (_jsInteropDefaultCallTimeout == Timeout.InfiniteTimeSpan)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, _timeoutCancellationTokenSource.Token);
                return;
            }

            while (!_disposed)
            {
                if (_bytesRead == _totalLength)
                {
                    // The final flush can remain backpressured, but no more data is expected.
                    await Task.Delay(Timeout.InfiniteTimeSpan, _timeoutCancellationTokenSource.Token);
                    return;
                }

                if (_backpressureObserved && _resumeTask is { IsCompleted: false })
                {
                    await _resumeTask.WaitAsync(_timeoutCancellationTokenSource.Token);
                    continue;
                }

                var remainingTime = _lastDataReceivedTime.Add(_jsInteropDefaultCallTimeout) - DateTimeOffset.UtcNow;
                if (remainingTime > TimeSpan.Zero)
                {
                    await Task.Delay(remainingTime, _timeoutCancellationTokenSource.Token);
                    continue;
                }

                // Dispose of the stream if a chunk isn't received within the jsInteropDefaultCallTimeout.
                var timeoutException = new TimeoutException("Did not receive any data in the allotted time.");
                await CompletePipeAndDisposeStream(timeoutException);
                _runtime.RaiseUnhandledException(timeoutException);
                return;
            }
        }
        catch (OperationCanceledException) when (_timeoutCancellationTokenSource.IsCancellationRequested)
        {
        }
        finally
        {
            _timeoutCancellationTokenSource.Dispose();
        }
    }

    /// <summary>
    /// For testing purposes only.
    ///
    /// Triggers the timeout on the next check.
    /// </summary>
    internal void InvalidateLastDataReceivedTimeForTimeout()
    {
        _lastDataReceivedTime = _lastDataReceivedTime.Subtract(_jsInteropDefaultCallTimeout);
    }

    private async Task CompletePipeAndDisposeStream(Exception? ex = null)
    {
        if (Interlocked.Exchange(ref _pipeCompleted, 1) == 0)
        {
            await _pipe.Writer.CompleteAsync(ex);
        }

        Dispose(true);
    }

    protected override void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (disposing)
        {
            _runtime.RemoteJSDataStreamInstances.Remove(_streamId);
            if (_pendingFlushTask is { IsCompleted: false })
            {
                _streamCancellationTokenSource.Cancel();
            }

            _streamCancellationTokenSource.Dispose();

            if (Interlocked.Exchange(ref _pipeCompleted, 1) == 0)
            {
                _pipe.Writer.Complete();
            }

            _timeoutCancellationTokenSource.Cancel();
        }
    }

    // A helper for creating and disposing linked CancellationTokenSources
    // without allocating, when possible.
    // Internal for testing.
    internal readonly struct ValueLinkedCancellationTokenSource : IDisposable
    {
        private readonly CancellationTokenSource? _linkedCts;

        public readonly CancellationToken Token;

        // For testing.
        internal bool HasLinkedCancellationTokenSource => _linkedCts is not null;

        public static ValueLinkedCancellationTokenSource Create(
            CancellationToken token1, CancellationToken token2)
        {
            if (!token1.CanBeCanceled)
            {
                return new(linkedCts: null, token2);
            }

            if (!token2.CanBeCanceled)
            {
                return new(linkedCts: null, token1);
            }

            var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(token1, token2);
            return new(linkedCts, linkedCts.Token);
        }

        private ValueLinkedCancellationTokenSource(CancellationTokenSource? linkedCts, CancellationToken token)
        {
            _linkedCts = linkedCts;
            Token = token;
        }

        public void Dispose()
        {
            _linkedCts?.Dispose();
        }
    }
}
