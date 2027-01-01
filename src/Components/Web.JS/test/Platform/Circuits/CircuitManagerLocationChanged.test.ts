// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { afterEach, beforeEach, describe, expect, jest, test } from '@jest/globals';
import { HubConnection, HubConnectionBuilder } from '@microsoft/signalr';
import { CircuitManager } from '../../../src/Platform/Circuits/CircuitManager';
import { resolveOptions } from '../../../src/Platform/Circuits/CircuitStartOptions';
import { JSEventRegistry } from '../../../src/Services/JSEventRegistry';
import * as rendererInterop from '../../../src/Rendering/WebRendererInteropMethods';

describe('CircuitManager location change acknowledgements', () => {
  let circuit: CircuitManager;
  let send: ReturnType<typeof jest.fn<HubConnection['send']>>;
  let handlers: Map<string, Parameters<HubConnection['on']>[1]>;
  let onclose: Parameters<HubConnection['onclose']>[0];

  beforeEach(async () => {
    jest.spyOn(rendererInterop, 'detachWebRendererInterop').mockReturnValue({} as never);
    handlers = new Map();
    send = jest.fn<HubConnection['send']>().mockResolvedValue();
    const connection = {
      on: (name: string, handler: Parameters<HubConnection['on']>[1]) => handlers.set(name, handler),
      onclose: (handler: typeof onclose) => { onclose = handler; },
      send,
      start: () => Promise.resolve(),
    } as unknown as HubConnection;
    jest.spyOn(HubConnectionBuilder.prototype, 'build').mockReturnValue(connection);
    circuit = new CircuitManager(
      {} as never, '', resolveOptions({
        reconnectionHandler: {
          onConnectionDown: () => { /* no-op */ },
          onConnectionUp: () => { /* no-op */ },
        },
      }), { log: () => { /* no-op */ } } as never, new JSEventRegistry());
    const internal = circuit as unknown as { startConnection(): Promise<HubConnection>; _connection: HubConnection };
    internal._connection = await internal.startConnection();
  });

  afterEach(() => {
    jest.restoreAllMocks();
  });

  test('ordinary notifications do not request an acknowledgement', async () => {
    await circuit.sendLocationChanged('/app/home', 'state', true);
    expect(send).toHaveBeenCalledWith('OnLocationChanged', '/app/home', 'state', true, -1);
  });

  test('waits for the matching server acknowledgement', async () => {
    let completed = false;
    const notification = circuit.sendLocationChanged('/app/login', 'state', true, new AbortController().signal)
      .then(() => { completed = true; });
    await Promise.resolve();
    expect(completed).toBe(false);
    expect(send).toHaveBeenCalledWith('OnLocationChanged', '/app/login', 'state', true, 0);

    handlers.get('JS.EndLocationChanged')!(99);
    await Promise.resolve();
    expect(completed).toBe(false);
    handlers.get('JS.EndLocationChanged')!(0);
    await notification;
    expect(completed).toBe(true);
  });

  test('aborting one wait does not delay a newer notification', async () => {
    const controller = new AbortController();
    const first = circuit.sendLocationChanged('/app/first', undefined, true, controller.signal);
    const aborted = expect(first).rejects.toMatchObject({ name: 'AbortError' });
    controller.abort();
    await aborted;

    const second = circuit.sendLocationChanged('/app/second', undefined, true, new AbortController().signal);
    handlers.get('JS.EndLocationChanged')!(0);
    handlers.get('JS.EndLocationChanged')!(1);
    await second;
  });

  test('connection closure rejects pending waits', async () => {
    const notification = circuit.sendLocationChanged('/app/login', undefined, true, new AbortController().signal);
    const disconnected = expect(notification).rejects.toThrow('circuit connection closed');
    onclose(new Error('Disconnected'));
    await disconnected;
  });

  test('a failed send rejects the wait', async () => {
    send.mockRejectedValueOnce(new Error('Send failed'));
    await expect(circuit.sendLocationChanged('/app/login', undefined, true, new AbortController().signal))
      .rejects.toThrow('Send failed');
  });
});
