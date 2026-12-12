// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets.Internal;

internal sealed class SocketSenderPool : IDisposable
{
    private const int MaxQueueSize = 1024; // REVIEW: Is this good enough?

    private readonly ConcurrentQueue<SocketSender> _queue = new();
    private readonly PerCoreSlot[] _perCoreSlots;
    private int _count;
    private readonly PipeScheduler _scheduler;
    private bool _disposed;

    public SocketSenderPool(PipeScheduler scheduler)
    {
        _scheduler = scheduler;
        _perCoreSlots = new PerCoreSlot[BitOperations.RoundUpToPowerOf2((uint)Environment.ProcessorCount)];
    }

    public PipeScheduler Scheduler => _scheduler;

    public SocketSender Rent()
    {
        var slots = _perCoreSlots;
        ref var slot = ref slots[(uint)Thread.GetCurrentProcessorId() & (uint)(slots.Length - 1)];

        if (slot.Sender is not null && Interlocked.Exchange(ref slot.Sender, null) is { } cached)
        {
            return cached;
        }

        if (_queue.TryDequeue(out var sender))
        {
            Interlocked.Decrement(ref _count);
            return sender;
        }
        return new SocketSender(_scheduler);
    }

    public void Return(SocketSender sender)
    {
        if (_disposed)
        {
            sender.Dispose();
            return;
        }

        var slots = _perCoreSlots;
        ref var slot = ref slots[(uint)Thread.GetCurrentProcessorId() & (uint)(slots.Length - 1)];

        if (slot.Sender is null)
        {
            sender.Reset();
            var previous = Interlocked.Exchange(ref slot.Sender, sender);
            if (previous is null)
            {
                return;
            }

            if (Interlocked.Increment(ref _count) > MaxQueueSize)
            {
                Interlocked.Decrement(ref _count);
                previous.Dispose();
                return;
            }

            _queue.Enqueue(previous);
            return;
        }

        // This counting isn't accurate, but it's good enough for what we need to avoid using _queue.Count which could be expensive
        if (Interlocked.Increment(ref _count) > MaxQueueSize)
        {
            Interlocked.Decrement(ref _count);
            sender.Dispose();
            return;
        }

        sender.Reset();
        _queue.Enqueue(sender);
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            foreach (ref var slot in _perCoreSlots.AsSpan())
            {
                if (slot.Sender is not null && Interlocked.Exchange(ref slot.Sender, null) is { } sender)
                {
                    sender.Dispose();
                }
            }

            while (_queue.TryDequeue(out var sender))
            {
                sender.Dispose();
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PerCoreSlot
    {
        public SocketSender? Sender;
        private readonly Padding _padding;

        [StructLayout(LayoutKind.Explicit, Size = 120)]
        private struct Padding
        {
        }
    }
}
