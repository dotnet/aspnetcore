// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http2;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Infrastructure;

namespace Microsoft.AspNetCore.Server.Kestrel.Microbenchmarks;

[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class RequestBodyDataRateBenchmark
{
    private readonly TimeProvider _timeProvider = TimeProvider.System;
    private readonly MinDataRate _minRate = new(240, TimeSpan.FromSeconds(5));
    private readonly ITimeoutHandler _timeoutHandler = new UnexpectedTimeoutHandler();
    private readonly MockTimeoutControl _mockTimeoutControl = new();
    private TestHttp2Stream[] _streams;
    private TimeoutControl _aggregate;
    private TimeoutControl _tracked;
    private long _aggregateTimestamp;
    private long _trackedTimestamp;
    private long _heartbeatTicks;

    [Params(1, 10, 100)]
    public int StreamCount { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _heartbeatTicks = Heartbeat.Interval.ToTicks(_timeProvider);
        _streams = new TestHttp2Stream[StreamCount];
        for (var i = 0; i < StreamCount; i++)
        {
            var stream = new TestHttp2Stream();
            stream.Initialize(TestContextFactory.CreateHttp2StreamContext(
                streamId: (i * 2) + 1,
                timeoutControl: _mockTimeoutControl));
            _streams[i] = stream;
        }

        _aggregate = CreateControl(trackStreams: false);
        _tracked = CreateControl(trackStreams: true);
        foreach (var stream in _streams)
        {
            // Keep enforcement enabled without entering the exceptional timeout path during measurement.
            _aggregate.BytesRead(stream, 1L << 40);
            _tracked.BytesRead(stream, 1L << 40);
            _aggregate.StartTimingRead(stream);
            _tracked.StartTimingRead(stream);
        }
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("Heartbeat")]
    public void AggregateHeartbeat()
        => _aggregate.Tick(_aggregateTimestamp += _heartbeatTicks);

    [Benchmark]
    [BenchmarkCategory("Heartbeat")]
    public void TrackedHeartbeat()
        => _tracked.Tick(_trackedTimestamp += _heartbeatTicks);

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("BytesRead")]
    public void AggregateBytesRead()
    {
        foreach (var stream in _streams)
        {
            _aggregate.BytesRead(stream, 1024);
        }
    }

    [Benchmark]
    [BenchmarkCategory("BytesRead")]
    public void TrackedBytesRead()
    {
        foreach (var stream in _streams)
        {
            _tracked.BytesRead(stream, 1024);
        }
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("ReadCycle")]
    public void AggregateReadCycle()
    {
        foreach (var stream in _streams)
        {
            _aggregate.BytesRead(stream, 1024);
            _aggregate.StopTimingRead(stream);
            _aggregate.StartTimingRead(stream);
        }
    }

    [Benchmark]
    [BenchmarkCategory("ReadCycle")]
    public void TrackedReadCycle()
    {
        foreach (var stream in _streams)
        {
            _tracked.BytesRead(stream, 1024);
            _tracked.StopTimingRead(stream);
            _tracked.StartTimingRead(stream);
        }
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("Registration")]
    public object AggregateRegistration() => CreateControl(trackStreams: false);

    [Benchmark]
    [BenchmarkCategory("Registration")]
    public object TrackedRegistration() => CreateControl(trackStreams: true);

    private TimeoutControl CreateControl(bool trackStreams)
    {
        var limiter = trackStreams ? new StreamRequestBodyDataRateLimiter() : null;
        var control = new TimeoutControl(_timeoutHandler, _timeProvider, limiter);
        control.Initialize(0);
        foreach (var stream in _streams)
        {
            control.StartRequestBody(stream, _minRate);
        }

        return control;
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        foreach (var stream in _streams)
        {
            stream.Dispose();
        }
    }

    private sealed class UnexpectedTimeoutHandler : ITimeoutHandler
    {
        public void OnTimeout(TimeoutReason reason)
        {
            throw new InvalidOperationException($"Unexpected timeout during steady-state measurement: {reason}.");
        }
    }

    private sealed class TestHttp2Stream : Http2Stream
    {
        public override void Execute()
        {
        }
    }
}
