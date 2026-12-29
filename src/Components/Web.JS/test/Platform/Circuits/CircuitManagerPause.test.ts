// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { afterEach, beforeEach, describe, expect, jest, test } from '@jest/globals';
import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { CircuitManager } from '../../../src/Platform/Circuits/CircuitManager';
import { resolveOptions } from '../../../src/Platform/Circuits/CircuitStartOptions';
import { ConsoleLogger } from '../../../src/Platform/Logging/Loggers';
import { JSEventRegistry } from '../../../src/Services/JSEventRegistry';

jest.mock('../../../src/Rendering/WebRendererInteropMethods', () => ({
  detachWebRendererInterop: jest.fn(),
}));

describe('CircuitManager persisted state transfer', () => {
  let circuit: CircuitManager;
  let invoke: jest.SpiedFunction<HubConnection['invoke']>;
  let start: jest.SpiedFunction<HubConnection['start']>;
  let stop: jest.SpiedFunction<HubConnection['stop']>;
  let on: jest.SpiedFunction<HubConnection['on']>;
  let onclose: jest.SpiedFunction<HubConnection['onclose']>;
  let connectionState: HubConnectionState;
  let reconnectionHandler: {
    onConnectionDown: jest.Mock;
    onConnectionUp: jest.Mock;
    onConnectionPaused: jest.Mock;
  };

  beforeEach(async () => {
    jest.useFakeTimers({ doNotFake: ['queueMicrotask'] });
    const connection = new HubConnectionBuilder().withUrl('http://localhost/_blazor').build();
    jest.spyOn(HubConnectionBuilder.prototype, 'build').mockReturnValue(connection);
    jest.spyOn(connection, 'state', 'get').mockImplementation(() => connectionState);
    start = jest.spyOn(connection, 'start').mockImplementation(() => {
      connectionState = HubConnectionState.Connected;
      return Promise.resolve();
    });
    invoke = jest.spyOn(connection, 'invoke').mockResolvedValue('circuit-id');
    stop = jest.spyOn(connection, 'stop').mockImplementation(() => {
      connectionState = HubConnectionState.Disconnected;
      return Promise.resolve();
    });
    on = jest.spyOn(connection, 'on');
    onclose = jest.spyOn(connection, 'onclose');

    reconnectionHandler = {
      onConnectionDown: jest.fn(),
      onConnectionUp: jest.fn(),
      onConnectionPaused: jest.fn(),
    };

    circuit = new CircuitManager(
      {
        initialComponents: [],
        resolveRootComponent: () => { throw new Error('No root components are registered.'); },
      },
      '',
      resolveOptions({
        circuitHandlers: [],
        reconnectionHandler,
      }),
      new ConsoleLogger(LogLevel.None),
      new JSEventRegistry());
    expect(await circuit.start()).toBe(true);
    invoke.mockClear();
  });

  afterEach(() => {
    jest.clearAllTimers();
    jest.useRealTimers();
    jest.restoreAllMocks();
  });

  function receiveState(circuitId = 'circuit-id') {
    const registration = on.mock.calls.find(([method]) => method === 'JS.SavePersistedState');
    expect(registration).toBeDefined();
    return registration![1](circuitId, 'persisted-components', 'persisted-application-state');
  }

  function completeStateTransfer() {
    const registration = on.mock.calls.find(([method]) => method === 'JS.EndSavePersistedState');
    expect(registration).toBeDefined();
    registration![1]();
  }

  test('waits for server confirmation of persisted state before disconnecting', async () => {
    invoke.mockResolvedValueOnce(true);  // PauseCircuit
    const pausing = circuit.pause();
    await jest.advanceTimersByTimeAsync(0);

    expect(invoke).toHaveBeenCalledWith('PauseCircuit');
    expect(stop).not.toHaveBeenCalled();

    // Set up the mock for resume BEFORE unblocking pause
    invoke.mockResolvedValueOnce('resumed-circuit-id');  // ResumeCircuit
    const earlyResume = circuit.resume();

    expect(receiveState()).toBe(true);
    expect(stop).not.toHaveBeenCalled();

    completeStateTransfer();
    expect(await pausing).toBe(true);
    expect(stop).toHaveBeenCalledTimes(1);
    expect(jest.getTimerCount()).toBe(0);

    expect(await earlyResume).toBe(true);
    expect(invoke).toHaveBeenLastCalledWith(
      'ResumeCircuit', 'circuit-id', document.baseURI, location.href,
      'persisted-components', 'persisted-application-state');

    invoke.mockResolvedValueOnce(true);  // PauseCircuit
    const pausingAgain = circuit.pause();
    stop.mockClear();
    await jest.advanceTimersByTimeAsync(0);
    expect(stop).not.toHaveBeenCalled();
    expect(receiveState('resumed-circuit-id')).toBe(true);
    completeStateTransfer();
    expect(await pausingAgain).toBe(true);
    expect(stop).toHaveBeenCalledTimes(1);
  });

  test('accepts state transfer confirmation before the pause invocation completes', async () => {
    const completion = Promise.withResolvers<boolean>();
    invoke.mockReturnValueOnce(completion.promise);
    const pausing = circuit.pause();

    expect(receiveState()).toBe(true);
    completeStateTransfer();
    completion.resolve(true);

    expect(await pausing).toBe(true);
    expect(stop).toHaveBeenCalledTimes(1);
    expect(jest.getTimerCount()).toBe(0);
  });

  test('disconnects after the state transfer timeout', async () => {
    invoke.mockResolvedValueOnce(true);
    const pausing = circuit.pause();
    expect(receiveState()).toBe(true);

    await jest.advanceTimersByTimeAsync(29999);
    expect(stop).not.toHaveBeenCalled();
    await jest.advanceTimersByTimeAsync(1);

    expect(await pausing).toBe(true);
    expect(stop).toHaveBeenCalledTimes(1);
    expect(jest.getTimerCount()).toBe(0);
  });

  test('stops waiting when the connection closes before state arrives', async () => {
    invoke.mockResolvedValueOnce(true);
    const pausing = circuit.pause();
    await jest.advanceTimersByTimeAsync(0);
    expect(stop).not.toHaveBeenCalled();

    connectionState = HubConnectionState.Disconnected;
    onclose.mock.calls[0][0]();

    expect(await pausing).toBe(true);
    expect(stop).toHaveBeenCalledTimes(1);
    expect(jest.getTimerCount()).toBe(0);
  });

  test('does not wait for state when the server rejects the pause', async () => {
    invoke.mockResolvedValueOnce(false);

    expect(await circuit.pause()).toBe(false);
    expect(stop).toHaveBeenCalledTimes(1);
    expect(jest.getTimerCount()).toBe(0);
  });

  test('two concurrent resume requests share one connection and one ResumeCircuit invocation', async () => {
    // Pause the circuit first
    invoke.mockResolvedValueOnce(true);  // PauseCircuit
    const pausing = circuit.pause();
    await jest.advanceTimersByTimeAsync(0);
    expect(receiveState()).toBe(true);
    completeStateTransfer();
    expect(await pausing).toBe(true);
    expect(stop).toHaveBeenCalledTimes(1);

    // Set connection to disconnected (simulating state after pause)
    connectionState = HubConnectionState.Disconnected;
    start.mockClear();

    const startDeferred = Promise.withResolvers<void>();
    start.mockImplementationOnce(() => startDeferred.promise.then(() => {
      connectionState = HubConnectionState.Connected;
    }));

    // Now make two concurrent resume requests while startup is pending
    invoke.mockResolvedValueOnce('resumed-circuit-id');  // ResumeCircuit - should be called only once
    const resume1 = circuit.resume();
    const resume2 = circuit.resume();
    await jest.advanceTimersByTimeAsync(0);
    expect(start).toHaveBeenCalledTimes(1);
    expect(invoke.mock.calls.filter(call => call[0] === 'ResumeCircuit')).toHaveLength(0);

    startDeferred.resolve();
    await jest.advanceTimersByTimeAsync(0);

   // Verify that only one ResumeCircuit invocation was queued
    const resumeCircuitCalls = invoke.mock.calls.filter(call => call[0] === 'ResumeCircuit');
    expect(resumeCircuitCalls.length).toBe(1);

    // Both resumes should return the same result
    expect(await resume1).toBe(true);
    expect(await resume2).toBe(true);

    // Verify ResumeCircuit was called exactly once with the original circuit ID
    expect(invoke).toHaveBeenLastCalledWith(
      'ResumeCircuit', 'circuit-id', document.baseURI, location.href,
      'persisted-components', 'persisted-application-state');
  });

  test('reentrant resume from onConnectionPaused waits for disconnect before resuming', async () => {
    start.mockClear();

    let resumePromise: Promise<boolean> | undefined;
    reconnectionHandler.onConnectionPaused.mockImplementationOnce(() => {
      resumePromise = circuit.resume();
    });

    invoke.mockResolvedValueOnce(true); // PauseCircuit
    invoke.mockResolvedValueOnce('resumed-circuit-id'); // ResumeCircuit

    const pausing = circuit.pause();
    await jest.advanceTimersByTimeAsync(0);
    expect(receiveState()).toBe(true);
    completeStateTransfer();

    expect(await pausing).toBe(true);
    expect(reconnectionHandler.onConnectionPaused).toHaveBeenCalledTimes(1);
    expect(stop).toHaveBeenCalledTimes(1);
    expect(await resumePromise).toBe(true);
    expect(start).toHaveBeenCalledTimes(1);
    expect(invoke).toHaveBeenLastCalledWith(
      'ResumeCircuit', 'circuit-id', document.baseURI, location.href,
      'persisted-components', 'persisted-application-state');
  });

  test('error thrown in onConnectionPaused fails pause state and still disconnects', async () => {
    const callbackError = new Error('onConnectionPaused failed');
    reconnectionHandler.onConnectionPaused.mockImplementationOnce(() => {
      throw callbackError;
    });

    invoke.mockResolvedValueOnce(true); // PauseCircuit
    const pausing = circuit.pause();
    await jest.advanceTimersByTimeAsync(0);
    expect(receiveState()).toBe(true);
    completeStateTransfer();

    await expect(pausing).rejects.toBe(callbackError);
    expect(stop).toHaveBeenCalledTimes(1);
    expect(reconnectionHandler.onConnectionDown).toHaveBeenLastCalledWith(
      expect.anything(),
      callbackError,
      true,
      undefined);
  });
});
