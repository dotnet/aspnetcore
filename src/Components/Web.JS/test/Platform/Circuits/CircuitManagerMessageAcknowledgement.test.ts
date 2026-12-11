// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { afterEach, describe, expect, jest, test } from '@jest/globals';
import { HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { CircuitManager } from '../../../src/Platform/Circuits/CircuitManager';
import { ReconnectionHandler, resolveOptions } from '../../../src/Platform/Circuits/CircuitStartOptions';
import { ConsoleLogger } from '../../../src/Platform/Logging/Loggers';
import { JSEventRegistry } from '../../../src/Services/JSEventRegistry';

const originalBuild = HubConnectionBuilder.prototype.build;

function createConnectionWithMockedTransport() {
  const connection = originalBuild.call(new HubConnectionBuilder().withUrl('http://localhost/_blazor'));
  let closeCallback: ((error?: Error) => void) | undefined;
  let state = HubConnectionState.Connected;
  const handlers = new Map<string, Parameters<typeof connection.on>[1]>();

  jest.spyOn(HubConnectionBuilder.prototype, 'build').mockReturnValue(connection);
  jest.spyOn(connection, 'state', 'get').mockImplementation(() => state);
  jest.spyOn(connection, 'start').mockResolvedValue();
  jest.spyOn(connection, 'send').mockResolvedValue();
  jest.spyOn(connection, 'on').mockImplementation((method, callback) => {
    handlers.set(method, callback);
  });
  jest.spyOn(connection, 'onclose').mockImplementation((callback: (error?: Error) => void) => {
    closeCallback = callback;
  });

  return {
    connection,
    handlers,
    setState: (newState: HubConnectionState) => { state = newState; },
    triggerClose: (error?: Error) => closeCallback?.(error),
  };
}

function createCircuit(reconnectionHandler?: ReconnectionHandler, logger?: ConsoleLogger) {
  return new CircuitManager(
    {
      initialComponents: [],
      resolveRootComponent: () => { throw new Error('There are no root components in this test.'); },
    },
    '',
    resolveOptions({ reconnectionHandler }),
    logger ?? new ConsoleLogger(LogLevel.None),
    new JSEventRegistry());
}

describe('CircuitManager navigation acknowledgement', () => {
  afterEach(() => {
    jest.clearAllTimers();
    jest.useRealTimers();
    jest.restoreAllMocks();
  });

  test.each([
    {
      name: 'location changed',
      send: (circuit: CircuitManager) => circuit.sendLocationChanged('/next', 'state', true),
      method: 'OnLocationChanged',
      args: ['/next', 'state', true],
    },
    {
      name: 'location changing',
      send: (circuit: CircuitManager) => circuit.sendLocationChanging(42, '/next', 'state', true),
      method: 'OnLocationChanging',
      args: [42, '/next', 'state', true],
    },
  ])('monitors $name without blocking navigation completion', async ({ send, method, args }) => {
    jest.useFakeTimers();
    const { connection } = createConnectionWithMockedTransport();
    const invoke = jest.spyOn(connection, 'invoke').mockResolvedValue('test-circuit');
    const onConnectionDown = jest.fn();
    const circuit = createCircuit({ onConnectionDown, onConnectionUp: jest.fn() });
    await circuit.start();

    const acknowledgement = Promise.withResolvers<void>();
    invoke.mockClear().mockReturnValue(acknowledgement.promise);

    await send(circuit);

    expect(invoke).toHaveBeenCalledWith(method, ...args);
    expect(connection.send).not.toHaveBeenCalled();

    acknowledgement.resolve();
    await Promise.resolve();
    jest.advanceTimersByTime(2000);
    expect(onConnectionDown).not.toHaveBeenCalled();
  });

  test('starts reconnection immediately at timeout even when connection.stop stalls, and ignores late onclose', async () => {
    jest.useFakeTimers();
    const { connection, setState, triggerClose } = createConnectionWithMockedTransport();
    const invoke = jest.spyOn(connection, 'invoke').mockResolvedValue('test-circuit');
    const stopDeferred = Promise.withResolvers<void>();
    jest.spyOn(connection, 'stop').mockImplementation(() => {
      setState(HubConnectionState.Disconnecting);
      return stopDeferred.promise;
    });
    const onConnectionDown = jest.fn();
    const circuit = createCircuit({ onConnectionDown, onConnectionUp: jest.fn() });
    await circuit.start();

    invoke.mockClear().mockReturnValue(new Promise<void>(() => { /* stalled send */ }));
    await circuit.sendLocationChanged('/next', undefined, true);

    jest.advanceTimersByTime(2000);

    expect(connection.stop).toHaveBeenCalledTimes(1);
    expect(onConnectionDown).toHaveBeenCalledTimes(1);

    setState(HubConnectionState.Disconnected);
    triggerClose();
    stopDeferred.resolve();
    await Promise.resolve();
    expect(onConnectionDown).toHaveBeenCalledTimes(1);
  });

  test('shares overlapping reconnects and keeps acknowledgements on the replacement connection', async () => {
    jest.useFakeTimers();
    const first = createConnectionWithMockedTransport();
    jest.spyOn(first.connection, 'invoke').mockResolvedValue('test-circuit');
    const onConnectionDown = jest.fn();
    const onConnectionUp = jest.fn();
    const circuit = createCircuit({ onConnectionDown, onConnectionUp });
    await circuit.start();
    first.setState(HubConnectionState.Disconnected);

    const failed = createConnectionWithMockedTransport();
    const failedStartup = Promise.withResolvers<void>();
    jest.spyOn(failed.connection, 'start').mockReturnValue(failedStartup.promise);
    const failedReconnect = circuit.reconnect();
    const overlappingFailure = circuit.reconnect();
    const startupError = new Error('Connection startup failed.');
    const failureAssertions = Promise.all([
      expect(failedReconnect).rejects.toBe(startupError),
      expect(overlappingFailure).rejects.toBe(startupError),
    ]);
    failedStartup.reject(startupError);
    await failureAssertions;
    expect(failed.connection.start).toHaveBeenCalledTimes(1);

    const replacement = createConnectionWithMockedTransport();
    const startup = Promise.withResolvers<void>();
    jest.spyOn(replacement.connection, 'start').mockReturnValue(startup.promise);
    const invoke = jest.spyOn(replacement.connection, 'invoke').mockResolvedValue(true);
    const firstReconnect = circuit.reconnect();

    // A second caller must not build another connection while startup is pending.
    const unused = createConnectionWithMockedTransport();
    jest.spyOn(unused.connection, 'invoke').mockResolvedValue(true);
    const secondReconnect = circuit.reconnect();
    expect(unused.connection.start).not.toHaveBeenCalled();

    startup.resolve();
    await expect(firstReconnect).resolves.toBe(true);
    await expect(secondReconnect).resolves.toBe(true);
    expect(invoke).toHaveBeenCalledTimes(1);
    expect(onConnectionUp).toHaveBeenCalledTimes(1);

    // Delayed cleanup of the retired connection must not take the replacement down.
    first.triggerClose();
    expect(onConnectionDown).not.toHaveBeenCalled();

    invoke.mockClear().mockReturnValue(new Promise<void>(() => { /* stalled acknowledgement */ }));
    jest.spyOn(replacement.connection, 'stop').mockResolvedValue();
    await circuit.sendLocationChanged('/replacement', undefined, true);
    expect(invoke).toHaveBeenCalledWith('OnLocationChanged', '/replacement', undefined, true);
    jest.advanceTimersByTime(2000);
    expect(replacement.connection.stop).toHaveBeenCalledTimes(1);
    expect(onConnectionDown).toHaveBeenCalledTimes(1);
  });

  test('suppresses stale invocation cancellation error logs after connection replacement', async () => {
    jest.useFakeTimers();
    const first = createConnectionWithMockedTransport();
    const firstInvoke = jest.spyOn(first.connection, 'invoke').mockResolvedValue('test-circuit');
    jest.spyOn(first.connection, 'stop').mockImplementation(() => {
      first.setState(HubConnectionState.Disconnecting);
      return new Promise<void>(() => { /* stalled DELETE */ });
    });

    const logger = new ConsoleLogger(LogLevel.Error);
    const logSpy = jest.spyOn(logger, 'log').mockImplementation(() => { /* suppress console output */ });
    const circuit = createCircuit({ onConnectionDown: jest.fn(), onConnectionUp: jest.fn() }, logger);
    await circuit.start();

    const firstPendingAck = Promise.withResolvers<void>();
    firstInvoke.mockClear().mockReturnValue(firstPendingAck.promise);
    await circuit.sendLocationChanged('/next', undefined, true);

    jest.advanceTimersByTime(2000);

    // Replace the connection via reconnect before the old Long Polling cleanup finishes.
    const second = createConnectionWithMockedTransport();
    const secondInvoke = jest.spyOn(second.connection, 'invoke').mockResolvedValue(true);
    await expect(circuit.reconnect()).resolves.toBe(true);
    logSpy.mockClear();

    // When the old connection finally closes and rejects its pending invocation, no error is logged.
    first.setState(HubConnectionState.Disconnected);
    firstPendingAck.reject(new Error('Invocation canceled due to the underlying connection being closed.'));
    await Promise.resolve();
    await Promise.resolve();
    expect(logSpy).not.toHaveBeenCalled();

    // A server completion error on the current active connection is still logged at Error level.
    const hubError = new Error('Hub filter threw on active connection.');
    secondInvoke.mockClear().mockReturnValue(Promise.reject(hubError));
    await circuit.sendLocationChanged('/active', undefined, true);
    await Promise.resolve();
    await Promise.resolve();
    expect(logSpy).toHaveBeenCalledWith(LogLevel.Error, hubError);
  });

  test.each([false, true])('waits for the ordered pause claim when notification precedes admission: %s', async (claimBeforeAdmission) => {
    const { connection, handlers } = createConnectionWithMockedTransport();
    const invoke = jest.spyOn(connection, 'invoke').mockResolvedValue('test-circuit');
    jest.spyOn(connection, 'stop').mockResolvedValue();
    const circuit = createCircuit({ onConnectionDown: jest.fn(), onConnectionUp: jest.fn() });
    await circuit.start();
    const admission = Promise.withResolvers<boolean>();
    invoke.mockReturnValue(admission.promise);
    const pause = circuit.pause();
    if (claimBeforeAdmission) {
      handlers.get('JS.EndPauseCircuit')!(true);
    }
    admission.resolve(true);
    await Promise.resolve();
    await Promise.resolve();
    if (!claimBeforeAdmission) {
      expect(connection.stop).not.toHaveBeenCalled();
      handlers.get('JS.EndPauseCircuit')!(true);
    }

    await expect(pause).resolves.toBe(true);
    expect(connection.stop).toHaveBeenCalledTimes(1);
  });

  test('settles an admitted pause if the connection closes before the claim', async () => {
    const { connection, setState, triggerClose } = createConnectionWithMockedTransport();
    const invoke = jest.spyOn(connection, 'invoke').mockResolvedValue('test-circuit');
    jest.spyOn(connection, 'stop').mockResolvedValue();
    const circuit = createCircuit({ onConnectionDown: jest.fn(), onConnectionUp: jest.fn() });
    await circuit.start();
    invoke.mockResolvedValue(true);
    const pause = circuit.pause();
    await Promise.resolve();
    setState(HubConnectionState.Disconnected);
    triggerClose(new Error('Connection lost before pause claim.'));

    await expect(pause).resolves.toBe(false);
  });

  test('bounds the pause claim wait even if its invocation completion never arrives', async () => {
    jest.useFakeTimers();
    const { connection } = createConnectionWithMockedTransport();
    const invoke = jest.spyOn(connection, 'invoke').mockResolvedValue('test-circuit');
    jest.spyOn(connection, 'stop').mockResolvedValue();
    const circuit = createCircuit({ onConnectionDown: jest.fn(), onConnectionUp: jest.fn() });
    await circuit.start();
    invoke.mockReturnValue(new Promise<boolean>(() => { /* missing admission and claim */ }));
    const pause = circuit.pause();
    jest.advanceTimersByTime(29999);
    expect(connection.stop).not.toHaveBeenCalled();
    jest.advanceTimersByTime(1);

    await expect(pause).resolves.toBe(false);
    expect(connection.stop).toHaveBeenCalledTimes(1);
  });
});
