// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Win32.Networking.HttpServer;

namespace Microsoft.AspNetCore.Server.IIS.Core.IO;

internal abstract class AsyncWriteOperationBase : AsyncIOOperation
{
    private const int MaxCachedChunkCount = 128;

    private NativeSafeHandle? _requestHandler;
    private ReadOnlySequence<byte> _buffer;
    private MemoryHandle[]? _handles;
    private int _handleCount;
    private HTTP_DATA_CHUNK[]? _dataChunks;
    private GCHandle _dataChunksPin;

    internal bool IsDataChunksPinned => _dataChunksPin.IsAllocated;
    internal int ActivePayloadPinCount => _handleCount;

    public void Initialize(NativeSafeHandle requestHandler, ReadOnlySequence<byte> buffer)
    {
        _requestHandler = requestHandler;
        _buffer = buffer;
    }

    protected override unsafe bool InvokeOperation(out int hr, out int bytes)
    {
        Debug.Assert(_requestHandler != null, "Must initialize first.");

        if (_buffer.Length > int.MaxValue)
        {
            throw new InvalidOperationException($"Writes larger then {int.MaxValue} are not supported.");
        }

        bool completionExpected;
        var chunkCount = GetChunkCount();

        var bufferLength = (int)_buffer.Length;

        // IIS may retain the descriptors until an asynchronous write completes.
        // Keep the array rooted and pinned until FreeOperationResources is called.
        if (_dataChunks == null || _dataChunks.Length < chunkCount)
        {
            _dataChunks = new HTTP_DATA_CHUNK[chunkCount];
        }

        Debug.Assert(!_dataChunksPin.IsAllocated, "Previous descriptor pin was not released.");
        _dataChunksPin = GCHandle.Alloc(_dataChunks, GCHandleType.Pinned);
        try
        {
            var pDataChunks = (HTTP_DATA_CHUNK*)_dataChunksPin.AddrOfPinnedObject();
            hr = WriteSequence(_requestHandler, chunkCount, _buffer, pDataChunks, out completionExpected);
        }
        catch (Exception writeException)
        {
            try
            {
                FreeOperationResources(0, 0);
            }
            catch (Exception cleanupException)
            {
                throw new AggregateException("The IIS write failed and its resources could not be fully released.", writeException, cleanupException);
            }

            throw;
        }

        bytes = bufferLength;
        return !completionExpected;
    }

    public override void FreeOperationResources(int hr, int bytes)
    {
        List<Exception>? cleanupExceptions = null;

        // Always attempt to release payload pins, even if releasing the descriptor
        // pin unexpectedly fails. A cleanup failure must not strand the other handles.
        if (_dataChunksPin.IsAllocated)
        {
            try
            {
                _dataChunksPin.Free();
            }
            catch (Exception exception)
            {
                (cleanupExceptions ??= new List<Exception>()).Add(exception);
            }
        }

        if (_handles != null)
        {
            for (var i = 0; i < _handleCount; i++)
            {
                try
                {
                    _handles[i].Dispose();
                }
                catch (Exception exception)
                {
                    (cleanupExceptions ??= new List<Exception>()).Add(exception);
                }
                finally
                {
                    _handles[i] = default;
                }
            }

            _handleCount = 0;
        }

        if (cleanupExceptions != null)
        {
            throw new AggregateException("One or more response write resources could not be released.", cleanupExceptions);
        }
    }

    protected override void ResetOperation()
    {
        base.ResetOperation();

        Debug.Assert(!_dataChunksPin.IsAllocated, "Descriptor pin must be released before reset.");
        Debug.Assert(_handleCount == 0, "Payload pins must be released before reset.");

        _requestHandler = default;
        _buffer = default;

        if (_dataChunks?.Length > MaxCachedChunkCount)
        {
            _dataChunks = null;
        }

        if (_handles?.Length > MaxCachedChunkCount)
        {
            _handles = null;
        }
    }

    private int GetChunkCount()
    {
        if (_buffer.IsSingleSegment)
        {
            return 1;
        }

        var count = 0;

        foreach (var _ in _buffer)
        {
            count++;
        }

        return count;
    }

    private unsafe int WriteSequence(NativeSafeHandle requestHandler, int nChunks, ReadOnlySequence<byte> buffer, HTTP_DATA_CHUNK* pDataChunks, out bool fCompletionExpected)
    {
        var currentChunk = 0;

        if (_handles == null || _handles.Length < nChunks)
        {
            _handles = new MemoryHandle[nChunks];
        }

        foreach (var readOnlyMemory in buffer)
        {
            ref var handle = ref _handles[currentChunk];
            ref var chunk = ref pDataChunks[currentChunk];
            handle = readOnlyMemory.Pin();
            _handleCount = currentChunk + 1;

            chunk.DataChunkType = HTTP_DATA_CHUNK_TYPE.HttpDataChunkFromMemory;
            chunk.Anonymous.FromMemory.BufferLength = (uint)readOnlyMemory.Length;
            chunk.Anonymous.FromMemory.pBuffer = handle.Pointer;

            currentChunk++;
        }

        if (currentChunk == 0)
        {
            // ReadOnlySequence<byte>.Empty is single-segment but enumerates no memories.
            // Initialize its one zero-length descriptor instead of reusing stale data.
            Debug.Assert(nChunks == 1);
            pDataChunks[0].DataChunkType = HTTP_DATA_CHUNK_TYPE.HttpDataChunkFromMemory;
            pDataChunks[0].Anonymous.FromMemory.BufferLength = 0;
            pDataChunks[0].Anonymous.FromMemory.pBuffer = null;
        }

        return WriteChunks(requestHandler, nChunks, pDataChunks, out fCompletionExpected);
    }

    protected abstract unsafe int WriteChunks(NativeSafeHandle requestHandler, int chunkCount, HTTP_DATA_CHUNK* dataChunks, out bool completionExpected);
}
