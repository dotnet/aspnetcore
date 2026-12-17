// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { expect, test, describe, beforeEach } from '@jest/globals';
import { CircuitManager } from '../../../src/Platform/Circuits/CircuitManager';
import { resolveOptions } from '../../../src/Platform/Circuits/CircuitStartOptions';
import { JSEventRegistry } from '../../../src/Services/JSEventRegistry';

interface InternalConnection {
  _connection: { send(methodName: string, ...args: unknown[]): Promise<void> };
}

// The persisted state values are base64 strings, the form the runtime produces.
const bootState = 'Ym9vdA==';
const batchState = 'YmF0Y2g=';

describe('CircuitManager persisted state for the first root component update', () => {
  let circuit: CircuitManager;
  let sent: unknown[][];

  beforeEach(() => {
    const options = resolveOptions({});
    circuit = new CircuitManager({} as never, bootState, options, { log: () => { /* no-op */ } } as never, new JSEventRegistry());
    sent = [];
    // The connection is only used to send, so a recorder stands in for SignalR.
    (circuit as unknown as InternalConnection)._connection = {
      send: (methodName: string, ...args: unknown[]) => {
        sent.push([methodName, ...args]);
        return Promise.resolve();
      },
    };
  });

  test('prefers the state discovered for the batch', () => {
    circuit.updateRootComponents('ops', batchState);

    expect(sent).toEqual([['UpdateRootComponents', 'ops', batchState]]);
  });
});
