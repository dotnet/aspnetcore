// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { expect, test, describe, beforeEach, jest } from '@jest/globals';
import { CircuitManager } from '../../../src/Platform/Circuits/CircuitManager';
import { resolveOptions, CircuitStartOptions, CircuitHandler } from '../../../src/Platform/Circuits/CircuitStartOptions';
import { JSEventRegistry } from '../../../src/Services/JSEventRegistry';

interface InternalServerPause {
  handleServerInitiatedPause(): Promise<void>;
  pauseCircuit(externalSignal?: AbortSignal): Promise<boolean>;
  pause(remote?: boolean): Promise<boolean>;
  pauseCore?(remote?: boolean): Promise<boolean>;
}

describe('CircuitManager pause deferral', () => {
  let options: CircuitStartOptions;
  let circuit: CircuitManager;
  let internal: InternalServerPause;
  let order: string[];

  function onPausing(handler: CircuitHandler['onCircuitPausing']) {
    // Deferrals are the onCircuitPausing hooks of the registered circuit handlers.
    options.circuitHandlers.push({ onCircuitPausing: handler });
  }

  beforeEach(() => {
    // Pass a fresh circuitHandlers array so registrations don't leak across tests.
    options = resolveOptions({ circuitHandlers: [] });
    circuit = new CircuitManager({} as never, '', options, { log: () => { /* no-op */ } } as never, new JSEventRegistry());
    internal = circuit as unknown as InternalServerPause;
    order = [];
    // Stub both pause() (called by server-initiated pause) and pauseCore() (called by pauseCircuit)
    // to record ordering instead of touching SignalR. This ensures both code paths are tested.
    const stubPause = () => {
      order.push('pause');
      return Promise.resolve(true);
    };
    internal.pause = stubPause;
    internal.pauseCore = stubPause;
  });

  test('awaits a registered pause deferral to completion before pausing', async () => {
    let deferCompleted = false;
    onPausing(async () => {
      order.push('defer-start');
      await Promise.resolve();
      deferCompleted = true;
      order.push('defer-end');
    });

    await internal.handleServerInitiatedPause();

    expect(deferCompleted).toBe(true);
    expect(order).toEqual([
      'defer-start',
      'defer-end',
      'pause',
    ]);
  });

  test('still pauses when no pause deferral is registered', async () => {
    await internal.handleServerInitiatedPause();

    expect(order).toEqual(['pause']);
  });

  test('server-initiated pause fires every registered deferral before pausing', async () => {
    onPausing(() => { order.push('a'); });
    onPausing(() => { order.push('b'); });

    await internal.handleServerInitiatedPause();

    expect(order).toContain('a');
    expect(order).toContain('b');
    expect(order[order.length - 1]).toBe('pause');
  });

  test('client/auto pause fires every registered deferral before pausing', async () => {
    onPausing(() => { order.push('a'); });
    onPausing(() => { order.push('b'); });

    await internal.pauseCircuit();

    expect(order).toContain('a');
    expect(order).toContain('b');
    expect(order[order.length - 1]).toBe('pause');
  });

  test('forwards external cancellation to deferrals and removes the forwarding listener', async () => {
    const controller = new AbortController();
    const addAbortListener = jest.spyOn(controller.signal, 'addEventListener');
    const removeAbortListener = jest.spyOn(controller.signal, 'removeEventListener');
    let deferralSignal!: AbortSignal;
    let finishDeferral!: () => void;
    const deferral = new Promise<void>((resolve) => {
      finishDeferral = resolve;
    });

    onPausing((signal) => {
      deferralSignal = signal;
      signal.addEventListener('abort', finishDeferral, { once: true });
      return deferral;
    });

    const pausePromise = internal.pauseCircuit(controller.signal);
    controller.abort('caller cancelled');

    await expect(pausePromise).resolves.toBe(false);
    expect(deferralSignal).not.toBe(controller.signal);
    expect(deferralSignal.aborted).toBe(true);
    expect(addAbortListener).toHaveBeenCalledTimes(1);
    expect(removeAbortListener).toHaveBeenCalledTimes(1);
    expect(removeAbortListener).toHaveBeenCalledWith('abort', addAbortListener.mock.calls[0][1]);
    expect(order).not.toContain('pause');
  });

  test('passes an already-aborted internal signal without registering a forwarding listener', async () => {
    const controller = new AbortController();
    controller.abort('caller cancelled');
    const addAbortListener = jest.spyOn(controller.signal, 'addEventListener');
    let deferralSignal!: AbortSignal;

    onPausing((signal) => {
      deferralSignal = signal;
    });

    await expect(internal.pauseCircuit(controller.signal)).resolves.toBe(false);

    expect(deferralSignal.aborted).toBe(true);
    expect(addAbortListener).not.toHaveBeenCalled();
    expect(order).not.toContain('pause');
  });

  test('removes the forwarding listener when deferrals finish without caller cancellation', async () => {
    const controller = new AbortController();
    const addAbortListener = jest.spyOn(controller.signal, 'addEventListener');
    const removeAbortListener = jest.spyOn(controller.signal, 'removeEventListener');
    onPausing(() => Promise.resolve());

    await expect(internal.pauseCircuit(controller.signal)).resolves.toBe(true);

    expect(controller.signal.aborted).toBe(false);
    expect(addAbortListener).toHaveBeenCalledTimes(1);
    expect(removeAbortListener).toHaveBeenCalledTimes(1);
    expect(removeAbortListener).toHaveBeenCalledWith('abort', addAbortListener.mock.calls[0][1]);
  });
});
