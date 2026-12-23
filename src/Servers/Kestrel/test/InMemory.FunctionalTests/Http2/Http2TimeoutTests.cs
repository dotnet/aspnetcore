// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http2;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Infrastructure;
using Microsoft.AspNetCore.InternalTesting;
using Moq;

namespace Microsoft.AspNetCore.Server.Kestrel.Core.Tests;

public class Http2TimeoutTests : Http2TestBase
{
    [Fact]
    public async Task ReadRate_StreamRecycledAfterCollection_QueuedTimeoutDoesNotAbortNewRequest()
    {
        _serviceContext.ServerOptions.Limits.MinRequestBodyDataRate = new MinDataRate(100, TimeSpan.FromSeconds(2.5));
        var firstStream = new TaskCompletionSource<Http2Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStream = new TaskCompletionSource<Http2Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var collected = new TaskCompletionSource<IReadOnlyList<long>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCollection = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await InitializeConnectionAsync(async context =>
        {
            var stream = Assert.IsAssignableFrom<Http2Stream>(context.Features.Get<IHttp2StreamIdFeature>());
            (stream.StreamId == 1 ? firstStream : secondStream).SetResult(stream);
            await _readRateApplication(context);
            Assert.False(context.RequestAborted.IsCancellationRequested);
        });

        var realLimiter = _timeoutControl.RequestBodyDataRateLimiter;
        var interceptedLimiter = new Mock<IRequestBodyDataRateLimiter>();
        interceptedLimiter.Setup(l => l.CollectTimedOutStreamIds()).Returns(() =>
        {
            var targets = realLimiter.CollectTimedOutStreamIds();
            collected.SetResult(targets);
            releaseCollection.Task.DefaultTimeout().GetAwaiter().GetResult();
            return targets;
        });
        _mockTimeoutControl.SetupGet(c => c.RequestBodyDataRateLimiter).Returns(interceptedLimiter.Object);

        await StartStreamAsync(1, ReadRateRequestHeaders(0), endStream: false);
        await ExpectReadRateResponseStartedAsync(1);
        var original = await firstStream.Task.DefaultTimeout();
        AdvanceTime(TimeSpan.FromSeconds(2));

        // The real heartbeat selects the old ID. Hold its result until the connection has
        // completed and recycled that stream; no timeout or target is synthesized by the test.
        var heartbeat = Task.Run(() => AdvanceTime(Heartbeat.Interval));
        try
        {
            Assert.Equal(new long[] { 1 }, await collected.Task.DefaultTimeout());
            await SendDataAsync(1, Array.Empty<byte>(), endStream: true);
            await ExpectReadRateResponseEndAsync(1);
            await _runningStreams[1].Task.DefaultTimeout();

            await StartStreamAsync(3, ReadRateRequestHeaders(0), endStream: false);
            await ExpectReadRateResponseStartedAsync(3);
            Assert.Same(original, await secondStream.Task.DefaultTimeout());
            Assert.Equal(3, original.StreamId);

            releaseCollection.SetResult();
            await heartbeat.DefaultTimeout();

            // Processing the PING requires another loop iteration, after draining queued resets.
            await SendPingAsync(Http2PingFrameFlags.NONE);
            await ExpectAsync(Http2FrameType.PING, withLength: 8, withFlags: (byte)Http2PingFrameFlags.ACK, withStreamId: 0);

            await SendDataAsync(3, Array.Empty<byte>(), endStream: true);
            await ExpectReadRateResponseEndAsync(3);
            _mockConnectionContext.Verify(c => c.Abort(It.IsAny<ConnectionAbortedException>()), Times.Never);
            await StopConnectionAsync(expectedLastStreamId: 3, ignoreNonGoAwayFrames: false);
            AssertConnectionNoError();
        }
        finally
        {
            releaseCollection.TrySetResult();
            await heartbeat.DefaultTimeout();
        }
    }

    [Fact]
    public async Task ReadRate_SlowHeaderBlock_PausesAccountingAndPreservesHistory()
    {
        var limits = _serviceContext.ServerOptions.Limits;
        limits.MinRequestBodyDataRate = new MinDataRate(100, TimeSpan.FromSeconds(2.5));
        limits.RequestHeadersTimeout = TimeSpan.FromSeconds(20);
        var resumeReading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await InitializeConnectionAsync(async context =>
        {
            if (context.Request.Path == "/600")
            {
                var buffer = new byte[600];
                await context.Request.Body.ReadExactlyAsync(buffer);
                await context.Response.Body.WriteAsync(new byte[1]);
                await resumeReading.Task;

                var read = context.Request.Body.ReadAsync(buffer);
                await context.Response.Body.WriteAsync(new byte[1]);
                await read;
            }
            else
            {
                await _readRateApplication(context);
            }
        });

        try
        {
            await StartStreamAsync(1, ReadRateRequestHeaders(600), endStream: false);
            await SendDataAsync(1, new byte[600], endStream: false);
            await ExpectReadRateResponseStartedAsync(1);
            await StartStreamAsync(3, ReadRateRequestHeaders(0), endStream: false);
            await ExpectReadRateResponseStartedAsync(3);

            // Stream 3 keeps aggregate timing active while stream 1 pauses application reads.
            // After resuming, their elapsed times are 5 and 3 seconds respectively.
            AdvanceTime(TimeSpan.FromSeconds(3));
            resumeReading.SetResult();
            await ExpectReadRateSignalAsync(1);
            AdvanceTime(TimeSpan.FromSeconds(2));

            await SendHeadersAsync(5, Http2HeadersFrameFlags.END_STREAM, ReadRateRequestHeaders(0));
            await SendEmptyContinuationFrameAsync(5, Http2ContinuationFrameFlags.NONE);
            Assert.Equal(TimeoutReason.RequestHeaders, _timeoutControl.TimerReason);
            AdvanceTime(TimeSpan.FromSeconds(5));
            await SendEmptyContinuationFrameAsync(5, Http2ContinuationFrameFlags.NONE);
            AdvanceTime(TimeSpan.FromSeconds(5));
            _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

            await SendEmptyContinuationFrameAsync(5, Http2ContinuationFrameFlags.END_HEADERS);
            await ExpectReadRateResponseStartedAsync(5);
            await ExpectReadRateResponseEndAsync(5);
            Assert.Equal(TimeoutReason.None, _timeoutControl.TimerReason);

            // The ten-second header delay exceeds the six-second byte budget, but neither
            // advances accounting nor discards the 600 bytes protecting both pending reads.
            AdvanceTime(TimeSpan.FromSeconds(0.5));
            _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);
            await SendPingAsync(Http2PingFrameFlags.NONE);
            await ExpectAsync(Http2FrameType.PING, withLength: 8, withFlags: (byte)Http2PingFrameFlags.ACK, withStreamId: 0);

            AdvanceTime(TimeSpan.FromSeconds(1));
            _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);
            await WaitForStreamErrorAsync(3, Http2ErrorCode.INTERNAL_ERROR, expectedErrorMessage: null);

            // Aggregate time is now 6.5 seconds, but stream 1 has only used 4.5 seconds.
            // It must keep its own byte credit until its original six-second budget expires.
            AdvanceTime(TimeSpan.FromSeconds(1));
            await SendPingAsync(Http2PingFrameFlags.NONE);
            await ExpectAsync(Http2FrameType.PING, withLength: 8, withFlags: (byte)Http2PingFrameFlags.ACK, withStreamId: 0);
            AdvanceTime(TimeSpan.FromSeconds(1));
            await WaitForStreamErrorAsync(1, Http2ErrorCode.INTERNAL_ERROR, expectedErrorMessage: null);

