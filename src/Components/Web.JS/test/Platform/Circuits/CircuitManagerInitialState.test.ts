// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { expect, test, describe, beforeEach, afterEach } from '@jest/globals';
import { CircuitManager } from '../../../src/Platform/Circuits/CircuitManager';
import { resolveOptions } from '../../../src/Platform/Circuits/CircuitStartOptions';
import { JSEventRegistry } from '../../../src/Services/JSEventRegistry';

interface InternalConnection {
  _connection: { send(methodName: string, ...args: unknown[]): Promise<void> };
}

// The persisted state values are base64 strings, the only form the state comment accepts.
const bootState = 'Ym9vdA==';
const documentState = 'ZG9jdW1lbnQ=';
const batchState = 'YmF0Y2g=';

function addStateComment(state: string) {
  document.body.appendChild(document.createComment(`Blazor-Server-Component-State:${state}`));
}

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

  afterEach(() => {
    document.body.innerHTML = '';
  });

  test('sends the state read when the circuit was created when the document holds none', () => {
    circuit.updateRootComponents('ops', '');

    expect(sent).toEqual([['UpdateRootComponents', 'ops', bootState]]);
  });

  test('sends the state the document holds now and consumes it', () => {
    // An enhanced navigation or form post that completed before the circuit connected
    // replaced the state the circuit was created with.
    addStateComment(documentState);

    circuit.updateRootComponents('ops', '');

    expect(sent).toEqual([['UpdateRootComponents', 'ops', documentState]]);
    expect(document.body.childNodes.length).toBe(0);
  });

  test('prefers the state discovered for the batch', () => {
    addStateComment(documentState);

    circuit.updateRootComponents('ops', batchState);

    expect(sent).toEqual([['UpdateRootComponents', 'ops', batchState]]);
  });

  test('later updates send the state discovered for their batch', () => {
    circuit.updateRootComponents('first', '');
    addStateComment(documentState);
    circuit.updateRootComponents('second', batchState);
    circuit.updateRootComponents('third', '');

    expect(sent).toEqual([
      ['UpdateRootComponents', 'first', bootState],
      ['UpdateRootComponents', 'second', batchState],
      ['UpdateRootComponents', 'third', ''],
    ]);
  });
});
