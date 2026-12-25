// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Threading.Tasks.Sources;
using Microsoft.AspNetCore.Server.IIS;
using Microsoft.AspNetCore.Server.IIS.Core;
using Microsoft.AspNetCore.Server.IIS.Core.IO;
using Windows.Win32.Networking.HttpServer;
using Xunit;

namespace IIS.Tests;

public class AsyncWriteOperationTests
{
    [Theory]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(129)]
    public void DescriptorsRemainValidWhileAsyncWriteIsPending(int chunkCount)
    {
        using var requestHandler = new NativeSafeHandle(new IntPtr(1));
        var operation = new CapturingWriteOperation();

        RunPendingWrite(operation, requestHandler, chunkCount);
    }

    [Fact]
    public void OperationSupportsSmallerLargerSmallerWriteReuse()
    {
        using var requestHandler = new NativeSafeHandle(new IntPtr(1));
        var operation = new CapturingWriteOperation();

        RunPendingWrite(operation, requestHandler, 1);
        RunPendingWrite(operation, requestHandler, 129);
        RunPendingWrite(operation, requestHandler, 3);
    }

    [Fact]
    public async Task GetStatusRemainsPendingAfterContinuationRegistration()
    {
        using var requestHandler = new NativeSafeHandle(new IntPtr(1));
        var operation = new CapturingWriteOperation();
        var sequence = CreateSequence(1, out _);
        operation.Initialize(requestHandler, sequence);

        Assert.Null(operation.Invoke());
        var callbackInvoked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        operation.OnCompleted(
            static state => ((TaskCompletionSource)state!).TrySetResult(),
            callbackInvoked,
            token: 0,
            ValueTaskSourceOnCompletedFlags.None);

        Assert.Equal(ValueTaskSourceStatus.Pending, operation.GetStatus(token: 0));

        var continuation = operation.Complete(0, 64);
        Assert.Equal(ValueTaskSourceStatus.Succeeded, operation.GetStatus(token: 0));
        continuation.Invoke();
        await callbackInvoked.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task CompletionBeforeContinuationRegistrationAllowsImmediateOperationReuse()
    {
        using var requestHandler = new NativeSafeHandle(new IntPtr(1));
        var operation = new CapturingWriteOperation();
        var firstSequence = CreateSequence(1, out _);
        operation.Initialize(requestHandler, firstSequence);

        var firstWrite = new ValueTask<int>(operation, token: 0);
        Assert.Null(operation.Invoke());

        // Complete and publish the first write before its awaiter registers a continuation.
        var continuation = operation.Complete(0, 64);
        Assert.False(operation.IsDataChunksPinned);
        Assert.Equal(0, operation.ActivePayloadPinCount);
        continuation.Invoke();

        var secondSequence = CreateSequence(129, out var secondBuffers);
        var callbackInvoked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        operation.OnCompleted(
            _ =>
            {
                try
                {
                    Assert.Equal(64, firstWrite.GetAwaiter().GetResult());

                    // The continuation can consume and immediately reuse the pooled operation.
                    operation.Initialize(requestHandler, secondSequence);
                    Assert.Null(operation.Invoke());
                    Assert.True(operation.IsDataChunksPinned);
                    Assert.Equal(129, operation.ActivePayloadPinCount);
                    operation.AssertDescriptorsAndPayloads(secondBuffers);
                    callbackInvoked.TrySetResult();
                }
                catch (Exception exception)
                {
                    callbackInvoked.TrySetException(exception);
                }
            },
            state: null,
            token: 0,
            ValueTaskSourceOnCompletedFlags.None);

        await callbackInvoked.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Completion of the old operation must not release the new operation's pins.
        Assert.True(operation.IsDataChunksPinned);
        Assert.Equal(129, operation.ActivePayloadPinCount);

        var secondContinuation = operation.Complete(0, checked((int)secondSequence.Length));
        Assert.False(operation.IsDataChunksPinned);
        Assert.Equal(0, operation.ActivePayloadPinCount);
        secondContinuation.Invoke();
    }

    [Fact]
    public void GetStatusReportsSucceededAfterSuccessfulWrite()
    {
        using var requestHandler = new NativeSafeHandle(new IntPtr(1));
        var operation = new CapturingWriteOperation();
        var sequence = CreateSequence(1, out _);
        operation.Initialize(requestHandler, sequence);

        var pendingWrite = new ValueTask<int>(operation, token: 0);
        Assert.Null(operation.Invoke());
        Assert.Equal(ValueTaskSourceStatus.Pending, operation.GetStatus(token: 0));

        var continuation = operation.Complete(0, 64);
        Assert.Equal(ValueTaskSourceStatus.Succeeded, operation.GetStatus(token: 0));
        continuation.Invoke();

        Assert.Equal(64, pendingWrite.GetAwaiter().GetResult());
    }

    [Fact]
    public void GetStatusReportsFaultedAfterFailedWrite()
    {
        using var requestHandler = new NativeSafeHandle(new IntPtr(1));
        var operation = new CapturingWriteOperation();
        var sequence = CreateSequence(1, out _);
        operation.Initialize(requestHandler, sequence);

        var pendingWrite = new ValueTask<int>(operation, token: 0);
        Assert.Null(operation.Invoke());

        var continuation = operation.Complete(unchecked((int)0x80004005), 0);
        Assert.Equal(ValueTaskSourceStatus.Faulted, operation.GetStatus(token: 0));
        continuation.Invoke();

        Assert.Throws<Microsoft.AspNetCore.Connections.ConnectionResetException>(
            () => pendingWrite.GetAwaiter().GetResult());
    }

    [Fact]
    public void DescriptorPinIsReleasedWhenWriteCompletesSynchronously()
    {
        using var requestHandler = new NativeSafeHandle(new IntPtr(1));
        var operation = new CapturingWriteOperation { CompleteSynchronously = true };
        var sequence = CreateSequence(2, out _);

        operation.Initialize(requestHandler, sequence);

        var continuation = operation.Invoke();

        Assert.NotNull(continuation);
        Assert.False(operation.IsDataChunksPinned);
        Assert.Equal(0, operation.ActivePayloadPinCount);
        continuation!.Value.Invoke();
    }

    [Fact]
    public void EmptyWriteDoesNotReusePreviousDescriptor()
    {
        using var requestHandler = new NativeSafeHandle(new IntPtr(1));
        var operation = new CapturingWriteOperation();

        var firstSequence = CreateSequence(1, out _);
        operation.Initialize(requestHandler, firstSequence);
        var firstWrite = new ValueTask<int>(operation, token: 0);
        Assert.Null(operation.Invoke());
        operation.Complete(0, 64).Invoke();
        Assert.Equal(64, firstWrite.GetAwaiter().GetResult());

        operation.Initialize(requestHandler, default(ReadOnlySequence<byte>));
        var emptyWrite = new ValueTask<int>(operation, token: 0);
        Assert.Null(operation.Invoke());
        Assert.True(operation.IsDataChunksPinned);
        Assert.Equal(0, operation.ActivePayloadPinCount);
        Assert.Equal(1, operation.DescriptorCount);
        unsafe
        {
            var descriptor = (HTTP_DATA_CHUNK*)operation.DescriptorAddress;
            Assert.Equal(HTTP_DATA_CHUNK_TYPE.HttpDataChunkFromMemory, descriptor[0].DataChunkType);
            Assert.Equal(0u, descriptor[0].Anonymous.FromMemory.BufferLength);
            Assert.Equal(IntPtr.Zero, (IntPtr)descriptor[0].Anonymous.FromMemory.pBuffer);
        }

        var continuation = operation.Complete(0, 0);
        Assert.False(operation.IsDataChunksPinned);
        Assert.Equal(0, operation.ActivePayloadPinCount);
        continuation.Invoke();
        Assert.Equal(0, emptyWrite.GetAwaiter().GetResult());
    }

    [Fact]
    public void DescriptorAndPayloadPinsAreReleasedWhenNativeWriteFailsSynchronously()
    {
        using var requestHandler = new NativeSafeHandle(new IntPtr(1));
        var operation = new CapturingWriteOperation
        {
            CompleteSynchronously = true,
            WriteResult = unchecked((int)0x80004005)
        };
        var sequence = CreateSequence(3, out _);
        operation.Initialize(requestHandler, sequence);

        var write = new ValueTask<int>(operation, token: 0);
        var continuation = operation.Invoke();

        Assert.NotNull(continuation);
        Assert.False(operation.IsDataChunksPinned);
        Assert.Equal(0, operation.ActivePayloadPinCount);
        Assert.Equal(ValueTaskSourceStatus.Faulted, operation.GetStatus(token: 0));
        Assert.Throws<Microsoft.AspNetCore.Connections.ConnectionResetException>(
            () => write.GetAwaiter().GetResult());
    }

    [Fact]
    public void DescriptorAndPayloadPinsAreReleasedWhenWriteIsAborted()
    {
        using var requestHandler = new NativeSafeHandle(new IntPtr(1));
        var operation = new CapturingWriteOperation();
        var sequence = CreateSequence(3, out _);
        operation.Initialize(requestHandler, sequence);

        var write = new ValueTask<int>(operation, token: 0);
        Assert.Null(operation.Invoke());
        Assert.True(operation.IsDataChunksPinned);
        Assert.Equal(3, operation.ActivePayloadPinCount);

        var continuation = operation.Complete(NativeMethods.ERROR_OPERATION_ABORTED, 0);

        Assert.False(operation.IsDataChunksPinned);
        Assert.Equal(0, operation.ActivePayloadPinCount);
        Assert.Equal(ValueTaskSourceStatus.Succeeded, operation.GetStatus(token: 0));
        continuation.Invoke();
        Assert.Equal(-1, write.GetAwaiter().GetResult());
    }

    [Fact]
    public void DescriptorPinIsReleasedWhenWriteSequenceThrows()
    {
        using var requestHandler = new NativeSafeHandle(new IntPtr(1));
        var operation = new CapturingWriteOperation { ThrowFromWriteChunks = true };
        var sequence = CreateSequence(2, out _);

        operation.Initialize(requestHandler, sequence);

        Assert.Throws<InvalidOperationException>(() => operation.Invoke());
        Assert.False(operation.IsDataChunksPinned);
        Assert.Equal(0, operation.ActivePayloadPinCount);
    }

    [Fact]
    public void OnCompletedRejectsMultipleContinuationsWithNullState()
    {
        var operation = new BlockingResourceOperation();

        operation.OnCompleted(static _ => { }, state: null, token: 0, ValueTaskSourceOnCompletedFlags.None);

        Assert.Throws<InvalidOperationException>(() =>
            operation.OnCompleted(static _ => { }, state: null, token: 0, ValueTaskSourceOnCompletedFlags.None));
    }

    [Fact]
    public async Task CompletionIsNotPublishedUntilResourcesAreReleased()
    {
        var operation = new BlockingResourceOperation();
        var completionTask = Task.Run(() => operation.Complete(0, 0));
        var callbackInvoked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            await operation.ResourceReleaseStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

            // Completion must remain unpublished while resource release is blocked.
            // Checking status avoids depending on ThreadPool scheduling latency.
            Assert.Equal(ValueTaskSourceStatus.Pending, operation.GetStatus(token: 0));

            operation.OnCompleted(
                static state => ((TaskCompletionSource)state!).TrySetResult(),
                callbackInvoked,
                token: 0,
                ValueTaskSourceOnCompletedFlags.None);

        }
        finally
        {
            operation.AllowResourceRelease.TrySetResult();
        }

        var continuation = await completionTask.WaitAsync(TimeSpan.FromSeconds(10));
        continuation.Invoke();
        await callbackInvoked.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static void RunPendingWrite(CapturingWriteOperation operation, NativeSafeHandle requestHandler, int chunkCount)
    {
        var sequence = CreateSequence(chunkCount, out var buffers);
        operation.Initialize(requestHandler, sequence);

        var pendingWrite = new ValueTask<int>(operation, token: 0);
        Assert.Null(operation.Invoke());
        Assert.True(operation.IsDataChunksPinned);
        Assert.Equal(chunkCount, operation.ActivePayloadPinCount);

        Assert.NotEqual(IntPtr.Zero, operation.DescriptorAddress);
        Assert.Equal(chunkCount, operation.DescriptorCount);

        // Reuse the caller's stack after InvokeOperation has returned, then compact the heap.
        for (var i = 0; i < 8; i++)
        {
            ReuseStack();
        }

        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        operation.AssertDescriptorsAndPayloads(buffers);
        GC.KeepAlive(buffers);

        var continuation = operation.Complete(0, checked((int)sequence.Length));
        Assert.False(operation.IsDataChunksPinned);
        Assert.Equal(0, operation.ActivePayloadPinCount);
        continuation.Invoke();

        Assert.Equal(checked((int)sequence.Length), pendingWrite.GetAwaiter().GetResult());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReuseStack()
    {
        Span<byte> stackBuffer = stackalloc byte[8192];
        stackBuffer.Fill(0xA5);
        Assert.Equal((byte)0xA5, stackBuffer[^1]);
    }

    private static ReadOnlySequence<byte> CreateSequence(int segmentCount, out byte[][] buffers)
    {
        buffers = new byte[segmentCount][];
        buffers[0] = CreateBuffer(0);
        var first = new TestSequenceSegment(buffers[0]);
        var last = first;

        for (var i = 1; i < segmentCount; i++)
        {
            buffers[i] = CreateBuffer(i);
            last = last.Append(buffers[i]);
        }

        return new ReadOnlySequence<byte>(first, 0, last, last.Memory.Length);
    }

    private static byte[] CreateBuffer(int index)
    {
        var buffer = new byte[64];
        Array.Fill(buffer, (byte)(index % 251));
        return buffer;
    }

    private sealed class TestSequenceSegment : ReadOnlySequenceSegment<byte>
    {
        public TestSequenceSegment(ReadOnlyMemory<byte> memory)
        {
            Memory = memory;
        }

        public TestSequenceSegment Append(ReadOnlyMemory<byte> memory)
        {
            var next = new TestSequenceSegment(memory)
            {
                RunningIndex = RunningIndex + Memory.Length
            };

            Next = next;
            return next;
        }
    }

    private sealed class CapturingWriteOperation : AsyncWriteOperationBase
    {
        public IntPtr DescriptorAddress { get; private set; }
        public int DescriptorCount { get; private set; }
        public bool ThrowFromWriteChunks { get; init; }
        public bool CompleteSynchronously { get; init; }
        public int WriteResult { get; init; }

        protected override unsafe int WriteChunks(
            NativeSafeHandle requestHandler,
            int chunkCount,
            HTTP_DATA_CHUNK* dataChunks,
            out bool completionExpected)
        {
            if (ThrowFromWriteChunks)
            {
                throw new InvalidOperationException("Simulated write failure.");
            }

            // Simulate the native API retaining the descriptor pointer until Complete().
            DescriptorAddress = (IntPtr)dataChunks;
            DescriptorCount = chunkCount;
            completionExpected = !CompleteSynchronously;
            return WriteResult;
        }

        public unsafe void AssertDescriptorsAndPayloads(byte[][] buffers)
        {
            var chunks = (HTTP_DATA_CHUNK*)DescriptorAddress;

            for (var i = 0; i < buffers.Length; i++)
            {
                Assert.Equal(HTTP_DATA_CHUNK_TYPE.HttpDataChunkFromMemory, chunks[i].DataChunkType);
                Assert.Equal((uint)buffers[i].Length, chunks[i].Anonymous.FromMemory.BufferLength);

                var payload = (byte*)chunks[i].Anonymous.FromMemory.pBuffer;
                Assert.NotEqual(IntPtr.Zero, (IntPtr)payload);

                // Check the entire pinned payload, not only its boundary bytes, so
                // descriptor corruption or an unexpected pointer cannot pass unnoticed.
                for (var j = 0; j < buffers[i].Length; j++)
                {
                    Assert.Equal(buffers[i][j], payload[j]);
                }
            }
        }
    }

    private sealed class BlockingResourceOperation : AsyncIOOperation
    {
        public TaskCompletionSource ResourceReleaseStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource AllowResourceRelease { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override bool InvokeOperation(out int hr, out int bytes)
        {
            throw new NotSupportedException();
        }

        public override void FreeOperationResources(int hr, int bytes)
        {
            ResourceReleaseStarted.TrySetResult();
            AllowResourceRelease.Task.GetAwaiter().GetResult();
        }
    }
}
