// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { expect, test, describe, beforeEach, afterEach } from '@jest/globals';
import {
  attachWebRendererInterop,
  detachWebRendererInterop,
  isRendererAttached,
} from '../src/Rendering/WebRendererInteropMethods';
import { WebRendererId } from '../src/Rendering/WebRendererId';

function createMockInteropMethods(label?: string): any {
  return {
    _label: label || 'mock',
    invokeMethodAsync: () => Promise.resolve(),
    dispose: () => { },
    serializeAsArg: () => ({ __dotNetObject: 1 }),
  };
}

function createTransitionState(initial: boolean) {
  let current = initial;
  let inProgress = false;
  let resolveFn: ((value: boolean) => void) | undefined;
  let rejectFn: ((reason?: unknown) => void) | undefined;
  let promise = Promise.resolve(initial);
  return {
    isInprogress: () => inProgress,
    lastValue: () => current,
    currentProgress: () => promise,
    reset: () => {
      inProgress = true;
      promise = new Promise<boolean>((resolve, reject) => {
        resolveFn = resolve;
        rejectFn = reject;
      });
    },
    complete: (value: boolean) => {
      current = value;
      inProgress = false;
      resolveFn?.(value);
    },
    fail: (reason?: unknown) => {
      inProgress = false;
      rejectFn?.(reason);
    },
    transitionTo: (value: boolean) => {
      current = value;
    },
  };
}

