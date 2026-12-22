// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net.Http;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http3;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Infrastructure;
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Microsoft.AspNetCore.Server.Kestrel.Core.Tests;

public class Http3TimeoutTests : Http3TestBase
{
    [Fact]
    public async Task ReadRate_TimeoutAbortsStreamOffHeartbeatThread()
    {
        _serviceContext.ServerOptions.Limits.MinRequestBodyDataRate = new MinDataRate(100, TimeSpan.FromSeconds(2.5));
        using var heartbeatActive = new ThreadLocal<bool>();
        var abortedFromHeartbeat = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnMessageLogged(WriteContext context)
        {
            if (context.EventId.Name == "Http3StreamAbort")
            {
                abortedFromHeartbeat.TrySetResult(heartbeatActive.Value);
            }
        }

        await Http3Api.InitializeConnectionAsync(_readRateApplication);
        await (await Http3Api.GetInboundControlStream()).ExpectSettingsAsync();
        Http3Api.OutboundControlStream = await Http3Api.CreateControlStream();
        var stream = await StartReadRateStreamAsync(0);

        TestSink.MessageLogged += OnMessageLogged;
        try
        {
            heartbeatActive.Value = true;
            try
            {
                Http3Api.AdvanceTime(TimeSpan.FromSeconds(3));
            }
            finally
            {
                heartbeatActive.Value = false;
            }

            Assert.False(await abortedFromHeartbeat.Task.DefaultTimeout());
            await stream.WaitForStreamErrorAsync(Http3ErrorCode.RequestCancelled);
            await VerifyReadRateConnectionRemainsUsableAsync();
            _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);
            _mockTimeoutHandler.VerifyNoOtherCalls();
        }
        finally
        {
            TestSink.MessageLogged -= OnMessageLogged;
        }
    }

    [Fact]
    public async Task ReadRate_StreamRecycledAfterCollection_TimeoutDoesNotAbortNewRequest()
    {
        _serviceContext.ServerOptions.Limits.MinRequestBodyDataRate = new MinDataRate(100, TimeSpan.FromSeconds(2.5));
        var collected = new TaskCompletionSource<IReadOnlyList<long>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCollection = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var realLimiter = Http3Api._timeoutControl.RequestBodyDataRateLimiter;
        var interceptedLimiter = new Mock<IRequestBodyDataRateLimiter>();
        interceptedLimiter.Setup(l => l.CollectTimedOutStreamIds()).Returns(() =>
        {
            var streamIds = realLimiter.CollectTimedOutStreamIds();
            collected.SetResult(streamIds);
            releaseCollection.Task.DefaultTimeout().GetAwaiter().GetResult();
            return streamIds;
        });
        var timeoutControl = new Mock<Http2TestBase.MockTimeoutControlBase>(Http3Api._timeoutControl) { CallBase = true };
        timeoutControl.SetupGet(c => c.RequestBodyDataRateLimiter).Returns(interceptedLimiter.Object);

        await Http3Api.InitializeConnectionAsync(async context =>
        {
            await _readRateApplication(context);
            Assert.False(context.RequestAborted.IsCancellationRequested);
        }, timeoutControl: timeoutControl.Object);
        await (await Http3Api.GetInboundControlStream()).ExpectSettingsAsync();
        Http3Api.OutboundControlStream = await Http3Api.CreateControlStream();

        var first = await StartReadRateStreamAsync(0);
        var original = Http3Api.Connection._streams[first.StreamId];
        var sentinel = await StartReadRateStreamAsync(0);
        Http3Api.AdvanceTime(TimeSpan.FromSeconds(2));

        // Hold the real collector's result while the selected stream completes and is reused.
        var heartbeat = Task.Run(() => Http3Api.AdvanceTime(Heartbeat.Interval));
        try
        {
            Assert.Equal(new long[] { first.StreamId, sentinel.StreamId }, await collected.Task.DefaultTimeout());
            await first.SendDataAsync(Array.Empty<byte>(), endStream: true);
            await first.ExpectReceiveEndOfStream();
            await first.OnDisposedTask.DefaultTimeout();

            var next = await StartReadRateStreamAsync(0);
            Assert.NotEqual(first.StreamId, next.StreamId);
            Assert.Same(first.StreamContext, next.StreamContext);
            Assert.Same(original, Http3Api.Connection._streams[next.StreamId]);
            Assert.Equal(next.StreamId, original.StreamId);

            releaseCollection.SetResult();
            await heartbeat.DefaultTimeout();

            // The sentinel reset proves the worker processed the stale ID while the new request is still active.
            await sentinel.WaitForStreamErrorAsync(Http3ErrorCode.RequestCancelled);
            await next.SendDataAsync(Array.Empty<byte>(), endStream: true);
            await next.ExpectReceiveEndOfStream();
            await next.OnDisposedTask.DefaultTimeout();
            Assert.Equal(-1, next.Error);
            Assert.Null(next.AbortReadException);
            Assert.Null(next.AbortWriteException);
            Assert.Null(Http3Api.Connection.MetricsContext.ConnectionEndReason);
            _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);
            _mockTimeoutHandler.VerifyNoOtherCalls();
        }
        finally
        {
            releaseCollection.TrySetResult();
            await heartbeat.DefaultTimeout();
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
        await Http3Api.InitializeConnectionAsync(async context =>
        {
            var buffer = new byte[batch.Length];
            var read = context.Request.Body.ReadExactlyAsync(buffer);
            await context.Response.Body.WriteAsync(new byte[1]);
            await read;

            var end = context.Request.Body.ReadAsync(buffer);
            await context.Response.Body.WriteAsync(new byte[1]);
            Assert.Equal(0, await end);
        });
        await (await Http3Api.GetInboundControlStream()).ExpectSettingsAsync();
        Http3Api.OutboundControlStream = await Http3Api.CreateControlStream();

        var streams = new List<Http3RequestStream>();
        for (var i = 0; i < streamCount; i++)
        {
            var stream = await Http3Api.CreateRequestStream(ReadRateRequestHeaders(batch.Length), endStream: false);
            await stream.ExpectHeadersAsync();
            await stream.ExpectDataAsync();
            streams.Add(stream);
        }

        foreach (var stream in streams)
        {
            await stream.SendDataAsync(batch, endStream: false);
            await stream.ExpectDataAsync();
            Http3Api.AdvanceTime(TimeSpan.FromSeconds(3));
        }

        foreach (var stream in streams)
        {
            await stream.SendDataAsync(Array.Empty<byte>(), endStream: true);
            await stream.ExpectReceiveEndOfStream();
        }

        _mockTimeoutHandler.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task ReadRate_AggregateTimeout_ResetsSlowStreamsButPreservesRunningRequest(int slowStreamCount)
    {
        _serviceContext.ServerOptions.Limits.MinRequestBodyDataRate = new MinDataRate(100, TimeSpan.FromSeconds(2.5));
        var completeUnrelatedRequest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Http3Api.InitializeConnectionAsync(async context =>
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
        await (await Http3Api.GetInboundControlStream()).ExpectSettingsAsync();
        Http3Api.OutboundControlStream = await Http3Api.CreateControlStream();

        try
        {
            var streams = new List<Http3RequestStream>();
            for (var i = 0; i < slowStreamCount; i++)
            {
                var stream = await StartReadRateStreamAsync(600);
                streams.Add(stream);
            }

            var unrelatedHeaders = ReadRateRequestHeaders(0)
                .Select(header => header.Key == ":path" ? new KeyValuePair<string, string>(header.Key, "/unrelated") : header);
            var unrelated = await Http3Api.CreateRequestStream(unrelatedHeaders, endStream: true);
            await unrelated.ExpectHeadersAsync();
            await unrelated.ExpectDataAsync();

            Http3Api.AdvanceTime(TimeSpan.FromSeconds((slowStreamCount * 6) - 0.5));
            _mockTimeoutHandler.VerifyNoOtherCalls();
            Http3Api.AdvanceTime(TimeSpan.FromSeconds(1));

            foreach (var stream in streams)
            {
                await stream.WaitForStreamErrorAsync(Http3ErrorCode.RequestCancelled);
            }

            completeUnrelatedRequest.SetResult();
            await unrelated.ExpectDataAsync();
            await unrelated.ExpectReceiveEndOfStream();
            await VerifyReadRateConnectionRemainsUsableAsync();
            _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);
            _mockTimeoutHandler.VerifyNoOtherCalls();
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
        await Http3Api.InitializeConnectionAsync(_readRateApplication);
        await (await Http3Api.GetInboundControlStream()).ExpectSettingsAsync();
        Http3Api.OutboundControlStream = await Http3Api.CreateControlStream();

        var first = await StartReadRateStreamAsync(0);
        var completed = await StartReadRateStreamAsync(600);
        await completed.SendDataAsync(Array.Empty<byte>(), endStream: true);
        await completed.ExpectReceiveEndOfStream();
        await completed.OnDisposedTask.DefaultTimeout();

        Http3Api.AdvanceTime(TimeSpan.FromSeconds(5.5));
        _mockTimeoutHandler.VerifyNoOtherCalls();
        var recent = await StartReadRateStreamAsync(0);
        Http3Api.AdvanceTime(TimeSpan.FromSeconds(1));

        await first.WaitForStreamErrorAsync(Http3ErrorCode.RequestCancelled);
        await recent.SendDataAsync(Array.Empty<byte>(), endStream: true);
        await recent.ExpectReceiveEndOfStream();
        await VerifyReadRateConnectionRemainsUsableAsync();
    }

    [Fact]
    public async Task ReadRate_AggregateTimeoutWithOnlyNewStreamWithinGracePeriod_DoesNotResetStream()
    {
        _serviceContext.ServerOptions.Limits.MinRequestBodyDataRate = new MinDataRate(100, TimeSpan.FromSeconds(2.5));
        await Http3Api.InitializeConnectionAsync(_readRateApplication);
        await (await Http3Api.GetInboundControlStream()).ExpectSettingsAsync();
        Http3Api.OutboundControlStream = await Http3Api.CreateControlStream();

        var first = await StartReadRateStreamAsync(600);
        Http3Api.AdvanceTime(TimeSpan.FromSeconds(5.5));
        _mockTimeoutHandler.VerifyNoOtherCalls();
        var recent = await StartReadRateStreamAsync(0);
        await first.SendDataAsync(Array.Empty<byte>(), endStream: true);
        await first.ExpectReceiveEndOfStream();
        await first.OnDisposedTask.DefaultTimeout();

        Http3Api.AdvanceTime(TimeSpan.FromSeconds(1));
        Assert.Null(Http3Api.Connection.MetricsContext.ConnectionEndReason);
        Assert.Equal(-1, recent.Error);
        await recent.SendDataAsync(Array.Empty<byte>(), endStream: true);
        await recent.ExpectReceiveEndOfStream();
        await VerifyReadRateConnectionRemainsUsableAsync();
    }

    [Fact]
    public async Task ReadRate_ApplicationPausesReading_PreservesCreditAndExcludesPausedTime()
    {
        _serviceContext.ServerOptions.Limits.MinRequestBodyDataRate = new MinDataRate(100, TimeSpan.FromSeconds(2.5));
        var readingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumeReading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Http3Api.InitializeConnectionAsync(async context =>
        {
            var buffer = new byte[600];
            var initialRead = context.Request.Body.ReadExactlyAsync(buffer);
            readingStarted.SetResult();
            await initialRead;
            await context.Response.Body.WriteAsync(new byte[1]);
            await resumeReading.Task;

            var read = context.Request.Body.ReadAsync(buffer);
            await context.Response.Body.WriteAsync(new byte[1]);
            await read;
        });
        await (await Http3Api.GetInboundControlStream()).ExpectSettingsAsync();
        Http3Api.OutboundControlStream = await Http3Api.CreateControlStream();

        try
        {
            var stream = await Http3Api.CreateRequestStream(ReadRateRequestHeaders(600), endStream: false);
            await readingStarted.Task.DefaultTimeout();
            await stream.SendDataAsync(new byte[600], endStream: false);
            await stream.ExpectHeadersAsync();
            await stream.ExpectDataAsync();
            Http3Api.AdvanceTime(Heartbeat.Interval);
            Http3Api.AdvanceTime(TimeSpan.FromSeconds(30));
            _mockTimeoutHandler.VerifyNoOtherCalls();

            resumeReading.SetResult();
            await stream.ExpectDataAsync();
            Http3Api.AdvanceTime(TimeSpan.FromSeconds(4.5));
            _mockTimeoutHandler.VerifyNoOtherCalls();

            Http3Api.AdvanceTime(TimeSpan.FromSeconds(1));
            await stream.WaitForStreamErrorAsync(Http3ErrorCode.RequestCancelled);
            Assert.Null(Http3Api.Connection.MetricsContext.ConnectionEndReason);
        }
        finally
        {
            resumeReading.TrySetResult();
        }
    }

    private async Task<Http3RequestStream> StartReadRateStreamAsync(int bytes)
    {
        var stream = await Http3Api.CreateRequestStream(ReadRateRequestHeaders(bytes), endStream: false);
        if (bytes > 0)
        {
            await stream.SendDataAsync(new byte[bytes], endStream: false);
        }
        await stream.ExpectHeadersAsync();
        await stream.ExpectDataAsync();

        return stream;
    }

    private async Task VerifyReadRateConnectionRemainsUsableAsync()
    {
        var stream = await Http3Api.CreateRequestStream(ReadRateRequestHeaders(0), endStream: true);
        await stream.ExpectHeadersAsync();
        await stream.ExpectDataAsync();
        await stream.ExpectReceiveEndOfStream();
        Assert.Null(Http3Api.Connection.MetricsContext.ConnectionEndReason);
    }

    [Fact]
    public async Task KeepAliveTimeout_ControlStreamNotReceived_ConnectionClosed()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        await Http3Api.InitializeConnectionAsync(_noopApplication).DefaultTimeout();

        var controlStream = await Http3Api.GetInboundControlStream().DefaultTimeout();
        await controlStream.ExpectSettingsAsync().DefaultTimeout();

        Http3Api.AdvanceTime(limits.KeepAliveTimeout + TimeSpan.FromTicks(1));

        await Http3Api.WaitForConnectionStopAsync(0, false, expectedErrorCode: Http3ErrorCode.NoError);
        MetricsAssert.Equal(ConnectionEndReason.KeepAliveTimeout, Http3Api.ConnectionTags);
    }

    [Fact]
    public async Task KeepAliveTimeout_RequestNotReceived_ConnectionClosed()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        await Http3Api.InitializeConnectionAsync(_noopApplication).DefaultTimeout();
        await Http3Api.CreateControlStream();

        var controlStream = await Http3Api.GetInboundControlStream().DefaultTimeout();
        await controlStream.ExpectSettingsAsync().DefaultTimeout();

        Http3Api.AdvanceTime(limits.KeepAliveTimeout + TimeSpan.FromTicks(1));

        await Http3Api.WaitForConnectionStopAsync(0, false, expectedErrorCode: Http3ErrorCode.NoError);
        MetricsAssert.Equal(ConnectionEndReason.KeepAliveTimeout, Http3Api.ConnectionTags);
    }

    [Fact]
    public async Task KeepAliveTimeout_AfterRequestComplete_ConnectionClosed()
    {
        var requestHeaders = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
        };

        var limits = _serviceContext.ServerOptions.Limits;

        await Http3Api.InitializeConnectionAsync(_noopApplication).DefaultTimeout();

        await Http3Api.CreateControlStream();
        var controlStream = await Http3Api.GetInboundControlStream().DefaultTimeout();
        await controlStream.ExpectSettingsAsync().DefaultTimeout();
        var requestStream = await Http3Api.CreateRequestStream(requestHeaders, endStream: true);
        await requestStream.ExpectHeadersAsync();

        await requestStream.ExpectReceiveEndOfStream();
        await requestStream.OnDisposedTask.DefaultTimeout();

        Http3Api.AdvanceTime(limits.KeepAliveTimeout + Heartbeat.Interval + TimeSpan.FromTicks(1));

        await Http3Api.WaitForConnectionStopAsync(4, false, expectedErrorCode: Http3ErrorCode.NoError);
        MetricsAssert.Equal(ConnectionEndReason.KeepAliveTimeout, Http3Api.ConnectionTags);
    }

    [Fact]
    public async Task KeepAliveTimeout_LongRunningRequest_KeepsConnectionAlive()
    {
        var requestHeaders = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
        };

        var limits = _serviceContext.ServerOptions.Limits;
        var requestReceivedTcs = new TaskCompletionSource();
        var requestFinishedTcs = new TaskCompletionSource();

        await Http3Api.InitializeConnectionAsync(_ =>
        {
            requestReceivedTcs.SetResult();
            return requestFinishedTcs.Task;
        }).DefaultTimeout();

        await Http3Api.CreateControlStream();
        var controlStream = await Http3Api.GetInboundControlStream().DefaultTimeout();
        await controlStream.ExpectSettingsAsync().DefaultTimeout();
        var requestStream = await Http3Api.CreateRequestStream(requestHeaders, endStream: true);

        await requestReceivedTcs.Task;

        Http3Api.AdvanceTime(limits.KeepAliveTimeout);
        Http3Api.AdvanceTime(limits.KeepAliveTimeout);
        Http3Api.AdvanceTime(limits.KeepAliveTimeout);
        Http3Api.AdvanceTime(limits.KeepAliveTimeout);
        Http3Api.AdvanceTime(limits.KeepAliveTimeout);

        requestFinishedTcs.SetResult();

        await requestStream.ExpectHeadersAsync();

        await requestStream.ExpectReceiveEndOfStream();
        await requestStream.OnDisposedTask.DefaultTimeout();

        Http3Api.AdvanceTime(limits.KeepAliveTimeout + Heartbeat.Interval + TimeSpan.FromTicks(1));

        await Http3Api.WaitForConnectionStopAsync(4, false, expectedErrorCode: Http3ErrorCode.NoError);
        MetricsAssert.Equal(ConnectionEndReason.KeepAliveTimeout, Http3Api.ConnectionTags);
    }

    [Fact]
    public async Task HEADERS_IncompleteFrameReceivedWithinRequestHeadersTimeout_StreamError()
    {
        var timeProvider = _serviceContext.FakeTimeProvider;
        var timestamp = timeProvider.GetTimestamp();
        var limits = _serviceContext.ServerOptions.Limits;

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, null).DefaultTimeout();

        var controlStream = await Http3Api.GetInboundControlStream().DefaultTimeout();
        await controlStream.ExpectSettingsAsync().DefaultTimeout();

        await requestStream.SendHeadersPartialAsync().DefaultTimeout();

        await requestStream.OnStreamCreatedTask;

        var serverRequestStream = Http3Api.Connection._streams[requestStream.StreamId];

        Http3Api.TriggerTick();
        Http3Api.TriggerTick(limits.RequestHeadersTimeout);

        Assert.Equal(timeProvider.GetTimestamp(timestamp, limits.RequestHeadersTimeout), serverRequestStream.StreamTimeoutTimestamp);

        Http3Api.TriggerTick(TimeSpan.FromTicks(1));

        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.RequestRejected,
            AssertExpectedErrorMessages,
            CoreStrings.BadRequest_RequestHeadersTimeout);
    }

    [Fact]
    public async Task HEADERS_IncompleteInitialHeadersFrameReceivedWithinRequestHeadersTimeout_RequestRejected()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, null).DefaultTimeout();

        var controlStream = await Http3Api.GetInboundControlStream().DefaultTimeout();
        await controlStream.ExpectSettingsAsync().DefaultTimeout();

        // A HEADERS frame with a nonempty, incomplete payload as the first frame on the stream.
        await requestStream.SendTrailerHeadersPartialAsync().DefaultTimeout();

        await requestStream.OnStreamCreatedTask;

        Http3Api.TriggerTick();
        Http3Api.TriggerTick(limits.RequestHeadersTimeout);
        Http3Api.TriggerTick(TimeSpan.FromTicks(1));

        // The request never reached the app, so it is safe for the client to retry.
        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.RequestRejected,
            AssertExpectedErrorMessages,
            CoreStrings.BadRequest_RequestHeadersTimeout);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HEADERS_HeaderFrameReceivedWithinRequestHeadersTimeout_Success(bool pendingStreamsEnabled)
    {
        Http3Api._serviceContext.ServerOptions.EnableWebTransportAndH3Datagrams = pendingStreamsEnabled;

        var timestamp = _serviceContext.FakeTimeProvider.GetTimestamp();
        var limits = _serviceContext.ServerOptions.Limits;
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Custom"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(_noopApplication, null).DefaultTimeout();

        var controlStream = await Http3Api.GetInboundControlStream().DefaultTimeout();
        await controlStream.ExpectSettingsAsync().DefaultTimeout();

        dynamic serverRequestStream;

        if (pendingStreamsEnabled)
        {
            await requestStream.OnUnidentifiedStreamCreatedTask.DefaultTimeout();

            serverRequestStream = Http3Api.Connection._unidentifiedStreams[requestStream.StreamId];
        }
        else
        {
            await requestStream.OnStreamCreatedTask.DefaultTimeout();

            serverRequestStream = Http3Api.Connection._streams[requestStream.StreamId];
        }

        Http3Api.TriggerTick();
        Http3Api.AdvanceTime(limits.RequestHeadersTimeout);

        Assert.Equal(_serviceContext.TimeProvider.GetTimestamp(timestamp, limits.RequestHeadersTimeout), serverRequestStream.StreamTimeoutTimestamp);

        await requestStream.SendHeadersAsync(headers).DefaultTimeout();

        await requestStream.OnHeaderReceivedTask.DefaultTimeout();

        Http3Api.AdvanceTime(TimeSpan.FromTicks(1));

        await requestStream.SendDataAsync(Memory<byte>.Empty, endStream: true);

        await requestStream.ExpectHeadersAsync();

        await requestStream.ExpectReceiveEndOfStream();
    }

    [Fact]
    public async Task ControlStream_HeaderNotReceivedWithinRequestHeadersTimeout_StreamError_PendingStreamsEnabled()
    {
        Http3Api._serviceContext.ServerOptions.EnableWebTransportAndH3Datagrams = true;

        var timeProvider = _serviceContext.FakeTimeProvider;
        var timestamp = timeProvider.GetTimestamp();
        var limits = _serviceContext.ServerOptions.Limits;

        await Http3Api.InitializeConnectionAsync(_noopApplication).DefaultTimeout();

        var controlStream = await Http3Api.GetInboundControlStream().DefaultTimeout();
        await controlStream.ExpectSettingsAsync().DefaultTimeout();

        var outboundControlStream = await Http3Api.CreateControlStream(id: null);

        await outboundControlStream.OnUnidentifiedStreamCreatedTask.DefaultTimeout();
        var serverInboundControlStream = Http3Api.Connection._unidentifiedStreams[outboundControlStream.StreamId];

        Http3Api.TriggerTick();
        Http3Api.AdvanceTime(limits.RequestHeadersTimeout);

        Assert.Equal(timeProvider.GetTimestamp(timestamp, limits.RequestHeadersTimeout), serverInboundControlStream.StreamTimeoutTimestamp);

        Http3Api.AdvanceTime(TimeSpan.FromTicks(1));
    }

    [Fact]
    public async Task ControlStream_HeaderNotReceivedWithinRequestHeadersTimeout_StreamError()
    {
        Http3Api._serviceContext.ServerOptions.EnableWebTransportAndH3Datagrams = false;

        var timeProvider = _serviceContext.FakeTimeProvider;
        var timestamp = timeProvider.GetTimestamp();
        Http3Api._timeoutControl.Initialize();
        var limits = _serviceContext.ServerOptions.Limits;
        var headers = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "Custom"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        await Http3Api.InitializeConnectionAsync(_noopApplication).DefaultTimeout();

        var controlStream = await Http3Api.GetInboundControlStream().DefaultTimeout();
        await controlStream.ExpectSettingsAsync().DefaultTimeout();

        var outboundControlStream = await Http3Api.CreateControlStream(id: null);

        await outboundControlStream.OnStreamCreatedTask.DefaultTimeout();

        var serverInboundControlStream = Http3Api.Connection._streams[outboundControlStream.StreamId];

        Http3Api.TriggerTick();
        Http3Api.TriggerTick(limits.RequestHeadersTimeout);

        Assert.Equal(timeProvider.GetTimestamp(timestamp, limits.RequestHeadersTimeout), serverInboundControlStream.StreamTimeoutTimestamp);

        Http3Api.TriggerTick(TimeSpan.FromTicks(1));

        await outboundControlStream.WaitForStreamErrorAsync(
            Http3ErrorCode.StreamCreationError,
            AssertExpectedErrorMessages,
            CoreStrings.Http3ControlStreamHeaderTimeout);
    }

    [Fact]
    public async Task ControlStream_HeaderReceivedWithinRequestHeadersTimeout_StreamError()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        await Http3Api.InitializeConnectionAsync(_noopApplication).DefaultTimeout();

        var controlStream = await Http3Api.GetInboundControlStream().DefaultTimeout();
        await controlStream.ExpectSettingsAsync().DefaultTimeout();

        Http3Api.TriggerTick();
        Http3Api.TriggerTick(limits.RequestHeadersTimeout + TimeSpan.FromTicks(1));

        var outboundControlStream = await Http3Api.CreateControlStream(id: 0);

        await outboundControlStream.OnStreamCreatedTask.DefaultTimeout();

        Http3Api.TriggerTick();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ControlStream_RequestHeadersTimeoutMaxValue_ExpirationIsMaxValue(bool pendingStreamEnabled)
    {
        Http3Api._serviceContext.ServerOptions.EnableWebTransportAndH3Datagrams = pendingStreamEnabled;

        var timeProvider = _serviceContext.FakeTimeProvider;
        var limits = _serviceContext.ServerOptions.Limits;
        limits.RequestHeadersTimeout = TimeSpan.MaxValue;

        await Http3Api.InitializeConnectionAsync(_noopApplication).DefaultTimeout();

        var controlStream = await Http3Api.GetInboundControlStream().DefaultTimeout();
        await controlStream.ExpectSettingsAsync().DefaultTimeout();

        var outboundControlStream = await Http3Api.CreateControlStream(id: null);

        dynamic serverInboundControlStream;
        if (pendingStreamEnabled)
        {
            await outboundControlStream.OnUnidentifiedStreamCreatedTask.DefaultTimeout();
            serverInboundControlStream = Http3Api.Connection._unidentifiedStreams[outboundControlStream.StreamId];
        }
        else
        {
            await outboundControlStream.OnStreamCreatedTask.DefaultTimeout();
            serverInboundControlStream = Http3Api.Connection._streams[outboundControlStream.StreamId];
        }

        Http3Api.TriggerTick();

        Assert.Equal(TimeSpan.MaxValue.ToTicks(timeProvider), serverInboundControlStream.StreamTimeoutTimestamp);
    }

    [Fact]
    public async Task DATA_Received_TooSlowlyOnSmallRead_AbortsStreamAfterGracePeriod()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinRequestBodyDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        Http3Api._timeoutControl.Initialize();

        await Http3Api.InitializeConnectionAsync(_readRateApplication);

        var inboundControlStream = await Http3Api.GetInboundControlStream();
        await inboundControlStream.ExpectSettingsAsync();

        // _helloWorldBytes is 12 bytes, and 12 bytes / 240 bytes/sec = .05 secs which is far below the grace period.
        var requestStream = await Http3Api.CreateRequestStream(ReadRateRequestHeaders(_helloWorldBytes.Length), endStream: false);
        await requestStream.SendDataAsync(_helloWorldBytes, endStream: false);

        await requestStream.ExpectHeadersAsync();

        await requestStream.ExpectDataAsync();

        // Don't send any more data and advance just to and then past the grace period.
        Http3Api.AdvanceTime(limits.MinRequestBodyDataRate.GracePeriod);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        Http3Api.AdvanceTime(TimeSpan.FromTicks(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);

        await requestStream.WaitForStreamErrorAsync(Http3ErrorCode.RequestCancelled);
        await VerifyReadRateConnectionRemainsUsableAsync();

        _mockTimeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ResponseDrain_SlowerThanMinimumDataRate_AbortsConnection()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinResponseDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        await Http3Api.InitializeConnectionAsync(_noopApplication);

        var inboundControlStream = await Http3Api.GetInboundControlStream();
        await inboundControlStream.ExpectSettingsAsync();

        var requestStream = await Http3Api.CreateRequestStream(new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "GET"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        }, null, true, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

        await requestStream.OnDisposingTask.DefaultTimeout();

        Http3Api.TriggerTick();
        Assert.Null(requestStream.StreamContext._error);

        Http3Api.TriggerTick(TimeSpan.FromTicks(1));
        Assert.Null(requestStream.StreamContext._error);

        Http3Api.TriggerTick(limits.MinResponseDataRate.GracePeriod);

        requestStream.StartStreamDisposeTcs.TrySetResult();

        await Http3Api.WaitForConnectionErrorAsync<Http3ConnectionErrorException>(
            ignoreNonGoAwayFrames: false,
            expectedLastStreamId: 4,
            Http3ErrorCode.InternalError,
            matchExpectedErrorMessage: AssertExpectedErrorMessages,
            expectedErrorMessage: CoreStrings.ConnectionTimedBecauseResponseMininumDataRateNotSatisfied);
        MetricsAssert.Equal(ConnectionEndReason.MinResponseDataRate, Http3Api.ConnectionTags);

        Assert.Contains(TestSink.Writes, w => w.EventId.Name == "ResponseMinimumDataRateNotSatisfied");
    }

    private class EchoAppWithNotification
    {
        private readonly TaskCompletionSource _writeStartedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task WriteStartedTask => _writeStartedTcs.Task;

        public async Task RunApp(HttpContext context)
        {
            await context.Response.Body.FlushAsync();

            var buffer = new byte[16 * 1024];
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
        var fakeTimeProvider = _serviceContext.FakeTimeProvider;
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinResponseDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        // Disable response buffering so "socket" backpressure is observed immediately.
        limits.MaxResponseBufferSize = 0;

        Http3Api._timeoutControl.Initialize();

        var app = new EchoAppWithNotification();
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(app.RunApp, _browserRequestHeaders, endStream: false);
        await requestStream.SendDataAsync(_helloWorldBytes, endStream: true);

        await requestStream.ExpectHeadersAsync();

        await app.WriteStartedTask.DefaultTimeout();

        // Complete timing of the request body so we don't induce any unexpected request body rate timeouts.
        Http3Api._timeoutControl.Tick(fakeTimeProvider.GetTimestamp());

        // Don't read data frame to induce "socket" backpressure.
        Http3Api.AdvanceTime(TimeSpan.FromSeconds((requestStream.BytesReceived + _helloWorldBytes.Length) / limits.MinResponseDataRate.BytesPerSecond) +
            limits.MinResponseDataRate.GracePeriod + Heartbeat.Interval - TimeSpan.FromSeconds(.5));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        Http3Api.AdvanceTime(TimeSpan.FromSeconds(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.WriteDataRate), Times.Once);

        // The "hello, world" bytes are buffered from before the timeout, but not an END_STREAM data frame.
        var data = await requestStream.ExpectDataAsync();
        Assert.Equal(_helloWorldBytes.Length, data.Length);

        _mockTimeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DATA_Sent_TooSlowlyDueToSocketBackPressureOnLargeWrite_AbortsConnectionAfterRateTimeout()
    {
        var fakeTimeProvider = _serviceContext.FakeTimeProvider;
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinResponseDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        // Disable response buffering so "socket" backpressure is observed immediately.
        limits.MaxResponseBufferSize = 0;

        Http3Api._timeoutControl.Initialize();

        var app = new EchoAppWithNotification();
        var requestStream = await Http3Api.InitializeConnectionAndStreamsAsync(app.RunApp, _browserRequestHeaders, endStream: false);
        await requestStream.SendDataAsync(_maxData, endStream: true);

        await requestStream.ExpectHeadersAsync();

        await app.WriteStartedTask.DefaultTimeout();

        // Complete timing of the request body so we don't induce any unexpected request body rate timeouts.
        Http3Api._timeoutControl.Tick(fakeTimeProvider.GetTimestamp());

        var timeToWriteMaxData = TimeSpan.FromSeconds((requestStream.BytesReceived + _maxData.Length) / limits.MinResponseDataRate.BytesPerSecond) +
            limits.MinResponseDataRate.GracePeriod + Heartbeat.Interval - TimeSpan.FromSeconds(.5);

        // Don't read data frame to induce "socket" backpressure.
        Http3Api.AdvanceTime(timeToWriteMaxData);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        Http3Api.AdvanceTime(TimeSpan.FromSeconds(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.WriteDataRate), Times.Once);

        // The _maxData bytes are buffered from before the timeout, but not an END_STREAM data frame.
        await requestStream.ExpectDataAsync();

        _mockTimeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DATA_Received_TooSlowlyOnLargeRead_AbortsStreamAfterRateTimeout()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinRequestBodyDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        Http3Api._timeoutControl.Initialize();

        await Http3Api.InitializeConnectionAsync(_readRateApplication);

        var inboundControlStream = await Http3Api.GetInboundControlStream();
        await inboundControlStream.ExpectSettingsAsync();

        // _maxData is 16 KiB, and 16 KiB / 240 bytes/sec ~= 68 secs which is far above the grace period.
        var requestStream = await Http3Api.CreateRequestStream(ReadRateRequestHeaders(_maxData.Length), endStream: false);
        await requestStream.SendDataAsync(_maxData, endStream: false);

        await requestStream.ExpectHeadersAsync();

        await requestStream.ExpectDataAsync();

        // Due to the imprecision of floating point math and the fact that TimeoutControl derives rate from elapsed
        // time for reads instead of vice versa like for writes, use a half-second instead of single-tick cushion.
        var timeToReadMaxData = TimeSpan.FromSeconds(_maxData.Length / limits.MinRequestBodyDataRate.BytesPerSecond) - TimeSpan.FromSeconds(.5);

        // Don't send any more data and advance just to and then past the rate timeout.
        Http3Api.AdvanceTime(timeToReadMaxData);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        Http3Api.AdvanceTime(TimeSpan.FromSeconds(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);

        await requestStream.WaitForStreamErrorAsync(Http3ErrorCode.RequestCancelled);
        await VerifyReadRateConnectionRemainsUsableAsync();

        _mockTimeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DATA_Received_TooSlowlyOnMultipleStreams_AbortsStreamsAfterAdditiveRateTimeout()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinRequestBodyDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        Http3Api._timeoutControl.Initialize();

        await Http3Api.InitializeConnectionAsync(_readRateApplication);

        var inboundControlStream = await Http3Api.GetInboundControlStream();
        await inboundControlStream.ExpectSettingsAsync();

        // _maxData is 16 KiB, and 16 KiB / 240 bytes/sec ~= 68 secs which is far above the grace period.
        var requestStream1 = await Http3Api.CreateRequestStream(ReadRateRequestHeaders(_maxData.Length), endStream: false);
        await requestStream1.SendDataAsync(_maxData, endStream: false);

        await requestStream1.ExpectHeadersAsync();
        await requestStream1.ExpectDataAsync();

        var requestStream2 = await Http3Api.CreateRequestStream(ReadRateRequestHeaders(_maxData.Length), endStream: false);
        await requestStream2.SendDataAsync(_maxData, endStream: false);

        await requestStream2.ExpectHeadersAsync();
        await requestStream2.ExpectDataAsync();

        var timeToReadMaxData = TimeSpan.FromSeconds(_maxData.Length / limits.MinRequestBodyDataRate.BytesPerSecond);
        // Double the timeout for the second stream.
        timeToReadMaxData += timeToReadMaxData;

        // Due to the imprecision of floating point math and the fact that TimeoutControl derives rate from elapsed
        // time for reads instead of vice versa like for writes, use a half-second instead of single-tick cushion.
        timeToReadMaxData -= TimeSpan.FromSeconds(.5);

        // Don't send any more data and advance just to and then past the rate timeout.
        Http3Api.AdvanceTime(timeToReadMaxData);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        Http3Api.AdvanceTime(TimeSpan.FromSeconds(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);

        await requestStream1.WaitForStreamErrorAsync(Http3ErrorCode.RequestCancelled);
        await requestStream2.WaitForStreamErrorAsync(Http3ErrorCode.RequestCancelled);
        await VerifyReadRateConnectionRemainsUsableAsync();

        _mockTimeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DATA_Received_TooSlowlyOnSecondStream_AbortsStreamAfterNonAdditiveRateTimeout()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinRequestBodyDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        Http3Api._timeoutControl.Initialize();

        await Http3Api.InitializeConnectionAsync(_readRateApplication);

        var inboundControlStream = await Http3Api.GetInboundControlStream();
        await inboundControlStream.ExpectSettingsAsync();

        Logger.LogInformation("Sending first request");

        // _maxData is 16 KiB, and 16 KiB / 240 bytes/sec ~= 68 secs which is far above the grace period.
        var requestStream1 = await Http3Api.CreateRequestStream(ReadRateRequestHeaders(_maxData.Length), endStream: false);
        await requestStream1.SendDataAsync(_maxData, endStream: true);

        await requestStream1.ExpectHeadersAsync();
        await requestStream1.ExpectDataAsync();

        await requestStream1.ExpectReceiveEndOfStream();

        Logger.LogInformation("Sending second request");
        var requestStream2 = await Http3Api.CreateRequestStream(ReadRateRequestHeaders(_maxData.Length), endStream: false);
        await requestStream2.SendDataAsync(_maxData, endStream: false);

        await requestStream2.ExpectHeadersAsync();
        await requestStream2.ExpectDataAsync();

        // Due to the imprecision of floating point math and the fact that TimeoutControl derives rate from elapsed
        // time for reads instead of vice versa like for writes, use a half-second instead of single-tick cushion.
        var timeToReadMaxData = TimeSpan.FromSeconds(_maxData.Length / limits.MinRequestBodyDataRate.BytesPerSecond) - TimeSpan.FromSeconds(.5);

        // Don't send any more data and advance just to and then past the rate timeout.
        Http3Api.AdvanceTime(timeToReadMaxData);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        Http3Api.AdvanceTime(TimeSpan.FromSeconds(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);

        await requestStream2.WaitForStreamErrorAsync(Http3ErrorCode.RequestCancelled);
        await VerifyReadRateConnectionRemainsUsableAsync();

        _mockTimeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DATA_Received_SlowlyWhenRateLimitDisabledPerRequest_DoesNotAbortConnection()
    {
        var limits = _serviceContext.ServerOptions.Limits;

        // Use non-default value to ensure the min request and response rates aren't mixed up.
        limits.MinRequestBodyDataRate = new MinDataRate(480, TimeSpan.FromSeconds(2.5));

        Http3Api._timeoutControl.Initialize();

        await Http3Api.InitializeConnectionAsync(context =>
        {
            // Completely disable rate limiting for this stream.
            context.Features.Get<IHttpMinRequestBodyDataRateFeature>().MinDataRate = null;
            return _readRateApplication(context);
        });

        var inboundControlStream = await Http3Api.GetInboundControlStream();
        await inboundControlStream.ExpectSettingsAsync();

        Http3Api.OutboundControlStream = await Http3Api.CreateControlStream();

        // _helloWorldBytes is 12 bytes, and 12 bytes / 240 bytes/sec = .05 secs which is far below the grace period.
        var requestStream = await Http3Api.CreateRequestStream(ReadRateRequestHeaders(_helloWorldBytes.Length), endStream: false);
        await requestStream.SendDataAsync(_helloWorldBytes, endStream: false);

        await requestStream.ExpectHeadersAsync();

        await requestStream.ExpectDataAsync();

        // Don't send any more data and advance just to and then past the grace period.
        Http3Api.AdvanceTime(limits.MinRequestBodyDataRate.GracePeriod);

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        Http3Api.AdvanceTime(TimeSpan.FromTicks(1));

        _mockTimeoutHandler.Verify(h => h.OnTimeout(It.IsAny<TimeoutReason>()), Times.Never);

        await requestStream.SendDataAsync(_helloWorldBytes, endStream: true);

        await requestStream.ExpectReceiveEndOfStream();

        _mockTimeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task HEADERS_TrailerIncompleteFrameReceivedWithinRequestHeadersTimeout_StreamError()
    {
        // Verifies that a fragmented trailer HEADERS frame (payload spans multiple reads)
        // arms RequestHeadersTimeout, preventing the stream from hanging indefinitely.
        var postRequestHeaders = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var timeProvider = _serviceContext.FakeTimeProvider;
        var limits = _serviceContext.ServerOptions.Limits;

        await Http3Api.InitializeConnectionAsync(async context =>
        {
            // Read the request body to keep the stream alive
            var buffer = new byte[1024];
            while (await context.Request.Body.ReadAsync(buffer) > 0) { }
        }).DefaultTimeout();

        await Http3Api.CreateControlStream();
        var controlStream = await Http3Api.GetInboundControlStream().DefaultTimeout();
        await controlStream.ExpectSettingsAsync().DefaultTimeout();

        var requestStream = await Http3Api.CreateRequestStream(postRequestHeaders, endStream: false);

        await requestStream.OnHeaderReceivedTask.DefaultTimeout();

        // Send some body data
        await requestStream.SendDataAsync(_helloWorldBytes.AsMemory(), endStream: false);

        // Send a partial trailer HEADERS frame (declares 100 bytes, only sends 1)
        await requestStream.SendTrailerHeadersPartialAsync();

        var serverRequestStream = Http3Api.Connection._streams[requestStream.StreamId];

        // The stream should now have IsReceivingTrailerHeaders = true
        Http3Api.TriggerTick();
        Http3Api.TriggerTick(limits.RequestHeadersTimeout);

        Http3Api.TriggerTick(TimeSpan.FromTicks(1));

        // The request was already dispatched to the app, so it must not be reported as rejected (safe to retry).
        await requestStream.WaitForStreamErrorAsync(
            Http3ErrorCode.RequestCancelled,
            AssertExpectedErrorMessages,
            CoreStrings.BadRequest_RequestHeadersTimeout);
    }

    [Fact]
    public async Task HEADERS_TrailerCompleteFrameReceivedWithinRequestHeadersTimeout_Success()
    {
        // Verifies that a complete (non-fragmented) trailer HEADERS frame does not trigger
        // a timeout and the stream completes successfully.
        var postRequestHeaders = new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        };

        var requestReceivedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await Http3Api.InitializeConnectionAsync(async context =>
        {
            var buffer = new byte[1024];
            while (await context.Request.Body.ReadAsync(buffer) > 0) { }
            requestReceivedTcs.SetResult();
        }).DefaultTimeout();

        await Http3Api.CreateControlStream();
        var controlStream = await Http3Api.GetInboundControlStream().DefaultTimeout();
        await controlStream.ExpectSettingsAsync().DefaultTimeout();

        var requestStream = await Http3Api.CreateRequestStream(postRequestHeaders, endStream: false);

        await requestStream.OnHeaderReceivedTask.DefaultTimeout();

        // Send body data
        await requestStream.SendDataAsync(_helloWorldBytes.AsMemory(), endStream: false);

        // Send a complete trailer HEADERS frame with endStream by completing the transport
        var trailerHeaders = new[]
        {
            new KeyValuePair<string, string>("x-trailer", "value"),
        };
        await requestStream.SendHeadersAsync(trailerHeaders, endStream: true);

        // Wait for the request delegate to complete
        await requestReceivedTcs.Task.DefaultTimeout();

        await requestStream.ExpectHeadersAsync();
        await requestStream.ExpectReceiveEndOfStream();

        // No timeout should have fired
        Http3Api.TriggerTick(_serviceContext.ServerOptions.Limits.RequestHeadersTimeout + TimeSpan.FromTicks(1));
    }
}
