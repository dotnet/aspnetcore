// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.IO.Pipelines;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http2;
using Microsoft.AspNetCore.InternalTesting;
using Xunit;

namespace Microsoft.AspNetCore.Server.Kestrel.Core.Tests;

public class Http2OutputProducerTests
{
    [Fact]
    public void GetFakeMemoryWithZeroSizeHintReturnsNonEmptyMemory()
    {
        var context = TestContextFactory.CreateHttp2StreamContext(
            serviceContext: new TestServiceContext(),
            memoryPool: MemoryPool<byte>.Shared);
        using var stream = new TestHttp2Stream(context);
        var output = Assert.IsType<Http2OutputProducer>(stream.Output);

        var memory = output.GetFakeMemory(0);

        Assert.True(memory.Length > 0);
    }

    [Fact]
    public async Task Write100ContinueAsync_DoesNotWriteAfterResponseHeadersAreScheduled()
    {
        var pipe = new Pipe();
        var serviceContext = TestContextFactory.CreateServiceContext(new KestrelServerOptions());
        var frameWriter = new Http2FrameWriter(pipe.Writer, null, null, 1, null, null, null, MemoryPool<byte>.Shared, serviceContext);
        var context = TestContextFactory.CreateHttp2StreamContext(
            serviceContext: serviceContext,
            streamId: 1,
            frameWriter: frameWriter);
        using var stream = new TestHttp2Stream(context);
        var output = Assert.IsType<Http2OutputProducer>(stream.Output);

        output.WriteResponseHeaders(StatusCodes.Status200OK, null, new HttpResponseHeaders(), ResponseBodyMode.Disabled, appCompleted: false);

        try
        {
            await output.Write100ContinueAsync();

            Assert.False(pipe.Reader.TryRead(out _));
        }
        finally
        {
            await frameWriter.ShutdownAsync();
        }
    }

    private sealed class TestHttp2Stream : Http2Stream
    {
        public TestHttp2Stream(Http2StreamContext context)
        {
            Initialize(context);
        }

        public override void Execute()
        {
        }
    }
}
