// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http2;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http3;

namespace Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Infrastructure;

internal sealed class StreamRequestBodyDataRateLimiter : IRequestBodyDataRateLimiter
{
    // Timeout collection runs outside TimeoutControl's read lock and must synchronize with updates.
    private readonly Lock _lock = new();

    // Internal for testing.
    internal readonly Dictionary<long, StreamReadState> _streams = new();

    public void StartRequestBody(HttpProtocol context, MinDataRate minRate)
    {
        lock (_lock)
        {
            _streams.Add(GetKey(context), new StreamReadState(minRate));
        }
    }

    public void StopRequestBody(HttpProtocol context)
    {
        lock (_lock)
        {
            var key = GetKey(context);
            ref var state = ref GetState(key);
            Debug.Assert(state.TimingState is not ReadTimingState.AwaitingRead, "Cannot stop a request body while a read is being timed.");
            _streams.Remove(key);
        }
    }

    public void StartTimingRead(HttpProtocol context)
    {
        lock (_lock)
        {
            ref var state = ref GetState(GetKey(context));
            Debug.Assert(state.TimingState is not ReadTimingState.AwaitingRead);
            state.TimingState = ReadTimingState.AwaitingRead;
        }
    }

    public void StopTimingRead(HttpProtocol context)
    {
        lock (_lock)
        {
            ref var state = ref GetState(GetKey(context));
            Debug.Assert(state.TimingState is ReadTimingState.AwaitingRead);
            state.TimingState = ReadTimingState.PausePending;
        }
    }

    public void BytesRead(HttpProtocol context, long count)
    {
        Debug.Assert(count >= 0);
        lock (_lock)
        {
            ref var state = ref CollectionsMarshal.GetValueRefOrNullRef(_streams, GetKey(context));

            // MessageBody also reports bytes for requests with rate limiting disabled.
            if (!Unsafe.IsNullRef(ref state))
            {
                state.BytesRead += count;
            }
        }
    }

    public void Tick(TimeSpan elapsed)
    {
        Debug.Assert(elapsed >= TimeSpan.Zero);

        lock (_lock)
        {
            foreach (var pair in _streams)
            {
                ref var state = ref GetState(pair.Key);
                state.TimedDuringLastTick = state.TimingState is not ReadTimingState.Paused;

                if (state.TimingState is ReadTimingState.Paused)
                {
                    continue;
                }

                state.ElapsedTime += elapsed;

                // Include the final interval before pausing, just like aggregate accounting.
                if (state.TimingState is ReadTimingState.PausePending)
                {
                    state.TimingState = ReadTimingState.Paused;
                }
            }
        }
    }

    public IReadOnlyList<long> CollectTimedOutStreamIds()
    {
        List<long>? streamIds = null;
        lock (_lock)
        {
            foreach (var pair in _streams)
            {
                ref var state = ref GetState(pair.Key);
                if (!state.TimedDuringLastTick || state.TimeoutReported || state.ElapsedTime <= state.MinRate.GracePeriod)
                {
                    continue;
                }

                var elapsedSeconds = state.ElapsedTime.TotalSeconds;
                if (state.BytesRead / elapsedSeconds < state.MinRate.BytesPerSecond)
                {
                    (streamIds ??= []).Add(pair.Key);
                    state.TimeoutReported = true;
                }
            }
        }

        return streamIds is null ? Array.Empty<long>() : streamIds;
    }

    private static long GetKey(HttpProtocol context)
        => context switch
        {
            Http2Stream stream => stream.StreamId,
            Http3Stream stream => stream.StreamId,
            _ => throw new InvalidOperationException($"Unsupported stream type '{context.GetType()}'."),
        };

    private ref StreamReadState GetState(long key)
    {
        Debug.Assert(_lock.IsHeldByCurrentThread);

        ref var state = ref CollectionsMarshal.GetValueRefOrNullRef(_streams, key);
        if (Unsafe.IsNullRef(ref state))
        {
            throw new InvalidOperationException("No request body data rate is being tracked for this stream.");
        }

        return ref state;
    }

    internal struct StreamReadState(MinDataRate minRate)
    {
        public readonly MinDataRate MinRate = minRate;
        public long BytesRead;
        public TimeSpan ElapsedTime;
        public ReadTimingState TimingState;
        public bool TimedDuringLastTick;
        public bool TimeoutReported;
    }

    internal enum ReadTimingState : byte
    {
        Paused,
        AwaitingRead,
        PausePending,
    }
}
