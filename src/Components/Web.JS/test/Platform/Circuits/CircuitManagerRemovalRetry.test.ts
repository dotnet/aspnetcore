// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { afterEach, expect, jest, test } from '@jest/globals';
import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { Blazor } from '../../../src/GlobalExports';
import { CircuitManager } from '../../../src/Platform/Circuits/CircuitManager';
import { resolveOptions } from '../../../src/Platform/Circuits/CircuitStartOptions';
import { ConsoleLogger } from '../../../src/Platform/Logging/Loggers';
import { JSEventRegistry } from '../../../src/Services/JSEventRegistry';
import type { RootComponentOperationBatch } from '../../../src/Services/WebRootComponentManager';

afterEach(() => {
  jest.restoreAllMocks();
});

function createConnection(circuitResult: string | boolean, retries: RootComponentOperationBatch[]) {
  const handlers = new Map<string, (id: number) => void | Promise<void>>();
  const connection = {
    state: HubConnectionState.Disconnected,
    on: (method: string, handler: (id: number) => void | Promise<void>) => handlers.set(method, handler),
    onclose: jest.fn(),
    start: async () => { connection.state = HubConnectionState.Connected; },
    stop: async () => { connection.state = HubConnectionState.Disconnected; },
    invoke: async () => circuitResult,
    send: (method: string, payload: string) => {
      if (method === 'RetryRootComponentRemovals') {
        const batch: RootComponentOperationBatch = JSON.parse(payload);
        retries.push(batch);
        void handlers.get('JS.EndUpdateRootComponents')!(batch.batchId);
      }
      return Promise.resolve();
    },
  };
  return { connection: connection as unknown as HubConnection, handlers };
}

test('reconnect retries only removals without disposal confirmation when batch acknowledgements are lost', async () => {
  const retries: RootComponentOperationBatch[] = [];
  const first = createConnection('circuit', retries);
  const second = createConnection(true, retries);
  jest.spyOn(HubConnectionBuilder.prototype, 'build')
    .mockReturnValueOnce(first.connection)
    .mockReturnValueOnce(second.connection);
  const circuit = new CircuitManager(
    { initialComponents: [], resolveRootComponent: () => { throw new Error('Unexpected root lookup.'); } },
    '',
    resolveOptions({ reconnectionHandler: { onConnectionDown: jest.fn(), onConnectionUp: jest.fn() } }),
    new ConsoleLogger(LogLevel.None),
    new JSEventRegistry());
  const originalEndDispose = Blazor._internal.endDisposeRootComponent;
  Blazor._internal.endDisposeRootComponent = jest.fn();

  try {
    expect(await circuit.start()).toBe(true);
    circuit.updateRootComponents({ batchId: 1, operations: [{ type: 'remove', ssrComponentId: 10 }] }, '');
    circuit.updateRootComponents({
      batchId: 2,
      operations: [{ type: 'remove', ssrComponentId: 20 }, { type: 'remove', ssrComponentId: 21 }],
    }, '');

    const dispose = first.handlers.get('JS.EndDisposeRootComponent')!;
    await dispose(10);
    await dispose(20);
    await dispose(20);
    await circuit.disconnect();
    expect(await circuit.reconnect()).toBe(true);

    expect(retries).toEqual([{ batchId: 2, operations: [{ type: 'remove', ssrComponentId: 21 }] }]);
  } finally {
    Blazor._internal.endDisposeRootComponent = originalEndDispose;
  }
});
