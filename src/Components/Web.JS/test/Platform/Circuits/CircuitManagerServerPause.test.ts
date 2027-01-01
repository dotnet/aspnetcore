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
  startPause(remote?: boolean): Promise<boolean>;
  reconnect(): Promise<boolean>;
  resume(): Promise<boolean>;
}

describe('CircuitManager pause deferral', () => {
  let options: CircuitStartOptions;
  let circuit: CircuitManager;
  let internal: InternalServerPause;
  let order: string[];
  let originalPauseCore: InternalServerPause['pauseCore'];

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
    originalPauseCore = internal.pauseCore;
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

  test('allows reconnect and resume from a pending pause deferral', async () => {
    const manager = circuit as unknown as {
      _circuitId: string;
      _connection: { state: string };
      _circuitAttached: boolean;
    };
    manager._circuitId = 'test-circuit-id';
    manager._connection = { state: 'Connected' };
    manager._circuitAttached = true;

    const externalController = new AbortController();
    let recoveryPromise!: Promise<[boolean, boolean]>;
    let recoveryCompleted = false;

    onPausing(async (signal) => {
      await Promise.resolve();
      recoveryPromise = Promise.all([internal.reconnect(), internal.resume()]);
      recoveryPromise.then(() => { recoveryCompleted = true; });

      const deferralAborted = new Promise<void>((resolve) => {
        signal.addEventListener('abort', () => resolve(), { once: true });
      });
      await Promise.race([recoveryPromise.then(() => undefined), deferralAborted]);
    });

    const pausePromise = internal.pauseCircuit(externalController.signal);
    await new Promise<void>((resolve) => setTimeout(resolve, 0));
    const recoveredBeforeCleanup = recoveryCompleted;

    if (!recoveredBeforeCleanup) {
      externalController.abort('test cleanup');
    }

    await expect(pausePromise).resolves.toBe(false);
    const recoveryResults = await recoveryPromise;

    expect(recoveredBeforeCleanup).toBe(true);
    expect(recoveryResults).toEqual([true, false]);
    expect(externalController.signal.aborted).toBe(false);
    expect(order).not.toContain('pause');
  });

  test('recovery releases a superseded pause deferral without letting it pause later', async () => {
    const manager = circuit as unknown as {
      _circuitId: string;
      _connection: {
        state: string;
        invoke: (method: string) => Promise<unknown>;
      };
      _pausingState: { transitionTo(value: boolean): void };
    };
    manager._circuitId = 'test-circuit-id';
    manager._connection = {
      state: 'Connected',
      invoke: (method) => Promise.resolve(method === 'ResumeCircuit' ? 'replacement-circuit-id' : null),
    };
    manager._pausingState.transitionTo(true);
    options.reconnectionHandler = {
      onConnectionDown: () => { },
      onConnectionUp: () => { },
    };

    let finishSupersededDeferral!: () => void;
    const supersededDeferral = new Promise<void>((resolve) => {
      finishSupersededDeferral = resolve;
    });
    let deferralCount = 0;
    onPausing(() => {
      deferralCount++;
      return deferralCount === 1 ? supersededDeferral : Promise.resolve();
    });

    let pauseCoreCalls = 0;
    internal.pauseCore = () => {
      pauseCoreCalls++;
      return Promise.resolve(true);
    };

    const supersededPause = internal.pauseCircuit();
    expect(deferralCount).toBe(1);

    try {
      await expect(internal.resume()).resolves.toBe(true);

      const nextPause = internal.pauseCircuit();
      expect(deferralCount).toBe(2);
      await expect(nextPause).resolves.toBe(true);
      expect(pauseCoreCalls).toBe(1);
    } finally {
      finishSupersededDeferral();
    }

    await expect(supersededPause).resolves.toBe(false);
    expect(pauseCoreCalls).toBe(1);
  });

  test('resume waits for disconnect started by a reentrant pause callback', async () => {
    const manager = circuit as unknown as {
      _circuitId: string;
      _connection: {
        state: string;
        invoke: (method: string) => Promise<unknown>;
        stop: () => Promise<void>;
      };
      startConnection: () => Promise<{
        state: string;
        invoke: (method: string) => Promise<unknown>;
      }>;
    };
    manager._circuitId = 'test-circuit-id';

    let releaseDisconnect!: () => void;
    const disconnectGate = new Promise<void>((resolve) => {
      releaseDisconnect = resolve;
    });
    let signalDisconnectStarted!: () => void;
    const disconnectStarted = new Promise<void>((resolve) => {
      signalDisconnectStarted = resolve;
    });
    const callOrder: string[] = [];
    manager._connection = {
      state: 'Connected',
      invoke: (method) => {
        callOrder.push(method);
        return Promise.resolve(method === 'PauseCircuit' ? true : 'replacement-circuit-id');
      },
      stop: async () => {
        callOrder.push('disconnect-started');
        signalDisconnectStarted();
        await disconnectGate;
        manager._connection.state = 'Disconnected';
        callOrder.push('disconnect-completed');
      },
    };
    manager.startConnection = () => Promise.resolve({
      state: 'Connected',
      invoke: (method) => {
        callOrder.push(method);
        return Promise.resolve('replacement-circuit-id');
      },
    });

    let resumePromise!: Promise<boolean>;
    options.reconnectionHandler = {
      onConnectionDown: () => {
        callOrder.push('connection-down');
        resumePromise = internal.resume();
      },
      onConnectionUp: () => { },
    };

    internal.pauseCore = originalPauseCore;
    const pausePromise = internal.startPause();
    await disconnectStarted;

    try {
      expect(callOrder).not.toContain('ResumeCircuit');
    } finally {
      releaseDisconnect();
    }

    await expect(pausePromise).resolves.toBe(true);
    await expect(resumePromise).resolves.toBe(true);
    expect(callOrder.indexOf('disconnect-completed')).toBeLessThan(callOrder.indexOf('ResumeCircuit'));
  });

  test('reconnect waits for a client core pause while a server deferral is pending', async () => {
    let pauseInvocationStarted!: () => void;
    const pauseInvocationStartedPromise = new Promise<void>((resolve) => {
      pauseInvocationStarted = resolve;
    });
    let completePauseInvocation!: (paused: boolean) => void;
    const pauseInvocation = new Promise<boolean>((resolve) => {
      completePauseInvocation = resolve;
    });
    let serverDeferralStarted!: () => void;
    const serverDeferralStartedPromise = new Promise<void>((resolve) => {
      serverDeferralStarted = resolve;
    });
    let deferralCount = 0;
    onPausing((signal) => {
      deferralCount++;
      if (deferralCount === 1) {
        return Promise.resolve();
      }

      serverDeferralStarted();
      return new Promise<void>((resolve) => {
        signal.addEventListener('abort', () => resolve(), { once: true });
      });
    });

    const manager = circuit as unknown as {
      _circuitId: string;
      _connection: {
        state: string;
        invoke: () => Promise<boolean>;
        stop: () => Promise<void>;
      };
      _circuitAttached: boolean;
      reconnectInternal: () => Promise<boolean>;
    };
    manager._circuitId = 'test-circuit-id';
    manager._circuitAttached = true;
    manager.reconnectInternal = () => Promise.resolve(true);
    manager._connection = {
      state: 'Connected',
      invoke: () => {
        pauseInvocationStarted();
        return pauseInvocation;
      },
      stop: () => {
        manager._connection.state = 'Disconnected';
        return Promise.resolve();
      },
    };
    internal.pauseCore = originalPauseCore;

    const clientPause = internal.pauseCircuit();
    await pauseInvocationStartedPromise;
    const serverPause = internal.handleServerInitiatedPause();
    await serverDeferralStartedPromise;

    let reconnectCompleted = false;
    const reconnect = internal.reconnect().then((result) => {
      reconnectCompleted = true;
      return result;
    });
    const reconnectOutcome = await Promise.race([
      reconnect.then(() => 'completed', () => 'completed'),
      new Promise<string>((resolve) => setTimeout(() => resolve('pending'), 0)),
    ]);
    expect(reconnectOutcome).toBe('pending');
    expect(reconnectCompleted).toBe(false);

    completePauseInvocation(true);

    await expect(clientPause).resolves.toBe(true);
    await expect(serverPause).resolves.toBeUndefined();
    await expect(reconnect).resolves.toBe(true);
  });

  test('a superseded client deferral does not pause after the server deferral', async () => {
    let finishClientDeferral!: () => void;
    let finishServerDeferral!: () => void;
    let signalClientDeferralStarted!: () => void;
    let signalServerDeferralStarted!: () => void;
    const clientDeferralStarted = new Promise<void>((resolve) => {
      signalClientDeferralStarted = resolve;
    });
    const serverDeferralStarted = new Promise<void>((resolve) => {
      signalServerDeferralStarted = resolve;
    });
    const clientDeferral = new Promise<void>((resolve) => {
      finishClientDeferral = resolve;
    });
    const serverDeferral = new Promise<void>((resolve) => {
      finishServerDeferral = resolve;
    });
    let deferralCount = 0;

    onPausing(() => {
      deferralCount++;
      if (deferralCount === 1) {
        signalClientDeferralStarted();
        return clientDeferral;
      }

      signalServerDeferralStarted();
      return serverDeferral;
    });

    internal.pause = () => {
      order.push('server-pause');
      return Promise.resolve(true);
    };
    internal.pauseCore = (remote) => {
      order.push(remote ? 'server-pause' : 'client-pause');
      return Promise.resolve(true);
    };

    const externalController = new AbortController();
    const clientPause = internal.pauseCircuit(externalController.signal);
    await clientDeferralStarted;

    const serverPause = internal.handleServerInitiatedPause();
    await serverDeferralStarted;
    finishServerDeferral();
    await serverPause;

    finishClientDeferral();
    await expect(clientPause).resolves.toBe(false);

    expect(externalController.signal.aborted).toBe(false);
    expect(order).toEqual(['server-pause']);
  });

  test('server recovery clears the promise for a superseded client deferral', async () => {
    const manager = circuit as unknown as {
      _circuitId: string;
      _connection: { state: string };
      _circuitAttached: boolean;
    };
    manager._circuitId = 'test-circuit-id';
    manager._connection = { state: 'Connected' };
    manager._circuitAttached = true;

    let finishClientDeferral!: () => void;
    let signalServerDeferralStarted!: () => void;
    const serverDeferralStarted = new Promise<void>((resolve) => {
      signalServerDeferralStarted = resolve;
    });
    let deferralCount = 0;
    onPausing((signal) => {
      deferralCount++;
      if (deferralCount === 1) {
        return new Promise<void>((resolve) => {
          finishClientDeferral = resolve;
        });
      }
      if (deferralCount === 2) {
        signalServerDeferralStarted();
        return new Promise<void>((resolve) => {
          signal.addEventListener('abort', () => resolve(), { once: true });
        });
      }
      return Promise.resolve();
    });

    const clientPause = internal.pauseCircuit();
    const serverPause = internal.handleServerInitiatedPause();
    await serverDeferralStarted;

    try {
      await expect(internal.reconnect()).resolves.toBe(true);
      await serverPause;

      const nextPause = internal.pauseCircuit();
      expect(deferralCount).toBe(3);
      await expect(nextPause).resolves.toBe(true);
    } finally {
      finishClientDeferral();
    }

    await expect(clientPause).resolves.toBe(false);
  });
});