            _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.RequestHeaders), Times.Never);
            _mockConnectionContext.Verify(c => c.Abort(It.IsAny<ConnectionAbortedException>()), Times.Never);
            await StopConnectionAsync(expectedLastStreamId: 5, ignoreNonGoAwayFrames: false);
            AssertConnectionNoError();
        }
        finally
        {
            resumeReading.TrySetResult();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(10)]
    [InlineData(100)]
    public async Task ReadRate_StreamsUploadInBatches_AggregateProgressPreventsResets(int streamCount)
    {
        _serviceContext.ServerOptions.Limits.MinRequestBodyDataRate = new MinDataRate(100, TimeSpan.FromSeconds(2.5));
        var batch = new byte[600];

        await InitializeConnectionAsync(async context =>
        {
            var buffer = new byte[batch.Length];
            var read = context.Request.Body.ReadExactlyAsync(buffer);
            await context.Response.Body.WriteAsync(new byte[1]);
            await read;

            var end = context.Request.Body.ReadAsync(buffer);
            await context.Response.Body.WriteAsync(new byte[1]);
            Assert.Equal(0, await end);
        });

        for (var i = 0; i < streamCount; i++)
        {
            var streamId = (i * 2) + 1;
            await StartStreamAsync(streamId, ReadRateRequestHeaders(batch.Length), endStream: false);
            await ExpectReadRateResponseStartedAsync(streamId);
        }

        // All streams have pending body reads. Only one receives bytes per three-second batch,
        // keeping the aggregate at 200 B/s while the other streams exceed their own grace periods.
        for (var i = 0; i < streamCount; i++)
        {
            var streamId = (i * 2) + 1;
            await SendDataAsync(streamId, batch, endStream: false);
            await ExpectReadRateSignalAsync(streamId);
            AdvanceTime(TimeSpan.FromSeconds(3));
        }

        for (var i = 0; i < streamCount; i++)
        {
            var streamId = (i * 2) + 1;
            await SendDataAsync(streamId, Array.Empty<byte>(), endStream: true);
            await ExpectReadRateResponseEndAsync(streamId);
        }

        _mockConnectionContext.Verify(c => c.Abort(It.IsAny<ConnectionAbortedException>()), Times.Never);
        await StopConnectionAsync(expectedLastStreamId: (streamCount * 2) - 1, ignoreNonGoAwayFrames: false);
        AssertConnectionNoError();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task ReadRate_AggregateTimeout_ResetsSlowStreamsButPreservesRunningRequest(int slowStreamCount)
    {
        _serviceContext.ServerOptions.Limits.MinRequestBodyDataRate = new MinDataRate(100, TimeSpan.FromSeconds(2.5));
        var completeUnrelatedRequest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var unrelatedStreamId = (slowStreamCount * 2) + 1;

        await InitializeConnectionAsync(async context =>
        {
            if (context.Request.Path == "/unrelated")
            {
                await context.Response.Body.WriteAsync(new byte[1]);
                await completeUnrelatedRequest.Task;
                Assert.False(context.RequestAborted.IsCancellationRequested);
                await context.Response.Body.WriteAsync(new byte[1]);
            }
            else
            {
                await _readRateApplication(context);
            }
        });

        try
        {
            for (var i = 0; i < slowStreamCount; i++)
            {
                var streamId = (i * 2) + 1;
                await StartStreamAsync(streamId, ReadRateRequestHeaders(600), endStream: false);
                await SendDataAsync(streamId, new byte[600], endStream: false);
                await ExpectReadRateResponseStartedAsync(streamId);
            }

            var unrelatedHeaders = ReadRateRequestHeaders(0)
                .Select(header => header.Key == ":path" ? new KeyValuePair<string, string>(header.Key, "/unrelated") : header);
            await StartStreamAsync(unrelatedStreamId, unrelatedHeaders, endStream: true);
            await ExpectReadRateResponseStartedAsync(unrelatedStreamId);

            // Credit is additive: N * 600 bytes permits N * 6 seconds at 100 B/s.
            AdvanceTime(TimeSpan.FromSeconds((slowStreamCount * 6) - 0.5));
            _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);
            _mockConnectionContext.Verify(c => c.Abort(It.IsAny<ConnectionAbortedException>()), Times.Never);

            AdvanceTime(TimeSpan.FromSeconds(1));

            var remainingStreamIds = Enumerable.Range(0, slowStreamCount).Select(i => (i * 2) + 1).ToHashSet();
            while (remainingStreamIds.Count > 0)
            {
                var frame = await ReceiveFrameAsync();
                Assert.Equal(Http2FrameType.RST_STREAM, frame.Type);
                Assert.Equal(Http2ErrorCode.INTERNAL_ERROR, frame.RstStreamErrorCode);
                Assert.True(remainingStreamIds.Remove(frame.StreamId), $"Unexpected or duplicate reset for stream {frame.StreamId}.");
            }

            completeUnrelatedRequest.SetResult();
            await ExpectReadRateSignalAsync(unrelatedStreamId);
            await ExpectReadRateResponseEndAsync(unrelatedStreamId);

            var nextStreamId = unrelatedStreamId + 2;
            await StartStreamAsync(nextStreamId, ReadRateRequestHeaders(0), endStream: true);
            await ExpectReadRateResponseStartedAsync(nextStreamId);
            await ExpectReadRateResponseEndAsync(nextStreamId);

            _mockConnectionContext.Verify(c => c.Abort(It.IsAny<ConnectionAbortedException>()), Times.Never);
            await StopConnectionAsync(expectedLastStreamId: nextStreamId, ignoreNonGoAwayFrames: false);
            AssertConnectionNoError();
        }
        finally
        {
            completeUnrelatedRequest.TrySetResult();
        }
    }

    [Fact]
    public async Task ReadRate_DisabledAfterReadingStarts_ResetsOnlySlowStream()
    {
        _serviceContext.ServerOptions.Limits.MinRequestBodyDataRate = new MinDataRate(100, TimeSpan.FromSeconds(2.5));
        var completeUnrelatedRequest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await InitializeConnectionAsync(async context =>
        {
            if (context.Request.Path == "/unrelated")
            {
                await context.Response.Body.WriteAsync(new byte[1]);
                await completeUnrelatedRequest.Task;
                Assert.False(context.RequestAborted.IsCancellationRequested);
                await context.Response.Body.WriteAsync(new byte[1]);
            }
            else
            {
                var read = context.Request.Body.ReadAsync(new byte[1]);
                Assert.False(read.IsCompleted);
                context.Features.Get<IHttpMinRequestBodyDataRateFeature>().MinDataRate = null;
                await context.Response.Body.WriteAsync(new byte[1]);
                await read;
            }
        });

        try
        {
            await StartStreamAsync(1, ReadRateRequestHeaders(0), endStream: false);
            await ExpectReadRateResponseStartedAsync(1);

            var unrelatedHeaders = ReadRateRequestHeaders(0)
                .Select(header => header.Key == ":path" ? new KeyValuePair<string, string>(header.Key, "/unrelated") : header);
            await StartStreamAsync(3, unrelatedHeaders, endStream: true);
            await ExpectReadRateResponseStartedAsync(3);

            AdvanceTime(TimeSpan.FromSeconds(3));
            await WaitForStreamErrorAsync(1, Http2ErrorCode.INTERNAL_ERROR, expectedErrorMessage: null);

            completeUnrelatedRequest.SetResult();
            await ExpectReadRateSignalAsync(3);
            await ExpectReadRateResponseEndAsync(3);

            await SendPingAsync(Http2PingFrameFlags.NONE);
            await ExpectAsync(Http2FrameType.PING, withLength: 8, withFlags: (byte)Http2PingFrameFlags.ACK, withStreamId: 0);
            _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);
            _mockConnectionContext.Verify(c => c.Abort(It.IsAny<ConnectionAbortedException>()), Times.Never);
            await StopConnectionAsync(expectedLastStreamId: 3, ignoreNonGoAwayFrames: false);
            AssertConnectionNoError();
        }
        finally
        {
            completeUnrelatedRequest.TrySetResult();
        }
    }

    [Fact]
    public async Task ReadRate_CompletedStreamCreditSurvives_NewStreamDoesNotRestartAggregateGracePeriod()
    {
        _serviceContext.ServerOptions.Limits.MinRequestBodyDataRate = new MinDataRate(100, TimeSpan.FromSeconds(2.5));
        await InitializeConnectionAsync(_readRateApplication);

        await StartStreamAsync(1, ReadRateRequestHeaders(0), endStream: false);
        await ExpectReadRateResponseStartedAsync(1);

        await StartStreamAsync(3, ReadRateRequestHeaders(600), endStream: false);
        await SendDataAsync(3, new byte[600], endStream: true);
        await ExpectReadRateResponseStartedAsync(3);
        await ExpectReadRateResponseEndAsync(3);

        // Stream 3 has finished, but its bytes still protect stream 1.
        AdvanceTime(TimeSpan.FromSeconds(5.5));
        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        await StartStreamAsync(5, ReadRateRequestHeaders(0), endStream: false);
        await ExpectReadRateResponseStartedAsync(5);
        AdvanceTime(TimeSpan.FromSeconds(1));

        await WaitForStreamErrorAsync(1, Http2ErrorCode.INTERNAL_ERROR, expectedErrorMessage: null);

        // The aggregate has expired, but stream 5 is still within its own grace period.
        await SendDataAsync(5, Array.Empty<byte>(), endStream: true);
        await ExpectReadRateResponseEndAsync(5);
        _mockConnectionContext.Verify(c => c.Abort(It.IsAny<ConnectionAbortedException>()), Times.Never);

        await StopConnectionAsync(expectedLastStreamId: 5, ignoreNonGoAwayFrames: false);
        AssertConnectionNoError();
    }

    [Fact]
    public async Task ReadRate_AggregateTimeoutWithOnlyNewStreamWithinGracePeriod_DoesNotResetStream()
    {
        _serviceContext.ServerOptions.Limits.MinRequestBodyDataRate = new MinDataRate(100, TimeSpan.FromSeconds(2.5));
        await InitializeConnectionAsync(_readRateApplication);

        await StartStreamAsync(1, ReadRateRequestHeaders(600), endStream: false);
        await SendDataAsync(1, new byte[600], endStream: false);
        await ExpectReadRateResponseStartedAsync(1);
        AdvanceTime(TimeSpan.FromSeconds(5.5));
        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        await StartStreamAsync(3, ReadRateRequestHeaders(0), endStream: false);
        await ExpectReadRateResponseStartedAsync(3);
        await SendDataAsync(1, Array.Empty<byte>(), endStream: true);
        await ExpectReadRateResponseEndAsync(1);

        // The overlapping bodies preserve aggregate history, but the only remaining
        // stream has been waiting for one second and is not eligible for a reset.
        AdvanceTime(TimeSpan.FromSeconds(1));
        _mockConnectionContext.Verify(c => c.Abort(It.IsAny<ConnectionAbortedException>()), Times.Never);

        await SendDataAsync(3, Array.Empty<byte>(), endStream: true);
        await ExpectReadRateResponseEndAsync(3);

        _mockConnectionContext.Verify(c => c.Abort(It.IsAny<ConnectionAbortedException>()), Times.Never);
        await StopConnectionAsync(expectedLastStreamId: 3, ignoreNonGoAwayFrames: false);
        AssertConnectionNoError();
    }

    [Fact]
    public async Task ReadRate_ApplicationPausesReading_PreservesCreditAndExcludesPausedTime()
    {
        _serviceContext.ServerOptions.Limits.MinRequestBodyDataRate = new MinDataRate(100, TimeSpan.FromSeconds(2.5));
        var resumeReading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await InitializeConnectionAsync(async context =>
        {
            var buffer = new byte[600];
            await context.Request.Body.ReadExactlyAsync(buffer);
            await context.Response.Body.WriteAsync(new byte[1]);
            await resumeReading.Task;

            var read = context.Request.Body.ReadAsync(buffer);
            await context.Response.Body.WriteAsync(new byte[1]);
            await read;
        });

        try
        {
            await StartStreamAsync(1, ReadRateRequestHeaders(600), endStream: false);
            await SendDataAsync(1, new byte[600], endStream: false);
            await ExpectReadRateResponseStartedAsync(1);

            // The first heartbeat accounts for the final read interval before pausing.
            AdvanceTime(Heartbeat.Interval);
            AdvanceTime(TimeSpan.FromSeconds(30));
            _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

            resumeReading.SetResult();
            await ExpectReadRateSignalAsync(1);
            AdvanceTime(TimeSpan.FromSeconds(4.5));
            _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

            AdvanceTime(TimeSpan.FromSeconds(1));
            await WaitForStreamErrorAsync(1, Http2ErrorCode.INTERNAL_ERROR, expectedErrorMessage: null);
            _mockConnectionContext.Verify(c => c.Abort(It.IsAny<ConnectionAbortedException>()), Times.Never);
        }
        finally
        {
            resumeReading.TrySetResult();
        }
    }

    private async Task ExpectReadRateResponseStartedAsync(int streamId)
    {
        var headers = await ReceiveFrameAsync();
        Assert.Equal(Http2FrameType.HEADERS, headers.Type);
        Assert.Equal(streamId, headers.StreamId);
        Assert.Equal((byte)Http2HeadersFrameFlags.END_HEADERS, headers.Flags);
        await ExpectReadRateSignalAsync(streamId);
    }

    private async Task ExpectReadRateSignalAsync(int streamId)
    {
        await ExpectAsync(Http2FrameType.DATA, withLength: 1, withFlags: (byte)Http2DataFrameFlags.NONE, withStreamId: streamId);
    }

    private async Task ExpectReadRateResponseEndAsync(int streamId)
    {
        await ExpectAsync(Http2FrameType.DATA, withLength: 0, withFlags: (byte)Http2DataFrameFlags.END_STREAM, withStreamId: streamId);
    }

    [Fact]
    public async Task Preamble_NotReceivedInitially_WithinKeepAliveTimeout_ClosesConnection()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        CreateConnection();

        _connectionTask = _connection.ProcessRequestsAsync(new DummyApplication(_noopApplication));

        AdvanceTime(limits.KeepAliveTimeout + Heartbeat.Interval);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        AdvanceTime(TimeSpan.FromTicks(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.KeepAlive), Times.Once);

        await WaitForConnectionStopAsync(expectedLastStreamId: 0, ignoreNonGoAwayFrames: false);

        _mockTimeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task HEADERS_NotReceivedInitially_WithinKeepAliveTimeout_ClosesConnection()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        await InitializeConnectionAsync(_noopApplication);

        AdvanceTime(limits.KeepAliveTimeout + Heartbeat.Interval);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        AdvanceTime(TimeSpan.FromTicks(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.KeepAlive), Times.Once);

        await WaitForConnectionStopAsync(expectedLastStreamId: 0, ignoreNonGoAwayFrames: false);

        _mockTimeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task HEADERS_NotReceivedAfterFirstRequest_WithinKeepAliveTimeout_ClosesConnection()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        await InitializeConnectionAsync(_noopApplication);

        AdvanceTime(limits.KeepAliveTimeout + Heartbeat.Interval);

        // keep-alive timeout set but not fired.
        _mockTimeoutControl.Verify(c => c.SetTimeout(It.IsAny<TimeSpan>(), TimeoutReason.KeepAlive), Times.Once);
        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        // The KeepAlive timeout is set when the stream completes processing on a background thread, so we need to hook the
        // keep-alive set afterwards to make a reliable test.
        var setTimeoutTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _mockTimeoutControl.Setup(c => c.SetTimeout(It.IsAny<TimeSpan>(), TimeoutReason.KeepAlive)).Callback<TimeSpan, TimeoutReason>((t, r) =>
        {
            _timeoutControl.SetTimeout(t, r);
            setTimeoutTcs.SetResult();
        });

        // Send continuation frame to verify intermediate request header timeout doesn't interfere with keep-alive timeout.
        await SendHeadersAsync(1, Http2HeadersFrameFlags.END_STREAM, _browserRequestHeaders);
        await SendEmptyContinuationFrameAsync(1, Http2ContinuationFrameFlags.END_HEADERS);

        _mockTimeoutControl.Verify(c => c.SetTimeout(It.IsAny<TimeSpan>(), TimeoutReason.RequestHeaders), Times.Once);

        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 36,
            withFlags: (byte)(Http2HeadersFrameFlags.END_HEADERS | Http2HeadersFrameFlags.END_STREAM),
            withStreamId: 1);

        await setTimeoutTcs.Task.DefaultTimeout();

        AdvanceTime(limits.KeepAliveTimeout + Heartbeat.Interval);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        AdvanceTime(TimeSpan.FromTicks(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.KeepAlive), Times.Once);

        await WaitForConnectionStopAsync(expectedLastStreamId: 1, ignoreNonGoAwayFrames: false);
        AssertConnectionEndReason(ConnectionEndReason.KeepAliveTimeout);

        _mockTimeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task PING_WithinKeepAliveTimeout_ResetKeepAliveTimeout()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        CreateConnection();

        await InitializeConnectionAsync(_noopApplication);

        // Connection starts and sets keep alive timeout
        _mockTimeoutControl.Verify(c => c.SetTimeout(It.IsAny<TimeSpan>(), TimeoutReason.KeepAlive), Times.Once);
        _mockTimeoutControl.Verify(c => c.ResetTimeout(It.IsAny<TimeSpan>(), TimeoutReason.KeepAlive), Times.Never);

        await SendPingAsync(Http2PingFrameFlags.NONE);
        await ExpectAsync(Http2FrameType.PING,
            withLength: 8,
            withFlags: (byte)Http2PingFrameFlags.ACK,
            withStreamId: 0);

        // Server resets keep alive timeout
        _mockTimeoutControl.Verify(c => c.ResetTimeout(It.IsAny<TimeSpan>(), TimeoutReason.KeepAlive), Times.Once);
    }

    [Fact]
    public async Task PING_NoKeepAliveTimeout_DoesNotResetKeepAliveTimeout()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        CreateConnection();

        await InitializeConnectionAsync(_echoApplication);

        // Connection starts and sets keep alive timeout
        _mockTimeoutControl.Verify(c => c.SetTimeout(It.IsAny<TimeSpan>(), TimeoutReason.KeepAlive), Times.Once);
        _mockTimeoutControl.Verify(c => c.ResetTimeout(It.IsAny<TimeSpan>(), TimeoutReason.KeepAlive), Times.Never);
        _mockTimeoutControl.Verify(c => c.CancelTimeout(), Times.Never);

        // Stream will stay open because it is waiting for request body to end
        await StartStreamAsync(1, _browserRequestHeaders, endStream: false);

        // Starting a stream cancels the keep alive timeout
        _mockTimeoutControl.Verify(c => c.CancelTimeout(), Times.Once);

        await SendPingAsync(Http2PingFrameFlags.NONE);
        await ExpectAsync(Http2FrameType.PING,
            withLength: 8,
            withFlags: (byte)Http2PingFrameFlags.ACK,
            withStreamId: 0);

        // Server doesn't reset keep alive timeout because it isn't running
        _mockTimeoutControl.Verify(c => c.ResetTimeout(It.IsAny<TimeSpan>(), TimeoutReason.KeepAlive), Times.Never);

        // End stream
        await SendDataAsync(1, _helloWorldBytes, endStream: true);
        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 32,
            withFlags: (byte)Http2HeadersFrameFlags.END_HEADERS,
            withStreamId: 1);
        await ExpectAsync(Http2FrameType.DATA,
            withLength: _helloWorldBytes.Length,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 1);
    }

    [Fact]
    public async Task HEADERS_ReceivedWithoutAllCONTINUATIONs_WithinRequestHeadersTimeout_AbortsConnection()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        await InitializeConnectionAsync(_noopApplication);

        await SendHeadersAsync(1, Http2HeadersFrameFlags.END_STREAM, _browserRequestHeaders);

        await SendEmptyContinuationFrameAsync(1, Http2ContinuationFrameFlags.NONE);

        AdvanceTime(limits.RequestHeadersTimeout + Heartbeat.Interval);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        await SendEmptyContinuationFrameAsync(1, Http2ContinuationFrameFlags.NONE);

        AdvanceTime(TimeSpan.FromTicks(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.RequestHeaders), Times.Once);

        await WaitForConnectionErrorAsync<Microsoft.AspNetCore.Http.BadHttpRequestException>(
            ignoreNonGoAwayFrames: false,
            expectedLastStreamId: int.MaxValue,
            Http2ErrorCode.INTERNAL_ERROR,
            CoreStrings.BadRequest_RequestHeadersTimeout);
        AssertConnectionEndReason(ConnectionEndReason.RequestHeadersTimeout);

        _mockConnectionContext.Verify(c => c.Abort(It.Is<ConnectionAbortedException>(e =>
             e.Message == CoreStrings.BadRequest_RequestHeadersTimeout)), Times.Once);

        _mockTimeoutHandler.VerifyNoOtherCalls();
        _mockConnectionContext.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ResponseDrain_SlowerThanMinimumDataRate_AbortsConnection()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        await InitializeConnectionAsync(_noopApplication);

        await SendGoAwayAsync();

        await WaitForConnectionStopAsync(expectedLastStreamId: 0, ignoreNonGoAwayFrames: false);
        AssertConnectionNoError();

        AdvanceTime(TimeSpan.FromSeconds(_bytesReceived / limits.MinResponseDataRate.BytesPerSecond) +
            limits.MinResponseDataRate.GracePeriod + Heartbeat.Interval - TimeSpan.FromSeconds(.5));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);
        _mockConnectionContext.Verify(c => c.Abort(It.IsAny<ConnectionAbortedException>()), Times.Never);

        AdvanceTime(TimeSpan.FromSeconds(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.WriteDataRate), Times.Once);

        _mockConnectionContext.Verify(c => c.Abort(It.Is<ConnectionAbortedException>(e =>
             e.Message == CoreStrings.ConnectionTimedBecauseResponseMininumDataRateNotSatisfied)), Times.Once);

        _mockTimeoutHandler.VerifyNoOtherCalls();
        _mockConnectionContext.VerifyNoOtherCalls();

        Assert.Contains(TestSink.Writes, w => w.EventId.Name == "ResponseMinimumDataRateNotSatisfied");
    }

    [Theory]
    [InlineData((int)Http2FrameType.DATA)]
    [InlineData((int)Http2FrameType.CONTINUATION)]
    public async Task AbortedStream_ResetsAndDrainsRequest_RefusesFramesAfterCooldownExpires(int intFinalFrameType)
    {
        var closeLock = new object();
        var closed = false;
        var finalFrameType = (Http2FrameType)intFinalFrameType;
        // Remove callback that completes _pair.Application.Output on abort.
        _mockConnectionContext.Reset();

        var timeProvider = _serviceContext.FakeTimeProvider;

        var headers = new[]
        {
                new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
                new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
                new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            };
        await InitializeConnectionAsync(_appAbort);

        await StartStreamAsync(1, headers, endStream: false);

        await WaitForStreamErrorAsync(1, Http2ErrorCode.INTERNAL_ERROR, "The connection was aborted by the application.");

        async Task AdvanceClockAndSendFrames()
        {
            if (finalFrameType == Http2FrameType.CONTINUATION)
            {
                await SendHeadersAsync(1, Http2HeadersFrameFlags.END_STREAM, new byte[0]);
                await SendContinuationAsync(1, Http2ContinuationFrameFlags.NONE, new byte[0]);
            }

            // There's a race when the appfunc is exiting about how soon it unregisters the stream, so retry until success.
            while (!closed)
            {
                // Just past the timeout
                timeProvider.Advance(Constants.RequestBodyDrainTimeout + TimeSpan.FromTicks(1));

                // Send an extra frame to make it fail
                switch (finalFrameType)
                {
                    case Http2FrameType.DATA:
                        await SendDataAsync(1, new byte[100], endStream: false);
                        break;

                    case Http2FrameType.CONTINUATION:
                        await SendContinuationAsync(1, Http2ContinuationFrameFlags.NONE, new byte[0]);
                        break;

                    default:
                        throw new NotImplementedException(finalFrameType.ToString());
                }

                // TODO how do I force a function to go async?
                await Task.Delay(1);
            }
        }

        var sendTask = AdvanceClockAndSendFrames();

        await WaitForConnectionErrorAsyncDoNotCloseTransport<Http2ConnectionErrorException>(
            ignoreNonGoAwayFrames: false,
            expectedLastStreamId: 1,
            Http2ErrorCode.STREAM_CLOSED,
            CoreStrings.FormatHttp2ErrorStreamClosed(finalFrameType, 1));

        switch (finalFrameType)
        {
            case Http2FrameType.DATA:
                AssertConnectionEndReason(ConnectionEndReason.FrameAfterStreamClose);
                break;

            case Http2FrameType.CONTINUATION:
                AssertConnectionEndReason(ConnectionEndReason.FrameAfterStreamClose);
                break;

            default:
                throw new NotImplementedException(finalFrameType.ToString());
        }

        closed = true;

        await sendTask.DefaultTimeout();

        _pair.Application.Output.Complete();
    }

    private class EchoAppWithNotification
    {
        private readonly TaskCompletionSource _writeStartedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task WriteStartedTask => _writeStartedTcs.Task;

        public async Task RunApp(HttpContext context)
        {

            var buffer = new byte[Http2PeerSettings.MinAllowedMaxFrameSize];
            int received;

            while ((received = await context.Request.Body.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                var writeTask = context.Response.Body.WriteAsync(buffer, 0, received);
                _writeStartedTcs.TrySetResult();

                await writeTask;
            }
        }
    }

    [Fact]
    public async Task DATA_Sent_TooSlowlyDueToSocketBackPressureOnSmallWrite_AbortsConnectionAfterGracePeriod()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinResponseDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        // Disable response buffering so "socket" backpressure is observed immediately.
        limits.MaxResponseBufferSize = 0;

        var app = new EchoAppWithNotification();
        await InitializeConnectionAsync(app.RunApp);

        await StartStreamAsync(1, _browserRequestHeaders, endStream: false);
        await SendDataAsync(1, _helloWorldBytes, endStream: true);

        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 32,
            withFlags: (byte)Http2HeadersFrameFlags.END_HEADERS,
            withStreamId: 1);

        await app.WriteStartedTask.DefaultTimeout();

        // Complete timing of the request body so we don't induce any unexpected request body rate timeouts.
        TriggerTick();

        // Don't read data frame to induce "socket" backpressure.
        AdvanceTime(TimeSpan.FromSeconds((_bytesReceived + _helloWorldBytes.Length) / limits.MinResponseDataRate.BytesPerSecond) +
            limits.MinResponseDataRate.GracePeriod + Heartbeat.Interval - TimeSpan.FromSeconds(.5));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        AdvanceTime(TimeSpan.FromSeconds(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.WriteDataRate), Times.Once);

        // The "hello, world" bytes are buffered from before the timeout, but not an END_STREAM data frame.
        await ExpectAsync(Http2FrameType.DATA,
            withLength: _helloWorldBytes.Length,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 1);

        Assert.True((await _pair.Application.Input.ReadAsync().AsTask().DefaultTimeout()).IsCompleted);
        AssertConnectionEndReason(ConnectionEndReason.MinResponseDataRate);

        _mockConnectionContext.Verify(c => c.Abort(It.Is<ConnectionAbortedException>(e =>
             e.Message == CoreStrings.ConnectionTimedBecauseResponseMininumDataRateNotSatisfied)), Times.Once);

        _mockTimeoutHandler.VerifyNoOtherCalls();
        _mockConnectionContext.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DATA_Sent_TooSlowlyDueToSocketBackPressureOnLargeWrite_AbortsConnectionAfterRateTimeout()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinResponseDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        // Disable response buffering so "socket" backpressure is observed immediately.
        limits.MaxResponseBufferSize = 0;

        var app = new EchoAppWithNotification();
        await InitializeConnectionAsync(app.RunApp);

        await StartStreamAsync(1, _browserRequestHeaders, endStream: false);
        await SendDataAsync(1, _maxData, endStream: true);

        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 32,
            withFlags: (byte)Http2HeadersFrameFlags.END_HEADERS,
            withStreamId: 1);

        await app.WriteStartedTask.DefaultTimeout();

        // Complete timing of the request body so we don't induce any unexpected request body rate timeouts.
        TriggerTick();

        var timeToWriteMaxData = TimeSpan.FromSeconds((_bytesReceived + _maxData.Length) / limits.MinResponseDataRate.BytesPerSecond) +
            limits.MinResponseDataRate.GracePeriod + Heartbeat.Interval - TimeSpan.FromSeconds(.5);

        // Don't read data frame to induce "socket" backpressure.
        AdvanceTime(timeToWriteMaxData);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        AdvanceTime(TimeSpan.FromSeconds(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.WriteDataRate), Times.Once);

        // The _maxData bytes are buffered from before the timeout, but not an END_STREAM data frame.
        await ExpectAsync(Http2FrameType.DATA,
            withLength: _maxData.Length,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 1);

        Assert.True((await _pair.Application.Input.ReadAsync().AsTask().DefaultTimeout()).IsCompleted);
        AssertConnectionEndReason(ConnectionEndReason.MinResponseDataRate);

        _mockConnectionContext.Verify(c => c.Abort(It.Is<ConnectionAbortedException>(e =>
             e.Message == CoreStrings.ConnectionTimedBecauseResponseMininumDataRateNotSatisfied)), Times.Once);

        _mockTimeoutHandler.VerifyNoOtherCalls();
        _mockConnectionContext.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DATA_Sent_TooSlowlyDueToFlowControlOnSmallWrite_AbortsConnectionAfterGracePeriod()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinResponseDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        // This only affects the stream windows. The connection-level window is always initialized at 64KiB.
        _clientSettings.InitialWindowSize = 6;

        await InitializeConnectionAsync(_echoApplication);

        await StartStreamAsync(1, _browserRequestHeaders, endStream: false);
        await SendDataAsync(1, _helloWorldBytes, endStream: true);

        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 32,
            withFlags: (byte)Http2HeadersFrameFlags.END_HEADERS,
            withStreamId: 1);
        await ExpectAsync(Http2FrameType.DATA,
            withLength: (int)_clientSettings.InitialWindowSize,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 1);

        // Complete timing of the request body so we don't induce any unexpected request body rate timeouts.
        TriggerTick();

        // Don't send WINDOW_UPDATE to induce flow-control backpressure
        AdvanceTime(TimeSpan.FromSeconds(_bytesReceived / limits.MinResponseDataRate.BytesPerSecond) +
            limits.MinResponseDataRate.GracePeriod + Heartbeat.Interval - TimeSpan.FromSeconds(.5));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        AdvanceTime(TimeSpan.FromSeconds(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.WriteDataRate), Times.Once);

        await WaitForConnectionErrorAsync<ConnectionAbortedException>(
            ignoreNonGoAwayFrames: false,
            expectedLastStreamId: int.MaxValue,
            Http2ErrorCode.INTERNAL_ERROR,
            null);
        AssertConnectionEndReason(ConnectionEndReason.MinResponseDataRate);

        _mockConnectionContext.Verify(c => c.Abort(It.Is<ConnectionAbortedException>(e =>
             e.Message == CoreStrings.ConnectionTimedBecauseResponseMininumDataRateNotSatisfied)), Times.Once);

        _mockTimeoutHandler.VerifyNoOtherCalls();
        _mockConnectionContext.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DATA_Sent_AfterFlowControlResumes_AbortsConnectionWhenSubsequentWriteTimesOut()
    {
        var limits = _serviceContext.ServerOptions.Limits;
        limits.MinResponseDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));
        _clientSettings.InitialWindowSize = 6;

        var timingWrites = 0;
        var firstWriteBlocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondWriteBlocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _mockTimeoutControl.Setup(c => c.StartTimingWrite()).Callback(() =>
        {
            _timeoutControl.StartTimingWrite();
            switch (Interlocked.Increment(ref timingWrites))
            {
                case 1:
                    firstWriteBlocked.SetResult();
                    break;
                case 2:
                    secondWriteBlocked.SetResult();
                    break;
            }
        });

        await InitializeConnectionAsync(_echoApplication);
        await StartStreamAsync(1, _browserRequestHeaders, endStream: false);
        await SendDataAsync(1, _helloWorldBytes, endStream: false);

        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 32,
            withFlags: (byte)Http2HeadersFrameFlags.END_HEADERS,
            withStreamId: 1);
        await ExpectAsync(Http2FrameType.DATA,
            withLength: 6,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 1);
        await firstWriteBlocked.Task.DefaultTimeout();

        await SendWindowUpdateAsync(1, 100);
        await ExpectAsync(Http2FrameType.DATA,
            withLength: 6,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 1);

        // Process a write without flow-control backpressure before blocking again.
        await SendDataAsync(1, new byte[1], endStream: false);
        await ExpectAsync(Http2FrameType.DATA,
            withLength: 1,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 1);

        await SendDataAsync(1, new byte[100], endStream: true);
        await ExpectAsync(Http2FrameType.DATA,
            withLength: 93,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 1);
        await secondWriteBlocked.Task.DefaultTimeout();

        TriggerTick();
        AdvanceTime(TimeSpan.FromSeconds(_bytesReceived / limits.MinResponseDataRate.BytesPerSecond) +
            limits.MinResponseDataRate.GracePeriod + Heartbeat.Interval - TimeSpan.FromSeconds(.5));
        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        AdvanceTime(TimeSpan.FromSeconds(1));
        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.WriteDataRate), Times.Once);

        await WaitForConnectionErrorAsync<ConnectionAbortedException>(
            ignoreNonGoAwayFrames: false,
            expectedLastStreamId: int.MaxValue,
            Http2ErrorCode.INTERNAL_ERROR,
            null);
        AssertConnectionEndReason(ConnectionEndReason.MinResponseDataRate);
    }

    [Fact]
    public async Task DATA_Sent_TooSlowlyDueToOutputFlowControlOnLargeWrite_AbortsConnectionAfterRateTimeout()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinResponseDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        // This only affects the stream windows. The connection-level window is always initialized at 64KiB.
        _clientSettings.InitialWindowSize = (uint)_maxData.Length - 1;

        await InitializeConnectionAsync(_echoApplication);

        await StartStreamAsync(1, _browserRequestHeaders, endStream: false);
        await SendDataAsync(1, _maxData, endStream: true);

        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 32,
            withFlags: (byte)Http2HeadersFrameFlags.END_HEADERS,
            withStreamId: 1);
        await ExpectAsync(Http2FrameType.DATA,
            withLength: (int)_clientSettings.InitialWindowSize,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 1);

        // Complete timing of the request body so we don't induce any unexpected request body rate timeouts.
        TriggerTick();

        var timeToWriteMaxData = TimeSpan.FromSeconds(_bytesReceived / limits.MinResponseDataRate.BytesPerSecond) +
            limits.MinResponseDataRate.GracePeriod + Heartbeat.Interval - TimeSpan.FromSeconds(.5);

        // Don't send WINDOW_UPDATE to induce flow-control backpressure
        AdvanceTime(timeToWriteMaxData);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        AdvanceTime(TimeSpan.FromSeconds(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.WriteDataRate), Times.Once);

        await WaitForConnectionErrorAsync<ConnectionAbortedException>(
            ignoreNonGoAwayFrames: false,
            expectedLastStreamId: int.MaxValue,
            Http2ErrorCode.INTERNAL_ERROR,
            null);
        AssertConnectionEndReason(ConnectionEndReason.MinResponseDataRate);

        _mockConnectionContext.Verify(c => c.Abort(It.Is<ConnectionAbortedException>(e =>
             e.Message == CoreStrings.ConnectionTimedBecauseResponseMininumDataRateNotSatisfied)), Times.Once);

        _mockTimeoutHandler.VerifyNoOtherCalls();
        _mockConnectionContext.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DATA_Sent_TooSlowlyDueToOutputFlowControlOnMultipleStreams_AbortsConnectionAfterAdditiveRateTimeout()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinResponseDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        // This only affects the stream windows. The connection-level window is always initialized at 64KiB.
        _clientSettings.InitialWindowSize = (uint)_maxData.Length - 1;

        await InitializeConnectionAsync(_echoApplication);

        await StartStreamAsync(1, _browserRequestHeaders, endStream: false);
        await SendDataAsync(1, _maxData, endStream: true);

        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 32,
            withFlags: (byte)Http2HeadersFrameFlags.END_HEADERS,
            withStreamId: 1);
        await ExpectAsync(Http2FrameType.DATA,
            withLength: (int)_clientSettings.InitialWindowSize,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 1);

        await StartStreamAsync(3, _browserRequestHeaders, endStream: false);
        await SendDataAsync(3, _maxData, endStream: true);

        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 2,
            withFlags: (byte)Http2HeadersFrameFlags.END_HEADERS,
            withStreamId: 3);
        await ExpectAsync(Http2FrameType.DATA,
            withLength: (int)_clientSettings.InitialWindowSize,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 3);

        // Complete timing of the request bodies so we don't induce any unexpected request body rate timeouts.
        TriggerTick();

        var timeToWriteMaxData = TimeSpan.FromSeconds(_bytesReceived / limits.MinResponseDataRate.BytesPerSecond) +
            limits.MinResponseDataRate.GracePeriod + Heartbeat.Interval - TimeSpan.FromSeconds(.5);

        // Don't send WINDOW_UPDATE to induce flow-control backpressure
        AdvanceTime(timeToWriteMaxData);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        AdvanceTime(TimeSpan.FromSeconds(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.WriteDataRate), Times.Once);

        await WaitForConnectionErrorAsync<ConnectionAbortedException>(
            ignoreNonGoAwayFrames: false,
            expectedLastStreamId: int.MaxValue,
            Http2ErrorCode.INTERNAL_ERROR,
            null);
        AssertConnectionEndReason(ConnectionEndReason.MinResponseDataRate);

        _mockConnectionContext.Verify(c => c.Abort(It.Is<ConnectionAbortedException>(e =>
             e.Message == CoreStrings.ConnectionTimedBecauseResponseMininumDataRateNotSatisfied)), Times.Once);

        _mockTimeoutHandler.VerifyNoOtherCalls();
        _mockConnectionContext.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DATA_Received_TooSlowlyOnSmallRead_AbortsStreamAfterGracePeriod()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinRequestBodyDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        await InitializeConnectionAsync(_readRateApplication);

        // _helloWorldBytes is 12 bytes, and 12 bytes / 240 bytes/sec = .05 secs which is far below the grace period.
        await StartStreamAsync(1, ReadRateRequestHeaders(_helloWorldBytes.Length), endStream: false);
        await SendDataAsync(1, _helloWorldBytes, endStream: false);

        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 32,
            withFlags: (byte)Http2HeadersFrameFlags.END_HEADERS,
            withStreamId: 1);

        await ExpectAsync(Http2FrameType.DATA,
            withLength: 1,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 1);

        // Don't send any more data and advance just to and then past the grace period.
        AdvanceTime(limits.MinRequestBodyDataRate.GracePeriod);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        AdvanceTime(TimeSpan.FromTicks(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);

        await WaitForStreamErrorAsync(1, Http2ErrorCode.INTERNAL_ERROR, CoreStrings.BadRequest_RequestBodyTimeout);
        await StopConnectionAsync(expectedLastStreamId: 1, ignoreNonGoAwayFrames: false);
        AssertConnectionNoError();

        _mockConnectionContext.Verify(c => c.Abort(It.IsAny<ConnectionAbortedException>()), Times.Never);

        _mockTimeoutHandler.VerifyNoOtherCalls();
        _mockConnectionContext.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DATA_Received_TooSlowlyOnLargeRead_AbortsStreamAfterRateTimeout()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinRequestBodyDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        await InitializeConnectionAsync(_readRateApplication);

        // _maxData is 16 KiB, and 16 KiB / 240 bytes/sec ~= 68 secs which is far above the grace period.
        await StartStreamAsync(1, ReadRateRequestHeaders(_maxData.Length), endStream: false);
        await SendDataAsync(1, _maxData, endStream: false);

        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 32,
            withFlags: (byte)Http2HeadersFrameFlags.END_HEADERS,
            withStreamId: 1);

        await ExpectAsync(Http2FrameType.DATA,
            withLength: 1,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 1);

        // Due to the imprecision of floating point math and the fact that TimeoutControl derives rate from elapsed
        // time for reads instead of vice versa like for writes, use a half-second instead of single-tick cushion.
        var timeToReadMaxData = TimeSpan.FromSeconds(_maxData.Length / limits.MinRequestBodyDataRate.BytesPerSecond) - TimeSpan.FromSeconds(.5);

        // Don't send any more data and advance just to and then past the rate timeout.
        AdvanceTime(timeToReadMaxData);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        AdvanceTime(TimeSpan.FromSeconds(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);

        await WaitForStreamErrorAsync(1, Http2ErrorCode.INTERNAL_ERROR, CoreStrings.BadRequest_RequestBodyTimeout);
        await StopConnectionAsync(expectedLastStreamId: 1, ignoreNonGoAwayFrames: false);
        AssertConnectionNoError();

        _mockConnectionContext.Verify(c => c.Abort(It.IsAny<ConnectionAbortedException>()), Times.Never);

        _mockTimeoutHandler.VerifyNoOtherCalls();
        _mockConnectionContext.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DATA_Received_TooSlowlyOnMultipleStreams_AbortsStreamsAfterAdditiveRateTimeout()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinRequestBodyDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        await InitializeConnectionAsync(_readRateApplication);

        // _maxData is 16 KiB, and 16 KiB / 240 bytes/sec ~= 68 secs which is far above the grace period.
        await StartStreamAsync(1, ReadRateRequestHeaders(_maxData.Length), endStream: false);
        await SendDataAsync(1, _maxData, endStream: false);

        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 32,
            withFlags: (byte)Http2HeadersFrameFlags.END_HEADERS,
            withStreamId: 1);

        await ExpectAsync(Http2FrameType.DATA,
            withLength: 1,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 1);

        await StartStreamAsync(3, ReadRateRequestHeaders(_maxData.Length), endStream: false);
        await SendDataAsync(3, _maxData, endStream: false);

        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 2,
            withFlags: (byte)Http2HeadersFrameFlags.END_HEADERS,
            withStreamId: 3);
        await ExpectAsync(Http2FrameType.DATA,
            withLength: 1,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 3);

        var timeToReadMaxData = TimeSpan.FromSeconds(_maxData.Length / limits.MinRequestBodyDataRate.BytesPerSecond);
        // Double the timeout for the second stream.
        timeToReadMaxData += timeToReadMaxData;

        // Due to the imprecision of floating point math and the fact that TimeoutControl derives rate from elapsed
        // time for reads instead of vice versa like for writes, use a half-second instead of single-tick cushion.
        timeToReadMaxData -= TimeSpan.FromSeconds(.5);

        // Don't send any more data and advance just to and then past the rate timeout.
        AdvanceTime(timeToReadMaxData);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        AdvanceTime(TimeSpan.FromSeconds(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);

        await WaitForStreamErrorAsync(1, Http2ErrorCode.INTERNAL_ERROR, CoreStrings.BadRequest_RequestBodyTimeout);
        await WaitForStreamErrorAsync(3, Http2ErrorCode.INTERNAL_ERROR, CoreStrings.BadRequest_RequestBodyTimeout);
        await StopConnectionAsync(expectedLastStreamId: 3, ignoreNonGoAwayFrames: false);
        AssertConnectionNoError();

        _mockConnectionContext.Verify(c => c.Abort(It.IsAny<ConnectionAbortedException>()), Times.Never);

        _mockTimeoutHandler.VerifyNoOtherCalls();
        _mockConnectionContext.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DATA_Received_TooSlowlyOnSecondStream_AbortsStreamAfterNonAdditiveRateTimeout()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinRequestBodyDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        await InitializeConnectionAsync(_readRateApplication);

        // _maxData is 16 KiB, and 16 KiB / 240 bytes/sec ~= 68 secs which is far above the grace period.
        await StartStreamAsync(1, ReadRateRequestHeaders(_maxData.Length), endStream: false);
        await SendDataAsync(1, _maxData, endStream: true);

        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 32,
            withFlags: (byte)Http2HeadersFrameFlags.END_HEADERS,
            withStreamId: 1);

        await ExpectAsync(Http2FrameType.DATA,
            withLength: 1,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 1);

        await ExpectAsync(Http2FrameType.DATA,
            withLength: 0,
            withFlags: (byte)Http2DataFrameFlags.END_STREAM,
            withStreamId: 1);

        await StartStreamAsync(3, ReadRateRequestHeaders(_maxData.Length), endStream: false);
        await SendDataAsync(3, _maxData, endStream: false);

        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 2,
            withFlags: (byte)Http2HeadersFrameFlags.END_HEADERS,
            withStreamId: 3);
        await ExpectAsync(Http2FrameType.DATA,
            withLength: 1,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 3);

        // Due to the imprecision of floating point math and the fact that TimeoutControl derives rate from elapsed
        // time for reads instead of vice versa like for writes, use a half-second instead of single-tick cushion.
        var timeToReadMaxData = TimeSpan.FromSeconds(_maxData.Length / limits.MinRequestBodyDataRate.BytesPerSecond) - TimeSpan.FromSeconds(.5);

        // Don't send any more data and advance just to and then past the rate timeout.
        AdvanceTime(timeToReadMaxData);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        AdvanceTime(TimeSpan.FromSeconds(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);

        await WaitForStreamErrorAsync(3, Http2ErrorCode.INTERNAL_ERROR, CoreStrings.BadRequest_RequestBodyTimeout);
        await StopConnectionAsync(expectedLastStreamId: 3, ignoreNonGoAwayFrames: false);
        AssertConnectionNoError();

        _mockConnectionContext.Verify(c => c.Abort(It.IsAny<ConnectionAbortedException>()), Times.Never);

        _mockTimeoutHandler.VerifyNoOtherCalls();
        _mockConnectionContext.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DATA_Received_SlowlyWhenRateLimitDisabledPerRequest_DoesNotAbortConnection()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinRequestBodyDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        await InitializeConnectionAsync(context =>
        {
            // Completely disable rate limiting for this stream.
            context.Features.Get<IHttpMinRequestBodyDataRateFeature>().MinDataRate = null;
            return _readRateApplication(context);
        });

        // _helloWorldBytes is 12 bytes, and 12 bytes / 240 bytes/sec = .05 secs which is far below the grace period.
        await StartStreamAsync(1, ReadRateRequestHeaders(_helloWorldBytes.Length), endStream: false);
        await SendDataAsync(1, _helloWorldBytes, endStream: false);

        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 32,
            withFlags: (byte)Http2HeadersFrameFlags.END_HEADERS,
            withStreamId: 1);

        await ExpectAsync(Http2FrameType.DATA,
            withLength: 1,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 1);

        // Don't send any more data and advance just to and then past the grace period.
        AdvanceTime(limits.MinRequestBodyDataRate.GracePeriod);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        AdvanceTime(TimeSpan.FromTicks(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        await SendDataAsync(1, _helloWorldBytes, endStream: true);

        await ExpectAsync(Http2FrameType.DATA,
            withLength: 0,
            withFlags: (byte)Http2DataFrameFlags.END_STREAM,
            withStreamId: 1);

        await StopConnectionAsync(expectedLastStreamId: 1, ignoreNonGoAwayFrames: false);
        AssertConnectionNoError();

        _mockTimeoutHandler.VerifyNoOtherCalls();
        _mockConnectionContext.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DATA_Received_SlowlyDueToConnectionFlowControl_DoesNotAbortConnection()
    {
        var initialConnectionWindowSize = _serviceContext.ServerOptions.Limits.Http2.InitialConnectionWindowSize;
        var framesConnectionInWindow = initialConnectionWindowSize / Http2PeerSettings.DefaultMaxFrameSize;

        var backpressureTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinRequestBodyDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        await InitializeConnectionAsync(async context =>
        {
            var streamId = context.Features.Get<IHttp2StreamIdFeature>().StreamId;

            if (streamId == 1)
            {
                await backpressureTcs.Task;
            }
            else
            {
                await _readRateApplication(context);
            }
        });

        await StartStreamAsync(1, _browserRequestHeaders, endStream: false);
        for (var i = 0; i < framesConnectionInWindow / 2; i++)
        {
            await SendDataAsync(1, _maxData, endStream: false);
        }
        await SendDataAsync(1, _maxData, endStream: true);

        await StartStreamAsync(3, ReadRateRequestHeaders(_helloWorldBytes.Length), endStream: false);
        await SendDataAsync(3, _helloWorldBytes, endStream: false);

        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 32,
            withFlags: (byte)Http2HeadersFrameFlags.END_HEADERS,
            withStreamId: 3);
        await ExpectAsync(Http2FrameType.DATA,
            withLength: 1,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 3);

        // No matter how much time elapses there is no read timeout because the connection window is too small.
        AdvanceTime(TimeSpan.FromDays(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        // Opening the connection window starts the read rate timeout enforcement after that point.
        backpressureTcs.SetResult();

        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 6,
            withFlags: (byte)(Http2HeadersFrameFlags.END_HEADERS | Http2HeadersFrameFlags.END_STREAM),
            withStreamId: 1);

        var updateFrame = await ExpectAsync(Http2FrameType.WINDOW_UPDATE,
            withLength: 4,
            withFlags: (byte)Http2DataFrameFlags.NONE,
            withStreamId: 0);

        var expectedUpdateSize = ((framesConnectionInWindow / 2) + 1) * _maxData.Length + _helloWorldBytes.Length;
        Assert.Equal(expectedUpdateSize, updateFrame.WindowUpdateSizeIncrement);

        AdvanceTime(limits.MinRequestBodyDataRate.GracePeriod);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        AdvanceTime(TimeSpan.FromTicks(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);

        await WaitForStreamErrorAsync(3, Http2ErrorCode.INTERNAL_ERROR, CoreStrings.BadRequest_RequestBodyTimeout);
        await StopConnectionAsync(expectedLastStreamId: 3, ignoreNonGoAwayFrames: false);
        AssertConnectionNoError();

        _mockConnectionContext.Verify(c => c.Abort(It.IsAny<ConnectionAbortedException>()), Times.Never);

        _mockTimeoutHandler.VerifyNoOtherCalls();
        _mockConnectionContext.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task HEADERS_TrailerWithoutEndHeaders_WithinRequestHeadersTimeout_AbortsConnection()
    {
        // Verifies that fragmented trailer HEADERS (without END_HEADERS) arm RequestHeadersTimeout,
        // preventing connection indefinitely waiting for the final CONTINUATION.
        var limits = _serviceContext.ServerOptions.Limits;

        await InitializeConnectionAsync(async context =>
        {
            var buffer = new byte[1024];
            // Read all request body data to keep the stream alive
            while (await context.Request.Body.ReadAsync(buffer) > 0) { }
        });

        // Start a POST stream with headers complete
        await StartStreamAsync(1, _postRequestHeaders, endStream: false);

        // Send body data
        await SendDataAsync(1, _helloBytes, endStream: false);

        // Send trailer HEADERS with END_STREAM but NOT END_HEADERS (fragmented trailers)
        await SendHeadersAsync(1, Http2HeadersFrameFlags.END_STREAM, new byte[0]);

        // Advance time past RequestHeadersTimeout
        AdvanceTime(limits.RequestHeadersTimeout + Heartbeat.Interval);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        // Send an empty CONTINUATION without END_HEADERS to trigger the tick
        await SendEmptyContinuationFrameAsync(1, Http2ContinuationFrameFlags.NONE);

        AdvanceTime(TimeSpan.FromTicks(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.RequestHeaders), Times.Once);

        await WaitForConnectionErrorAsync<Microsoft.AspNetCore.Http.BadHttpRequestException>(
            ignoreNonGoAwayFrames: false,
            expectedLastStreamId: int.MaxValue,
            Http2ErrorCode.INTERNAL_ERROR,
            CoreStrings.BadRequest_RequestHeadersTimeout);
        AssertConnectionEndReason(ConnectionEndReason.RequestHeadersTimeout);

        _mockConnectionContext.Verify(c => c.Abort(It.Is<ConnectionAbortedException>(e =>
             e.Message == CoreStrings.BadRequest_RequestHeadersTimeout)), Times.Once);

        _mockTimeoutHandler.VerifyNoOtherCalls();
        _mockConnectionContext.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task HEADERS_TrailerWithContinuationEndHeaders_CancelsRequestHeadersTimeout()
    {
        // Verifies that when fragmented trailers complete normally (CONTINUATION with END_HEADERS),
        // the RequestHeadersTimeout is cancelled and the stream completes successfully.
        await InitializeConnectionAsync(_readTrailersApplication);

        // Start a request stream
        await SendHeadersAsync(1, Http2HeadersFrameFlags.END_HEADERS, _browserRequestHeaders);

        // Send body data
        await SendDataAsync(1, _helloBytes, endStream: false);

        // Send trailer HEADERS with END_STREAM but NOT END_HEADERS (fragmented)
        await SendHeadersAsync(1, Http2HeadersFrameFlags.END_STREAM, new byte[0]);

        // Verify timeout was armed for the trailer header block
        _mockTimeoutControl.Verify(c => c.SetTimeout(It.IsAny<TimeSpan>(), TimeoutReason.RequestHeaders), Times.Once);

        // Complete the trailer block with CONTINUATION + END_HEADERS
        await SendContinuationAsync(1, Http2ContinuationFrameFlags.END_HEADERS, _requestTrailers);

        // Verify timeout was cancelled
        _mockTimeoutControl.Verify(c => c.CancelTimeout(), Times.AtLeastOnce);

        // The stream should complete normally
        await ExpectAsync(Http2FrameType.HEADERS,
            withLength: 36,
            withFlags: (byte)(Http2HeadersFrameFlags.END_HEADERS | Http2HeadersFrameFlags.END_STREAM),
            withStreamId: 1);

        await StopConnectionAsync(expectedLastStreamId: 1, ignoreNonGoAwayFrames: false);
    }

    [Fact]
    public async Task HEADERS_TrailerWithEmptyCONTINUATIONs_WithinRequestHeadersTimeout_AbortsConnection()
    {
        // Verifies that sending trailer HEADERS without END_HEADERS followed by
        // empty CONTINUATION frames (also without END_HEADERS) still triggers the timeout.
        var limits = _serviceContext.ServerOptions.Limits;

        await InitializeConnectionAsync(async context =>
        {
            var buffer = new byte[1024];
            while (await context.Request.Body.ReadAsync(buffer) > 0) { }
        });

        // Start a POST stream
        await StartStreamAsync(1, _postRequestHeaders, endStream: false);

        // Send body data
        await SendDataAsync(1, _helloBytes, endStream: false);

        // Send trailer HEADERS with END_STREAM but NOT END_HEADERS
        await SendHeadersAsync(1, Http2HeadersFrameFlags.END_STREAM, new byte[0]);

        // Send empty continuation without END_HEADERS
        await SendEmptyContinuationFrameAsync(1, Http2ContinuationFrameFlags.NONE);

        // Not yet timed out
        AdvanceTime(limits.RequestHeadersTimeout + Heartbeat.Interval);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        // Send another empty continuation to trigger the next tick
        await SendEmptyContinuationFrameAsync(1, Http2ContinuationFrameFlags.NONE);

        AdvanceTime(TimeSpan.FromTicks(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.RequestHeaders), Times.Once);

        await WaitForConnectionErrorAsync<Microsoft.AspNetCore.Http.BadHttpRequestException>(
            ignoreNonGoAwayFrames: false,
            expectedLastStreamId: int.MaxValue,
            Http2ErrorCode.INTERNAL_ERROR,
            CoreStrings.BadRequest_RequestHeadersTimeout);
        AssertConnectionEndReason(ConnectionEndReason.RequestHeadersTimeout);

        _mockConnectionContext.Verify(c => c.Abort(It.Is<ConnectionAbortedException>(e =>
             e.Message == CoreStrings.BadRequest_RequestHeadersTimeout)), Times.Once);

        _mockTimeoutHandler.VerifyNoOtherCalls();
        _mockConnectionContext.VerifyNoOtherCalls();
    }
}
