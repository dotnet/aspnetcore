// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Sockets.BindTests;

public class SocketTransportFactoryTests
{
    [Fact]
    public async Task ThrowsNotImplementedExceptionWhenBindingToUriEndPoint()
    {
        var socketTransportFactory = new SocketTransportFactory(Options.Create(new SocketTransportOptions()), new LoggerFactory());
        await Assert.ThrowsAsync<NotImplementedException>(async () => await socketTransportFactory.BindAsync(new UriEndPoint(new Uri("http://127.0.0.1:5554"))));
    }

    [Fact]
    public void SocketConnectionContextFactoryShardsPoolsWhenIOQueueCountIsZero()
    {
        var memoryPoolFactory = new TrackingMemoryPoolFactory();
        var options = new SocketConnectionFactoryOptions
        {
            IOQueueCount = 0,
            MemoryPoolFactory = memoryPoolFactory,
        };

        using (var factory = new SocketConnectionContextFactory(options, NullLogger.Instance))
        {
            Assert.Equal(IOQueue.DefaultCount, memoryPoolFactory.CreatedCount);
            Assert.Equal(0, memoryPoolFactory.DisposedCount);
        }

        Assert.Equal(IOQueue.DefaultCount, memoryPoolFactory.DisposedCount);
    }

    private sealed class TrackingMemoryPoolFactory : IMemoryPoolFactory<byte>
    {
        public int CreatedCount { get; private set; }
        public int DisposedCount { get; private set; }

        public MemoryPool<byte> Create(MemoryPoolOptions options = null)
        {
            CreatedCount++;
            return new TrackingMemoryPool(this);
        }

        private sealed class TrackingMemoryPool(TrackingMemoryPoolFactory owner) : MemoryPool<byte>
        {
            public override int MaxBufferSize => 4096;

            public override IMemoryOwner<byte> Rent(int minBufferSize = -1) => MemoryPool<byte>.Shared.Rent(minBufferSize);

            protected override void Dispose(bool disposing)
            {
                owner.DisposedCount++;
            }
        }
    }
}