describe('Issue #64738 - reconnect then resume double registration', () => {
  beforeEach(() => {
    if (isRendererAttached(WebRendererId.Server)) {
      detachWebRendererInterop(WebRendererId.Server);
    }
  });

  afterEach(() => {
    if (isRendererAttached(WebRendererId.Server)) {
      detachWebRendererInterop(WebRendererId.Server);
    }
  });

  test('CircuitManager.reconnect detaches interop when ConnectCircuit fails, allowing resume to register new renderer', async () => {
    // 1. Server creates initial RemoteRenderer → registers interop for renderer 1
    const initialMethods = createMockInteropMethods('initial-circuit');
    attachWebRendererInterop(WebRendererId.Server, initialMethods);

    // 2. Connection drops → onclose detaches and saves interop methods
    const savedMethods = detachWebRendererInterop(WebRendererId.Server);

    // 3–4. CircuitManager.reconnect() runs: re-attaches saved methods,
    //       then ConnectCircuit returns false. With the fix, reconnect()
    //       detaches interop before returning false.
    const { CircuitManager } = await import('../src/Platform/Circuits/CircuitManager');
    const manager: any = Object.create(CircuitManager.prototype);
    manager._circuitId = 'test-circuit-id';
    manager._interopMethodsForReconnection = savedMethods;
    manager._logger = { log: () => { } };
    manager._pausingState = createTransitionState(false);
    manager._resumingState = createTransitionState(false);
    manager._disconnectingState = createTransitionState(false);
    manager._connection = { state: 'Disconnected' };
    manager.startConnection = () => Promise.resolve({
      state: 'Connected',
      invoke: (method: string) => {
        if (method === 'ConnectCircuit') {
          return Promise.resolve(false); // Server rejects — circuit expired
        }
        return Promise.resolve(null);
      },
    });

    const result = await manager.reconnect();
    expect(result).toBe(false);

    // After the fix, renderer 1 should be detached
    expect(isRendererAttached(WebRendererId.Server)).toBe(false);

    // 5–6. resume() fallback → server creates new RemoteRenderer whose
    //       constructor calls attachWebRendererInterop(1, newMethods)
    const newCircuitMethods = createMockInteropMethods('new-circuit-from-resume');
    attachWebRendererInterop(WebRendererId.Server, newCircuitMethods);

    // Must succeed — the new renderer registered without throwing
    expect(isRendererAttached(WebRendererId.Server)).toBe(true);
  });

  test('CircuitManager.reconnect does not throw when ConnectCircuit fails and renderer is not attached', async () => {
    // This covers the edge case where a custom reconnectionHandler calls
    // Blazor.reconnect() without a prior connection drop, so
    // _interopMethodsForReconnection is undefined and the renderer
    // was never attached on the JS side.
    const { CircuitManager } = await import('../src/Platform/Circuits/CircuitManager');
    const manager: any = Object.create(CircuitManager.prototype);
    manager._circuitId = 'test-circuit-id';
    manager._interopMethodsForReconnection = undefined; // no saved methods
    manager._logger = { log: () => { } };
    manager._pausingState = createTransitionState(false);
    manager._resumingState = createTransitionState(false);
    manager._disconnectingState = createTransitionState(false);
    manager._connection = { state: 'Disconnected' };
    manager.startConnection = () => Promise.resolve({
      state: 'Connected',
      invoke: (method: string) => {
        if (method === 'ConnectCircuit') {
          return Promise.resolve(false);
        }
        return Promise.resolve(null);
      },
    });

    expect(isRendererAttached(WebRendererId.Server)).toBe(false);

    // Must not throw — the guard skips detach when renderer isn't attached
    const result = await manager.reconnect();
    expect(result).toBe(false);
    expect(isRendererAttached(WebRendererId.Server)).toBe(false);

  });
  test('Concurrent resume() calls during gated ConnectCircuit wait for the same recovery result', async () => {
    const { CircuitManager } = await import('../src/Platform/Circuits/CircuitManager');
    const manager: any = Object.create(CircuitManager.prototype);


    manager._circuitId = 'test-circuit-id';
    manager._logger = { log: () => { } };
    manager._disconnectingState = createTransitionState(false);
    manager._pausingState = createTransitionState(true);
    manager._resumingState = createTransitionState(false);
    manager._pauseUnconfirmed = true;
    manager._options = {
      circuitHandlers: [],
      reconnectionHandler: { onConnectionUp: () => { } },
    };
    manager._componentManager = {};

    let resolveConnectCircuit!: (value: boolean) => void;
    const connectCircuitGate = new Promise<boolean>((resolve) => {
      resolveConnectCircuit = resolve;
    });
    let signalConnectCircuitStarted!: () => void;
    const connectCircuitStarted = new Promise<void>((resolve) => {
      signalConnectCircuitStarted = resolve;
    });
    let connectCircuitCalls = 0;
    let resumeCircuitCalls = 0;
    manager._connection = { state: 'Disconnected' };
    manager.startConnection = () => Promise.resolve({
      state: 'Connected',
      invoke: async (method: string) => {
        if (method === 'ConnectCircuit') {
          connectCircuitCalls++;
          signalConnectCircuitStarted();
          return await connectCircuitGate;
        }
        if (method === 'ResumeCircuit') {
          resumeCircuitCalls++;
          return 'new-circuit-id';
        }
        return null;
      },
    });

    // First resume() starts reconnect() and awaits gated ConnectCircuit.
    const firstResume = manager.resume();
    await connectCircuitStarted;

    // Second resume() enters while ConnectCircuit is still pending.
    // Even if _connection.state is now Connected, it must wait on _resumingState
    // rather than returning true from reconnect()'s transport-connected fast path.
    let secondResumeSettled = false;
    const secondResume: Promise<boolean> = manager.resume();
    secondResume.then(
      () => { secondResumeSettled = true; },
      () => { secondResumeSettled = true; },
    );

    expect(connectCircuitCalls).toBe(1);
    expect(resumeCircuitCalls).toBe(0);

    try {
      // Drain the promise continuations for an early return without releasing ConnectCircuit.
      await new Promise<void>((resolve) => setTimeout(resolve, 0));
      expect(secondResumeSettled).toBe(false);
    } finally {
      resolveConnectCircuit(true);
    }
    const [firstResult, secondResult] = await Promise.all([firstResume, secondResume]);

    expect(firstResult).toBe(true);
    expect(secondResult).toBe(true);
    expect(connectCircuitCalls).toBe(1);
    expect(resumeCircuitCalls).toBe(0);
  });

  test('resume succeeds without starting state-based recovery when a joined reconnect succeeds', async () => {
    const { CircuitManager } = await import('../src/Platform/Circuits/CircuitManager');
    const manager: any = Object.create(CircuitManager.prototype);

    manager._circuitId = 'test-circuit-id';
    manager._logger = { log: () => { } };
    manager._disconnectingState = createTransitionState(false);
    manager._pausingState = createTransitionState(true);
    manager._resumingState = createTransitionState(false);
    manager._pauseUnconfirmed = true;
    manager._options = {
      circuitHandlers: [],
      reconnectionHandler: { onConnectionUp: () => { } },
    };
    manager._componentManager = {};

    let resolveConnectCircuit!: (value: boolean) => void;
    const connectCircuitGate = new Promise<boolean>((resolve) => {
      resolveConnectCircuit = resolve;
    });
    let signalConnectCircuitStarted!: () => void;
    const connectCircuitStarted = new Promise<void>((resolve) => {
      signalConnectCircuitStarted = resolve;
    });
    let resumeCircuitCalls = 0;
    manager._connection = { state: 'Disconnected' };
    manager.startConnection = () => Promise.resolve({
      state: 'Connected',
      invoke: async (method: string) => {
        if (method === 'ConnectCircuit') {
          signalConnectCircuitStarted();
          return await connectCircuitGate;
        }
        if (method === 'ResumeCircuit') {
          resumeCircuitCalls++;
          return 'new-circuit-id';
        }
        return null;
      },
    });

    const reconnectPromise = manager.reconnect();
    await connectCircuitStarted;
    const resumePromise = manager.resume();

    resolveConnectCircuit(true);

    const [reconnectResult, resumeResult] = await Promise.all([reconnectPromise, resumePromise]);
    expect(reconnectResult).toBe(true);
    expect(resumeResult).toBe(true);
    expect(resumeCircuitCalls).toBe(0);
    expect(manager._circuitAttached).toBe(true);
    expect(manager._pauseUnconfirmed).toBe(false);
    expect(manager._resumingState.lastValue()).toBe(true);
  });

  test('resume propagates a joined reconnect failure and retries ConnectCircuit before state recovery', async () => {
    const { CircuitManager } = await import('../src/Platform/Circuits/CircuitManager');
    const manager: any = Object.create(CircuitManager.prototype);
    attachWebRendererInterop(WebRendererId.Server, createMockInteropMethods('original-circuit'));
    const savedMethods = detachWebRendererInterop(WebRendererId.Server);

    manager._circuitId = 'test-circuit-id';
    manager._logger = { log: () => { } };
    manager._disconnectingState = createTransitionState(false);
    manager._pausingState = createTransitionState(true);
    manager._resumingState = createTransitionState(false);
    manager._pauseUnconfirmed = false;
    manager._circuitAttached = false;
    manager._options = {
      circuitHandlers: [],
      reconnectionHandler: { onConnectionUp: () => { } },
    };
    manager._componentManager = {};
    manager._interopMethodsForReconnection = savedMethods;

    let rejectConnectCircuit!: (error: Error) => void;
    const connectCircuitGate = new Promise<boolean>((_, reject) => {
      rejectConnectCircuit = reject;
    });
    let signalConnectCircuitStarted!: () => void;
    const connectCircuitStarted = new Promise<void>((resolve) => {
      signalConnectCircuitStarted = resolve;
    });
    let connectCircuitCalls = 0;
    let resumeCircuitCalls = 0;
    manager._connection = {
      state: 'Connected',
      invoke: async (method: string) => {
        if (method === 'ConnectCircuit') {
          connectCircuitCalls++;
          if (connectCircuitCalls === 1) {
            signalConnectCircuitStarted();
            return await connectCircuitGate;
          }
          return true;
        }
        if (method === 'ResumeCircuit') {
          resumeCircuitCalls++;
          attachWebRendererInterop(WebRendererId.Server, createMockInteropMethods('replacement-circuit'));
          return 'new-circuit-id';
        }
        return null;
      },
    };

    const reconnectPromise = manager.reconnect();
    await connectCircuitStarted;
    const resumePromise = manager.resume();
    rejectConnectCircuit(new Error('ConnectCircuit outcome is unknown'));

    await expect(reconnectPromise).rejects.toThrow('ConnectCircuit outcome is unknown');
    await expect(resumePromise).rejects.toThrow('ConnectCircuit outcome is unknown');
    expect(resumeCircuitCalls).toBe(0);

    await expect(manager.resume()).resolves.toBe(true);

    expect(connectCircuitCalls).toBe(2);
    expect(resumeCircuitCalls).toBe(0);
    expect(manager._circuitAttached).toBe(true);
    expect(manager._pausingState.lastValue()).toBe(false);
    expect(isRendererAttached(WebRendererId.Server)).toBe(true);
  });

  test('concurrent resume calls share state-based recovery after a joined reconnect fails', async () => {
    const { CircuitManager } = await import('../src/Platform/Circuits/CircuitManager');
    const manager: any = Object.create(CircuitManager.prototype);

    manager._circuitId = 'test-circuit-id';
    manager._logger = { log: () => { } };
    manager._disconnectingState = createTransitionState(false);
    manager._pausingState = createTransitionState(true);
    manager._resumingState = createTransitionState(false);
    manager._pauseUnconfirmed = true;
    manager._options = {
      circuitHandlers: [],
      reconnectionHandler: { onConnectionUp: () => { } },
    };
    manager._componentManager = {};

    let resolveConnectCircuit!: (value: boolean) => void;
    const connectCircuitGate = new Promise<boolean>((resolve) => {
      resolveConnectCircuit = resolve;
    });
    let signalConnectCircuitStarted!: () => void;
    const connectCircuitStarted = new Promise<void>((resolve) => {
      signalConnectCircuitStarted = resolve;
    });
    let resumeCircuitCalls = 0;
    manager._connection = { state: 'Disconnected' };
    manager.startConnection = () => Promise.resolve({
      state: 'Connected',
      invoke: async (method: string) => {
        if (method === 'ConnectCircuit') {
          signalConnectCircuitStarted();
          return await connectCircuitGate;
        }
        if (method === 'ResumeCircuit') {
          resumeCircuitCalls++;
          return 'new-circuit-id';
        }
        return null;
      },
    });

    const reconnectPromise = manager.reconnect();
    await connectCircuitStarted;
    const firstResume = manager.resume();
    const secondResume = manager.resume();

    resolveConnectCircuit(false);

    const [reconnectResult, firstResult, secondResult] = await Promise.all([reconnectPromise, firstResume, secondResume]);
    expect(reconnectResult).toBe(false);
    expect(firstResult).toBe(true);
    expect(secondResult).toBe(true);
    expect(resumeCircuitCalls).toBe(1);
  });

  test('keeps a failed disconnected pause unconfirmed until reconnect determines the circuit state', async () => {
    const { CircuitManager } = await import('../src/Platform/Circuits/CircuitManager');
    const manager: any = Object.create(CircuitManager.prototype);
    const connection = {
      state: 'Connected',
      invoke: (method: string) => {
        if (method === 'PauseCircuit') {
          connection.state = 'Disconnected';
          return Promise.reject(new Error('WebSocket closed'));
        }
        return Promise.resolve(null);
      },
    };

    manager._circuitId = 'test-circuit-id';
    manager._logger = { log: () => { } };
    manager._connection = connection;
    manager._pausingState = createTransitionState(false);
    manager._resumingState = createTransitionState(false);
    manager._options = {
      circuitHandlers: [],
      reconnectionHandler: { onConnectionDown: () => { } },
    };
    manager.disconnect = () => Promise.resolve();

    await expect(manager.pause()).rejects.toThrow('WebSocket closed');

    expect(manager._pauseUnconfirmed).toBe(true);
    expect(manager._pausingState.lastValue()).toBe(true);
  });

  test('resume retries ConnectCircuit when prior ConnectCircuit threw without closing transport', async () => {

    const { CircuitManager } = await import('../src/Platform/Circuits/CircuitManager');
    const manager: any = Object.create(CircuitManager.prototype);

    manager._circuitId = 'test-circuit-id';
    manager._logger = { log: () => { } };
    manager._disconnectingState = createTransitionState(false);
    manager._pausingState = createTransitionState(true);
    manager._resumingState = createTransitionState(false);
    manager._pauseUnconfirmed = true;
    manager._circuitAttached = true;
    manager._options = {
      circuitHandlers: [],
      reconnectionHandler: { onConnectionUp: () => { } },
    };
    manager._componentManager = {};
    manager._dispatcher = {};

    let connectCircuitCalls = 0;
    let resumeCircuitCalls = 0;
    manager._connection = { state: 'Disconnected' };
    manager.startConnection = () => Promise.resolve({
      state: 'Connected',
      invoke: (method: string) => {
        if (method === 'ConnectCircuit') {
          connectCircuitCalls++;
          if (connectCircuitCalls === 1) {
            throw new Error('POST failed while receive poll stays open');
          }
          return false;
        }
        if (method === 'ResumeCircuit') {
          resumeCircuitCalls++;
          return 'new-circuit-id';
        }
        return null;
      },
      on: () => { },
      send: () => Promise.resolve(),
    });

    await expect(manager.resume()).rejects.toThrow('POST failed while receive poll stays open');
    expect(manager._pauseUnconfirmed).toBe(true);
    expect(manager._connection.state).toBe('Connected');

    const secondResumeResult = await manager.resume();
    expect(secondResumeResult).toBe(true);
    expect(connectCircuitCalls).toBe(2);
    expect(resumeCircuitCalls).toBe(1);
  });

  test('resume() after unconfirmed pause awaits in-flight reconnect() and falls back to ResumeCircuit when rejected', async () => {
    const { CircuitManager } = await import('../src/Platform/Circuits/CircuitManager');
    const manager: any = Object.create(CircuitManager.prototype);


    manager._circuitId = 'test-circuit-id';
    manager._logger = { log: () => { } };
    manager._disconnectingState = createTransitionState(false);
    manager._pausingState = createTransitionState(true);
    manager._resumingState = createTransitionState(false);
    manager._pauseUnconfirmed = true;
    manager._options = {
      circuitHandlers: [],
      reconnectionHandler: { onConnectionUp: () => { } },
    };
    manager._componentManager = {};
    manager._dispatcher = {};

    let resolveConnectCircuit!: (value: boolean) => void;
    const connectCircuitGate = new Promise<boolean>((resolve) => {
      resolveConnectCircuit = resolve;
    });
    let signalConnectCircuitStarted!: () => void;
    const connectCircuitStarted = new Promise<void>((resolve) => {
      signalConnectCircuitStarted = resolve;
    });
    let connectCircuitCalls = 0;
    let resumeCircuitCalls = 0;
    manager._connection = { state: 'Disconnected' };
    manager.startConnection = () => Promise.resolve({
      state: 'Connected',
      invoke: async (method: string) => {
        if (method === 'ConnectCircuit') {
          connectCircuitCalls++;
          signalConnectCircuitStarted();
          return await connectCircuitGate;
        }
        if (method === 'ResumeCircuit') {
          resumeCircuitCalls++;
          return 'new-circuit-id';
        }
        return null;
      },
      on: () => { },
      send: () => Promise.resolve(),
    });

    // Separate reconnect() starts and awaits gated ConnectCircuit while transport is Connected.
    const reconnectPromise = manager.reconnect();
    await connectCircuitStarted;

    // resume() enters while ConnectCircuit is still pending; it must await reconnect() rather than taking the Connected fast path.
    let resumeSettled = false;
    const resumePromise: Promise<boolean> = manager.resume();
    resumePromise.then(
      () => { resumeSettled = true; },
      () => { resumeSettled = true; },
    );

    try {
      await new Promise<void>((resolve) => setTimeout(resolve, 0));
      expect(resumeSettled).toBe(false);
      expect(resumeCircuitCalls).toBe(0);
    } finally {
      resolveConnectCircuit(false);
    }

    const [reconnectResult, resumeResult] = await Promise.all([reconnectPromise, resumePromise]);
    expect(reconnectResult).toBe(false);
    expect(resumeResult).toBe(true);
    expect(connectCircuitCalls).toBe(1);
    expect(resumeCircuitCalls).toBe(1);
  });

  test('resume waits for pending pause and its final disconnect before recovering', async () => {
    const { CircuitManager } = await import('../src/Platform/Circuits/CircuitManager');
    const manager: any = Object.create(CircuitManager.prototype);



    let resolvePauseInvoke!: () => void;
    let rejectPauseInvoke!: (err: Error) => void;
    const pauseInvokeStarted = new Promise<void>((resolve) => {
      resolvePauseInvoke = resolve;
    });
    const pauseInvokePromise = new Promise<boolean>((_, reject) => {
      rejectPauseInvoke = reject;
    });

    let disconnected = false;
    const initialConnection = {
      state: 'Connected',
      invoke: async (method: string) => {
        if (method === 'PauseCircuit') {
          resolvePauseInvoke();
          return await pauseInvokePromise;
        }
        return null;
      },
      stop: () => {
        disconnected = true;
        initialConnection.state = 'Disconnected';
      },
      on: () => { },
      send: () => Promise.resolve(),
    };

    manager._circuitId = 'test-circuit-id';
    manager._logger = { log: () => { } };
    manager._disconnectingState = createTransitionState(false);
    manager._pausingState = createTransitionState(false);
    manager._resumingState = createTransitionState(false);
    manager._pauseUnconfirmed = false;
    manager._circuitAttached = true;
    manager._connection = initialConnection;
    manager._options = {
      circuitHandlers: [],
      reconnectionHandler: {
        onConnectionDown: () => { },
        onConnectionUp: () => { },
      },
    };
    manager._componentManager = {};
    manager._dispatcher = {};
    manager.disconnect = async () => {
      await initialConnection.stop();
    };

    let connectCircuitCalls = 0;
    let resumeCircuitCalls = 0;
    manager.startConnection = () => Promise.resolve({
      state: 'Connected',
      invoke: (method: string) => {
        if (method === 'ConnectCircuit') {
          connectCircuitCalls++;
          return Promise.resolve(false);
        }
        if (method === 'ResumeCircuit') {
          resumeCircuitCalls++;
          return Promise.resolve('new-circuit-id');
        }
        return Promise.resolve(null);
      },
      on: () => { },
      send: () => Promise.resolve(),
    });

    const pausePromise = manager.pause();
    await pauseInvokeStarted;

    // Request resume while pause is still pending.
    let resumeSettled = false;
    const resumePromise: Promise<boolean> = manager.resume();
    resumePromise.then(
      () => { resumeSettled = true; },
      () => { resumeSettled = true; },
    );
    await new Promise<void>((resolve) => setTimeout(resolve, 0));
    expect(resumeSettled).toBe(false);
    expect(connectCircuitCalls).toBe(0);

    // Fail the pending pause; pause() will mark _pauseUnconfirmed = true and call disconnect().
    rejectPauseInvoke(new Error('Connection lost during pause'));
    await expect(pausePromise).rejects.toThrow('Connection lost during pause');

    const resumeResult = await resumePromise;
    expect(disconnected).toBe(true);
    expect(resumeResult).toBe(true);
    expect(connectCircuitCalls).toBe(1);
    expect(resumeCircuitCalls).toBe(1);
  });

  test('reconnect and resume supersede a pending onCircuitPausing deferral', async () => {
    const { CircuitManager } = await import('../src/Platform/Circuits/CircuitManager');
    const manager: any = Object.create(CircuitManager.prototype);

    const createTransitionState = (initial: boolean) => {
      let current = initial;
      let inProgress = false;
      let resolveFn: ((v: boolean) => void) | undefined;
      let rejectFn: ((reason?: unknown) => void) | undefined;
      let promise = Promise.resolve(initial);
      return {
        isInprogress: () => inProgress,
        lastValue: () => current,
        currentProgress: () => promise,
        reset: () => {
          inProgress = true;
          promise = new Promise<boolean>((resolve, reject) => {
            resolveFn = resolve;
            rejectFn = reject;
          });
        },
        complete: (val: boolean) => {
          current = val;
          inProgress = false;
          resolveFn?.(val);
        },
        fail: (reason?: unknown) => {
          inProgress = false;
          rejectFn?.(reason);
        },
        transitionTo: (val: boolean) => {
          current = val;
        },
      };
    };

    let resolveDeferral!: () => void;
    const deferralPromise = new Promise<void>((resolve) => {
      resolveDeferral = resolve;
    });

    let disconnected = false;
    const initialConnection = {
      state: 'Connected',
      invoke: async (method: string) => {
        if (method === 'PauseCircuit') {
          return true;
        }
        return null;
      },
      stop: async () => {
        disconnected = true;
        initialConnection.state = 'Disconnected';
      },
      on: () => { },
      send: () => Promise.resolve(),
    };

    manager._circuitId = 'test-circuit-id';
    manager._logger = { log: () => { } };
    manager._disconnectingState = createTransitionState(false);
    manager._pausingState = createTransitionState(false);
    manager._resumingState = createTransitionState(false);
    manager._pauseUnconfirmed = false;
    manager._circuitAttached = true;
    manager._connection = initialConnection;
    manager._options = {
      circuitHandlers: [{
        onCircuitPausing: () => deferralPromise,
      }],
      reconnectionHandler: {
        onConnectionDown: () => { },
        onConnectionUp: () => { },
      },
    };
    manager._componentManager = {};
    manager._dispatcher = {};
    manager.disconnect = async () => {
      await initialConnection.stop();
    };

    let resumeCircuitCalls = 0;
    manager.startConnection = () => Promise.resolve({
      state: 'Connected',
      invoke: async (method: string) => {
        if (method === 'ConnectCircuit') {
          return false;
        }
        if (method === 'ResumeCircuit') {
          resumeCircuitCalls++;
          return 'new-circuit-id';
        }
        return null;
      },
      on: () => { },
      send: () => Promise.resolve(),
    });

    const pausePromise = manager.pauseCircuit();
    // Request reconnect and resume while onCircuitPausing deferral is still pending.
    let reconnectSettled = false;
    const reconnectPromise: Promise<boolean> = manager.reconnect();
    reconnectPromise.then(() => { reconnectSettled = true; });

    let resumeSettled = false;
    const resumePromise: Promise<boolean> = manager.resume();
    resumePromise.then(() => { resumeSettled = true; });

    await new Promise<void>((resolve) => setTimeout(resolve, 0));
    expect(reconnectSettled).toBe(true);
    expect(resumeSettled).toBe(true);

    resolveDeferral();
    expect(await pausePromise).toBe(false);
    expect(disconnected).toBe(false);
    expect(await reconnectPromise).toBe(true);
    expect(await resumePromise).toBe(false);
    expect(resumeCircuitCalls).toBe(0);
  });
});
