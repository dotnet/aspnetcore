// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.IO.Pipelines;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http2;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http2.FlowControl;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http3;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Infrastructure;
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Microsoft.AspNetCore.Server.Kestrel.Core.Tests;

public class StreamRequestBodyDataRateLimiterTests : IDisposable
{
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly Mock<ITimeoutHandler> _timeoutHandler = new();
    private readonly MinDataRate _minRate = new(100, TimeSpan.FromSeconds(2.5));
    private readonly StreamRequestBodyDataRateLimiter _limiter;
    private readonly TimeoutControl _timeoutControl;
    private readonly List<TestHttp2Stream> _streams = [];

    public StreamRequestBodyDataRateLimiterTests()
    {
        _limiter = new StreamRequestBodyDataRateLimiter();
        _timeoutControl = new TimeoutControl(_timeoutHandler.Object, _timeProvider, _limiter)
        {
            Debugger = Mock.Of<IDebugger>()
        };
        _timeoutControl.Initialize();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void TickAccountsForEachStreamWhileAggregateRatePasses(int streamCount)
    {
        for (var i = 0; i < streamCount; i++)
        {
            var stream = CreateStream((i * 2) + 1);
            _timeoutControl.StartRequestBody(stream, _minRate);
            _timeoutControl.StartTimingRead(stream);
            _timeoutControl.BytesRead(stream, (i + 1) * 1000);
        }

        Tick(TimeSpan.FromSeconds(1));
        Tick(TimeSpan.FromSeconds(1));
        Tick(TimeSpan.FromSeconds(1));

        for (var i = 0; i < streamCount; i++)
        {
            var state = _limiter._streams[(i * 2) + 1];
            Assert.Equal((i + 1) * 1000, state.BytesRead);
            Assert.Equal(TimeSpan.FromSeconds(3), state.ElapsedTime);
            Assert.Same(_minRate, state.MinRate);
        }

        _timeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public void StartingAndFinishingStreamsPreservesOtherStreamAccounting()
    {
        var first = StartReading(1, bytesRead: 1000);
        Tick(Heartbeat.Interval);
        var second = StartReading(3, bytesRead: 2000);
        Tick(Heartbeat.Interval);

        Assert.Equal(TimeSpan.FromSeconds(2), _limiter._streams[1].ElapsedTime);
        Assert.Equal(Heartbeat.Interval, _limiter._streams[3].ElapsedTime);

        _timeoutControl.StopTimingRead(first);
        _timeoutControl.StopRequestBody(first);
        Tick(Heartbeat.Interval);

        Assert.False(_limiter._streams.ContainsKey(first.StreamId));
        Assert.Equal(2000, _limiter._streams[second.StreamId].BytesRead);
        Assert.Equal(TimeSpan.FromSeconds(2), _limiter._streams[second.StreamId].ElapsedTime);
        _timeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public void PausingOneStreamCountsFinalIntervalWithoutPausingOtherStreams()
    {
        var first = StartReading(1, bytesRead: 1000);
        StartReading(3, bytesRead: 1000);
        _timeoutControl.StopTimingRead(first);
        Tick(Heartbeat.Interval);

        Assert.Equal(Heartbeat.Interval, _limiter._streams[1].ElapsedTime);
        Assert.Equal(StreamRequestBodyDataRateLimiter.ReadTimingState.Paused, _limiter._streams[1].TimingState);

        Tick(Heartbeat.Interval);
        Assert.Equal(Heartbeat.Interval, _limiter._streams[1].ElapsedTime);
        Assert.Equal(TimeSpan.FromSeconds(2), _limiter._streams[3].ElapsedTime);

        _timeoutControl.StartTimingRead(first);
        Tick(Heartbeat.Interval);
        Assert.Equal(TimeSpan.FromSeconds(2), _limiter._streams[1].ElapsedTime);
        Assert.Equal(TimeSpan.FromSeconds(3), _limiter._streams[3].ElapsedTime);
        Assert.Equal(1000, _limiter._streams[1].BytesRead);
        _timeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public void ResumingBeforeNextTickCancelsPendingPause()
    {
        var stream = StartReading(1, bytesRead: 1000);
        _timeoutControl.StopTimingRead(stream);
        _timeoutControl.StartTimingRead(stream);
        Tick(Heartbeat.Interval);
        Tick(Heartbeat.Interval);

        Assert.Equal(TimeSpan.FromSeconds(2), _limiter._streams[1].ElapsedTime);
        Assert.Equal(StreamRequestBodyDataRateLimiter.ReadTimingState.AwaitingRead, _limiter._streams[1].TimingState);
    }

    [Fact]
    public void PausingAllStreamsExcludesPausedTimeAndRetainsByteCredit()
    {
        var stream = StartReading(1, bytesRead: 1000);
        _timeoutControl.StopTimingRead(stream);
        Tick(Heartbeat.Interval);
        Tick(TimeSpan.FromSeconds(30));
        Assert.Equal(Heartbeat.Interval, _limiter._streams[1].ElapsedTime);

        _timeoutControl.StartTimingRead(stream);
        Tick(Heartbeat.Interval);
        Assert.Equal(TimeSpan.FromSeconds(2), _limiter._streams[1].ElapsedTime);
        Assert.Equal(1000, _limiter._streams[1].BytesRead);
        _timeoutHandler.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SuppressedAggregateAccountingAlsoSuppressesStreamAccounting(bool useDrainTimeout)
    {
        StartReading(1, bytesRead: 1000);
        var flowControl = new InputFlowControl(initialWindowSize: 2, minWindowSizeIncrement: 1);
        if (useDrainTimeout)
        {
            _timeoutControl.SetTimeout(TimeSpan.FromMinutes(1), TimeoutReason.RequestBodyDrain);
        }
        else
        {
            _timeoutControl.InitializeHttp2(flowControl);
            Assert.True(flowControl.TryAdvance(2));
        }

        Tick(TimeSpan.FromSeconds(10));
        Assert.Equal(TimeSpan.Zero, _limiter._streams[1].ElapsedTime);

        if (useDrainTimeout)
        {
            _timeoutControl.CancelTimeout();
        }
        else
        {
            flowControl.TryUpdateWindow(2, out _);
        }

        Tick(Heartbeat.Interval);
        Assert.Equal(Heartbeat.Interval, _limiter._streams[1].ElapsedTime);
        _timeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public void LongHeartbeatIntervalIsCappedBeforeReachingStreamAccounting()
    {
        StartReading(1, bytesRead: 1000);
        Tick(TimeSpan.FromSeconds(30));

        Assert.Equal(Heartbeat.Interval, _limiter._streams[1].ElapsedTime);
        _timeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public void BytesForUnregisteredStreamDoNotCreateState()
    {
        var unregistered = CreateStream(1);
        StartReading(3, bytesRead: 1000);
        _timeoutControl.BytesRead(unregistered, 2000);
        Tick(Heartbeat.Interval);

        Assert.False(_limiter._streams.ContainsKey(1));
        Assert.Equal(1000, Assert.Single(_limiter._streams).Value.BytesRead);
    }

    [Theory]
    [InlineData(1000L)]
    [InlineData(1_000_000_000L)]
    public void TimestampFrequencyIsConvertedToElapsedTimeBeforeStreamAccounting(long timestampFrequency)
    {
        var timeProvider = Mock.Of<TimeProvider>(p => p.TimestampFrequency == timestampFrequency);
        var limiter = new StreamRequestBodyDataRateLimiter();
        var timeoutControl = new TimeoutControl(_timeoutHandler.Object, timeProvider, limiter)
        {
            Debugger = Mock.Of<IDebugger>()
        };
        timeoutControl.Initialize(0);
        using var stream = new TestHttp2Stream();
        stream.Initialize(TestContextFactory.CreateHttp2StreamContext(streamId: 1, timeoutControl: timeoutControl));
        timeoutControl.StartRequestBody(stream, _minRate);
        timeoutControl.StartTimingRead(stream);
        timeoutControl.BytesRead(stream, 300);

        for (var i = 1; i <= 6; i++)
        {
            timeoutControl.Tick(i * timestampFrequency / 2);
            Assert.Equal(TimeSpan.FromMilliseconds(i * 500), limiter._streams[1].ElapsedTime);
            _timeoutHandler.VerifyNoOtherCalls();
        }

        timeoutControl.Tick(7 * timestampFrequency / 2);

        Assert.Equal(TimeSpan.FromSeconds(3.5), limiter._streams[1].ElapsedTime);
        _timeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);
        Assert.Equal(new long[] { 1 }, limiter.CollectTimedOutStreamIds());
        _timeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public void CompletedStreamIsRemovedAndNextStreamStartsWithFreshState()
    {
        var stream = StartReading(1, bytesRead: 1000);
        Tick(Heartbeat.Interval);
        _timeoutControl.StopTimingRead(stream);
        _timeoutControl.StopRequestBody(stream);

        var nextStream = CreateStream(3);
        _timeoutControl.StartRequestBody(nextStream, _minRate);

        Assert.False(_limiter._streams.ContainsKey(1));
        var state = Assert.Single(_limiter._streams).Value;
        Assert.Equal(0, state.BytesRead);
        Assert.Equal(TimeSpan.Zero, state.ElapsedTime);
        Assert.Equal(StreamRequestBodyDataRateLimiter.ReadTimingState.Paused, state.TimingState);
    }

    [Fact]
    public void Http3StreamsUseFullWidthStreamIdsIncludingZero()
    {
        const long largeStreamId = 1L << 33;
        var first = CreateHttp3Stream(0);
        var second = CreateHttp3Stream(largeStreamId);
        _timeoutControl.StartRequestBody(first, _minRate);
        _timeoutControl.StartTimingRead(first);
        _timeoutControl.BytesRead(first, 1000);
        _timeoutControl.StartRequestBody(second, _minRate);
        _timeoutControl.StartTimingRead(second);
        _timeoutControl.BytesRead(second, 2000);

        Tick(Heartbeat.Interval);

        Assert.Equal(2, _limiter._streams.Count);
        Assert.Equal(1000, _limiter._streams[0].BytesRead);
        Assert.Equal(2000, _limiter._streams[largeStreamId].BytesRead);
        Assert.Equal(Heartbeat.Interval, _limiter._streams[largeStreamId].ElapsedTime);

        _timeoutControl.StopTimingRead(first);
        _timeoutControl.StopRequestBody(first);
        Assert.Equal(largeStreamId, Assert.Single(_limiter._streams).Key);
        _timeoutControl.StopTimingRead(second);
        _timeoutControl.StopRequestBody(second);
        Assert.Empty(_limiter._streams);
    }

    [Fact]
    public void IndividualRateBelowMinimumDoesNotChangeAggregateTimeout()
    {
        StartReading(1, bytesRead: 600);
        StartReading(3, bytesRead: 0);
        for (var i = 0; i < 6; i++)
        {
            Tick(Heartbeat.Interval);
        }

        Assert.Equal(0, _limiter._streams[3].BytesRead);
        Assert.Equal(TimeSpan.FromSeconds(6), _limiter._streams[3].ElapsedTime);
        Assert.False(_limiter._streams[3].TimeoutReported);
        _timeoutHandler.VerifyNoOtherCalls();

        Tick(Heartbeat.Interval);
        _timeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);
        var targets = _limiter.CollectTimedOutStreamIds();
        Assert.Equal(new long[] { 1, 3 }, targets);
        _timeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public void TimedOutStreamsAreReportedOnceAndReturnedTargetsRemainStable()
    {
        StartReading(1, bytesRead: 0);
        for (var i = 0; i < 3; i++)
        {
            Tick(Heartbeat.Interval);
        }

        var targets = _limiter.CollectTimedOutStreamIds();
        Assert.Equal(new long[] { 1 }, targets);
        Assert.Empty(_limiter.CollectTimedOutStreamIds());

        Tick(Heartbeat.Interval);
        Assert.Empty(_limiter.CollectTimedOutStreamIds());
        Assert.Equal(new long[] { 1 }, targets);
    }

    [Fact]
    public void AggregateFailureSelectsOnlyStreamsTimedDuringTickAndPastGracePeriod()
    {
        StartReading(1, bytesRead: 0);
        var paused = StartReading(3, bytesRead: 0);
        _timeoutControl.StopTimingRead(paused);
        Tick(Heartbeat.Interval);
        Tick(Heartbeat.Interval);
        StartReading(5, bytesRead: 0);

        Tick(Heartbeat.Interval);

        Assert.Equal(new long[] { 1 }, _limiter.CollectTimedOutStreamIds());
        Assert.False(_limiter._streams[3].TimeoutReported);
        Assert.False(_limiter._streams[5].TimeoutReported);
        _timeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);
    }

    [Fact]
    public void AggregateFailureDoesNotSelectStreamMeetingItsOwnRate()
    {
        StartReading(1, bytesRead: 0);
        var healthy = StartReading(3, bytesRead: 300);
        Tick(Heartbeat.Interval);
        _timeoutControl.StopTimingRead(healthy);
        Tick(Heartbeat.Interval);
        Tick(Heartbeat.Interval);
        _timeoutHandler.VerifyNoOtherCalls();

        _timeoutControl.StartTimingRead(healthy);
        Tick(Heartbeat.Interval);

        Assert.Equal(TimeSpan.FromSeconds(3), _limiter._streams[3].ElapsedTime);
        Assert.Equal(new long[] { 1 }, _limiter.CollectTimedOutStreamIds());
        Assert.False(_limiter._streams[3].TimeoutReported);
        _timeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);
    }

    [Fact]
    public void FinalIntervalOfDeferredPauseCanSelectStream()
    {
        var stream = StartReading(1, bytesRead: 0);
        Tick(Heartbeat.Interval);
        Tick(Heartbeat.Interval);
        _timeoutControl.StopTimingRead(stream);

        Tick(Heartbeat.Interval);

        Assert.Equal(StreamRequestBodyDataRateLimiter.ReadTimingState.Paused, _limiter._streams[1].TimingState);
        Assert.Equal(new long[] { 1 }, _limiter.CollectTimedOutStreamIds());
        _timeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);
    }

    [Fact]
    public void StreamRecoveringBeforeCollectionIsNotSelected()
    {
        var stream = StartReading(1, bytesRead: 0);
        Tick(Heartbeat.Interval);
        Tick(Heartbeat.Interval);
        Tick(Heartbeat.Interval);
        _timeoutHandler.Verify(h => h.OnTimeout(TimeoutReason.ReadDataRate), Times.Once);
        Assert.False(_limiter._streams[1].TimeoutReported);

        _timeoutControl.BytesRead(stream, 300);

        Assert.Empty(_limiter.CollectTimedOutStreamIds());
        Assert.False(_limiter._streams[1].TimeoutReported);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void TickDoesNotAllocateOrSelectTimeoutTargets(int streamCount)
    {
        for (var i = 0; i < streamCount; i++)
        {
            StartReading((i * 2) + 1, bytesRead: 0);
        }

        var elapsed = Heartbeat.Interval;
        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            _limiter.Tick(elapsed);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        Assert.Equal(0, allocated);
        Assert.All(_limiter._streams.Values, state => Assert.False(state.TimeoutReported));
        _timeoutHandler.VerifyNoOtherCalls();
    }

    [Fact]
    public void CollectionWithNoEligibleTargetsDoesNotAllocate()
    {
        StartReading(1, bytesRead: 1000);
        Tick(Heartbeat.Interval);
        var initialTargets = _limiter.CollectTimedOutStreamIds();
        Assert.NotNull(initialTargets);
        Assert.Empty(initialTargets);

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            _limiter.CollectTimedOutStreamIds();
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        Assert.Equal(0, allocated);
    }

    [Fact]
    public void StreamFinishingBeforeCollectionIsNotSelected()
    {
        var stream = StartReading(1, bytesRead: 0);
        Tick(Heartbeat.Interval);
        Tick(Heartbeat.Interval);
        Tick(Heartbeat.Interval);

        _timeoutControl.StopTimingRead(stream);
        _timeoutControl.StopRequestBody(stream);

        Assert.Empty(_limiter._streams);
        Assert.Empty(_limiter.CollectTimedOutStreamIds());
    }

    private TestHttp2Stream StartReading(int streamId, long bytesRead)
    {
        var stream = CreateStream(streamId);
        _timeoutControl.StartRequestBody(stream, _minRate);
        _timeoutControl.StartTimingRead(stream);
        _timeoutControl.BytesRead(stream, bytesRead);

        return stream;
    }

    private TestHttp2Stream CreateStream(int streamId)
    {
        var stream = new TestHttp2Stream();
        stream.Initialize(TestContextFactory.CreateHttp2StreamContext(streamId: streamId, timeoutControl: _timeoutControl));
        _streams.Add(stream);

        return stream;
    }

    private void Tick(TimeSpan elapsed)
    {
        _timeProvider.Advance(elapsed);
        _timeoutControl.Tick(_timeProvider.GetTimestamp());
    }

    private TestHttp3Stream CreateHttp3Stream(long streamId)
    {
        var features = new FeatureCollection();
        features.Set(Mock.Of<IProtocolErrorCodeFeature>());
        features.Set(Mock.Of<IStreamIdFeature>(f => f.StreamId == streamId));
        features.Set(Mock.Of<IStreamAbortFeature>());
        features.Set(Mock.Of<IStreamClosedFeature>());
        var context = TestContextFactory.CreateHttp3StreamContext(
            connectionFeatures: features,
            memoryPool: MemoryPool<byte>.Shared,
            transport: DuplexPipe.CreateConnectionPair(new PipeOptions(), new PipeOptions()).Application,
            timeoutControl: _timeoutControl);
        var stream = new TestHttp3Stream();
        stream.Initialize(context);

        return stream;
    }

    public void Dispose()
    {
        foreach (var stream in _streams)
        {
            stream.Dispose();
        }
    }

    private sealed class TestHttp2Stream : Http2Stream
    {
        public override void Execute()
        {
        }
    }

    private sealed class TestHttp3Stream : Http3Stream
    {
        public override void Execute()
        {
        }
    }
}
