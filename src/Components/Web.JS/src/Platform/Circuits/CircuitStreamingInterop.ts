// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { HubConnection } from '@microsoft/signalr';
import { getNextChunk } from '../../StreamingInterop';

const enum RemoteJSDataStreamResult {
  StreamDisposed,
  ChunkAccepted,
  StreamPaused,
}

interface StreamFlowControl {
  cancelled: boolean;
  resumePending: boolean;
  resume?: (shouldContinue: boolean) => void;
}

const streamFlowControls = new Map<number, StreamFlowControl>();

export function resumeJSDataStream(streamId: number): void {
  const flowControl = streamFlowControls.get(streamId);
  if (!flowControl) {
    return;
  }

  if (flowControl.resume) {
    const resume = flowControl.resume;
    flowControl.resume = undefined;
    resume(true);
  } else {
    flowControl.resumePending = true;
  }
}

export function cancelJSDataStreams(): void {
  for (const flowControl of streamFlowControls.values()) {
    flowControl.cancelled = true;
    flowControl.resume?.(false);
  }

  streamFlowControls.clear();
}

export function sendJSDataStream(connection: HubConnection, data: ArrayBufferView | Blob, streamId: number, chunkSize: number, onComplete?: () => void): void {
  const flowControl: StreamFlowControl = {
    cancelled: false,
    resumePending: false,
  };
  streamFlowControls.set(streamId, flowControl);

  // Run the rest in the background, without delaying the completion of the call to sendJSDataStream
  // otherwise we'll deadlock (.NET can't begin reading until this completes, but it won't complete
  // because nobody's reading the pipe)
  setTimeout(async () => {
    // Acknowledgements must stay frequent enough for navigation and other hub events to interleave.
    // The previous sender estimated its next window from elapsed acknowledgement time against this bound.
    const maxMillisecondsBetweenAcks = 500;
    const maxChunksInFlight = 100;
    let chunksInFlight = 5;
    let lastAcknowledgementTime = Date.now();
    try {
      const byteLength = data instanceof Blob ? data.size : data.byteLength;
      let position = 0;
      let chunkId = 0;

      while (position < byteLength) {
        const chunks: {
          data: Awaited<ReturnType<typeof getNextChunk>>;
          size: number;
          id: number;
        }[] = [];
        let batchPosition = position;
        for (let i = 0; i < chunksInFlight && batchPosition < byteLength; i++) {
          if (flowControl.cancelled) {
            return;
          }

          const nextChunkSize = Math.min(chunkSize, byteLength - batchPosition);
          chunks.push({
            data: await getNextChunk(data, batchPosition, nextChunkSize),
            size: nextChunkSize,
            id: chunkId + i,
          });
          batchPosition += nextChunkSize;
        }

        if (flowControl.cancelled) {
          return;
        }

        const results = await Promise.all(chunks.map(chunk =>
          connection.invoke<RemoteJSDataStreamResult>('ReceiveJSDataChunk', streamId, chunk.id, chunk.data, null)));

        let acceptedChunks = 0;
        for (const result of results) {
          if (result === RemoteJSDataStreamResult.StreamDisposed) {
            return;
          }

          if (result === RemoteJSDataStreamResult.StreamPaused) {
            break;
          }

          if (result !== RemoteJSDataStreamResult.ChunkAccepted) {
            throw new Error(`Invalid stream response: ${result}`);
          }

          acceptedChunks++;
        }

        for (let i = acceptedChunks; i < results.length; i++) {
          if (results[i] !== RemoteJSDataStreamResult.StreamPaused) {
            throw new Error(`Invalid stream response after backpressure: ${results[i]}`);
          }
        }

        for (let i = 0; i < acceptedChunks; i++) {
          position += chunks[i].size;
          chunkId++;
        }

        if (acceptedChunks < chunks.length) {
          chunksInFlight = Math.max(1, Math.floor(chunksInFlight / 2));
          if (!await waitForResume(flowControl)) {
            return;
          }
          continue;
        }

        // Retain the previous sender's estimate: one chunk per acknowledgement interval, targeting
        // an acknowledgement about every 500ms. A slow interval therefore shrinks the next window
        // instead of letting accepted chunks grow it toward the maximum.
        const acknowledgementTime = Date.now();
        const elapsedMilliseconds = Math.max(1, acknowledgementTime - lastAcknowledgementTime);
        lastAcknowledgementTime = acknowledgementTime;
        chunksInFlight = Math.min(
          maxChunksInFlight,
          Math.max(1, Math.round(maxMillisecondsBetweenAcks / elapsedMilliseconds)),
        );
      }
    } catch (error) {
      await connection.send('ReceiveJSDataChunk', streamId, -1, null, (error as Error).toString());
    } finally {
      if (streamFlowControls.get(streamId) === flowControl) {
        streamFlowControls.delete(streamId);
      }
      onComplete?.();
    }
  }, 0);
}

function waitForResume(flowControl: StreamFlowControl): Promise<boolean> {
  if (flowControl.cancelled) {
    return Promise.resolve(false);
  }

  if (flowControl.resumePending) {
    flowControl.resumePending = false;
    return Promise.resolve(true);
  }

  return new Promise(resolve => {
    flowControl.resume = resolve;
  });
}
