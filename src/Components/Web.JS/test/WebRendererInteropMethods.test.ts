// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { expect, test, describe, beforeEach } from '@jest/globals';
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

describe('Issue #64738 - reconnect then resume double registration', () => {
  beforeEach(() => {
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
    manager._connection = { state: 'Disconnected' };
    manager.startConnection = async () => ({
      state: 'Connected',
      invoke: async (method: string) => {
        if (method === 'ConnectCircuit') {
          return false; // Server rejects — circuit expired
        }
        return null;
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
    manager._connection = { state: 'Disconnected' };
    manager.startConnection = async () => ({
      state: 'Connected',
      invoke: async (method: string) => {
        if (method === 'ConnectCircuit') {
          return false;
        }
        return null;
      },
    });

    expect(isRendererAttached(WebRendererId.Server)).toBe(false);

    // Must not throw — the guard skips detach when renderer isn't attached
    const result = await manager.reconnect();
    expect(result).toBe(false);
    expect(isRendererAttached(WebRendererId.Server)).toBe(false);

    test('Concurrent resume() calls during gated ConnectCircuit wait for the same recovery result', async () => {
      const { CircuitManager } = await import('../src/Platform/Circuits/CircuitManager');
      const manager: any = Object.create(CircuitManager.prototype);

      const createTransitionState = (initial: boolean) => {
        let current = initial;
        let inProgress = false;
        let resolveFn: ((v: boolean) => void) | undefined;
        let promise = Promise.resolve(initial);
        return {
          isInprogress: () => inProgress,
          lastValue: () => current,
          currentProgress: () => promise,
          reset: () => {
            inProgress = true;
            promise = new Promise<boolean>((resolve) => {
              resolveFn = resolve;
            });
          },
          complete: (val: boolean) => {
            current = val;
            inProgress = false;
            resolveFn?.(val);
          },
          transitionTo: (val: boolean) => {
            current = val;
          },
        };
      };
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
      let connectCircuitCalls = 0;
      let resumeCircuitCalls = 0;

      manager._connection = { state: 'Disconnected' };
      manager.startConnection = async () => ({
        state: 'Connected',
        invoke: async (method: string) => {
          if (method === 'ConnectCircuit') {
            connectCircuitCalls++;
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
      await Promise.resolve();
      await Promise.resolve();

      // Second resume() enters while ConnectCircuit is still pending.
      // Even if _connection.state is now Connected, it must wait on _resumingState
      // rather than returning true from reconnect()'s transport-connected fast path.
      const secondResume = manager.resume();

      expect(connectCircuitCalls).toBe(1);
      expect(resumeCircuitCalls).toBe(0);

      resolveConnectCircuit(true);
      const [firstResult, secondResult] = await Promise.all([firstResume, secondResume]);

      expect(firstResult).toBe(true);
      expect(secondResult).toBe(true);
      expect(connectCircuitCalls).toBe(1);
      expect(resumeCircuitCalls).toBe(0);
    });
  });
});
