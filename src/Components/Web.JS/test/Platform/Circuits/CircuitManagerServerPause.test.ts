// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { expect, test, describe, beforeEach, afterEach, jest } from '@jest/globals';
import { HubConnection, HubConnectionBuilder, HubConnectionState } from '@microsoft/signalr';
import { CircuitManager } from '../../../src/Platform/Circuits/CircuitManager';
import { resolveOptions, CircuitStartOptions, CircuitHandler } from '../../../src/Platform/Circuits/CircuitStartOptions';
import { JSEventRegistry } from '../../../src/Services/JSEventRegistry';
import { Blazor } from '../../../src/GlobalExports';
import { DefaultReconnectionHandler } from '../../../src/Platform/Circuits/DefaultReconnectionHandler';
import { ConsoleLogger } from '../../../src/Platform/Logging/Loggers';
import { LogLevel } from '../../../src/Platform/Logging/Logger';
import * as rendererInterop from '../../../src/Rendering/WebRendererInteropMethods';
import { WebRendererId } from '../../../src/Rendering/WebRendererId';

const initialCircuitEvents = Blazor._internal.circuitEvents;

interface InternalServerPause {
  handleServerInitiatedPause(): Promise<void>;
  pauseCircuit(externalSignal?: AbortSignal): Promise<boolean>;
  pause(remote?: boolean): Promise<boolean>;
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
    // The package-provided pause hook is absent in these tests, so the handler falls back
    // to the circuit's own pause(); stub it to record ordering instead of touching SignalR.
    internal.pause = () => {
      order.push('pause');
      return Promise.resolve(true);
    };
  });

  describe('CircuitManager disposal', () => {
    let connection: HubConnection;
    let options: CircuitStartOptions;
    let circuit: CircuitManager;
    let circuitEvents: EventTarget;
    let previousCircuitEvents: EventTarget | undefined;
    let connectionClosed: ((error?: Error) => void) | undefined;
    const logger = new ConsoleLogger(LogLevel.None);
    const componentManager = {
      initialComponents: [],
      resolveRootComponent: () => { throw new Error('No root components are registered'); },
      onComponentReload: jest.fn(),
    };
    const fetchDescriptor = Object.getOwnPropertyDescriptor(globalThis, 'fetch');

    beforeEach(() => {
      componentManager.onComponentReload.mockClear();
      previousCircuitEvents = Blazor._internal.circuitEvents;
      circuitEvents = new EventTarget();
      Blazor._internal.circuitEvents = circuitEvents;
      connection = new HubConnectionBuilder().withUrl('http://localhost/_blazor').build();
      jest.spyOn(connection, 'state', 'get').mockReturnValue(HubConnectionState.Connected);
      jest.spyOn(connection, 'start').mockResolvedValue();
      jest.spyOn(connection, 'stop').mockResolvedValue();
      jest.spyOn(connection, 'on');
      jest.spyOn(connection, 'invoke').mockImplementation(async method => {
        if (method === 'StartCircuit' || method === 'ResumeCircuit') {
          return 'test-circuit';
        }
        if (method === 'PauseCircuit') {
          return true;
        }
        throw new Error(`Unexpected invocation: ${method}`);
      });
      connectionClosed = undefined;
      jest.spyOn(connection, 'onclose').mockImplementation(callback => { connectionClosed = callback; });
      jest.spyOn(HubConnectionBuilder.prototype, 'build').mockReturnValue(connection);
      jest.spyOn(rendererInterop, 'isRendererAttached').mockReturnValue(true);
      jest.spyOn(rendererInterop, 'detachWebRendererInterop').mockReturnValue({} as never);
      Object.defineProperty(globalThis, 'fetch', { configurable: true, value: jest.fn<typeof fetch>().mockResolvedValue({} as Response) });
      options = resolveOptions({
        circuitHandlers: [],
        reconnectionOptions: { maxRetries: 0, retryIntervalMilliseconds: 0, dialogId: 'reconnect-modal' },
      });
      circuit = new CircuitManager(componentManager, '', options, logger, new JSEventRegistry());
    });

    afterEach(() => {
      jest.restoreAllMocks();
      Blazor._internal.circuitEvents = previousCircuitEvents;
      if (fetchDescriptor) {
        Object.defineProperty(globalThis, 'fetch', fetchDescriptor);
      } else {
        Reflect.deleteProperty(globalThis, 'fetch');
      }
    });

    function configureHandler(kind: string) {
      const display = {
        show: jest.fn(),
        update: jest.fn(),
        hide: jest.fn(),
        failed: jest.fn(),
        rejected: jest.fn(),
      };
      const handler = kind === 'default'
        ? new DefaultReconnectionHandler(logger, display, async () => true, async () => true)
        : { onConnectionDown: jest.fn(), onConnectionUp: jest.fn() };
      options.reconnectionHandler = handler;
      return { display, onConnectionUp: jest.spyOn(handler, 'onConnectionUp') };
    }

    function configureResumeConnection() {
      jest.mocked(HubConnectionBuilder.prototype.build).mockRestore();
      const resumedConnection = new HubConnectionBuilder().withUrl('http://localhost/_blazor').build();
      jest.spyOn(resumedConnection, 'state', 'get').mockReturnValue(HubConnectionState.Connected);
      jest.spyOn(resumedConnection, 'start').mockResolvedValue();
      jest.spyOn(resumedConnection, 'stop').mockResolvedValue();
      jest.spyOn(resumedConnection, 'invoke').mockImplementation(async method => {
        if (method === 'ResumeCircuit') {
          return 'resumed-circuit';
        }
        throw new Error(`Unexpected invocation: ${method}`);
      });
      jest.spyOn(HubConnectionBuilder.prototype, 'build').mockReturnValue(resumedConnection);
      jest.spyOn(connection, 'state', 'get').mockReturnValue(HubConnectionState.Disconnected);
      return resumedConnection;
    }

    test.each([
      ['client', 'disposing'],
      ['client', 'disposed'],
      ['server', 'disposing'],
      ['server', 'disposed'],
    ])('%s pause does not run deferrals while %s', async (entry, state) => {
      await circuit.start();
      const onCircuitPausing = jest.fn(async () => {});
      options.circuitHandlers.push({ onCircuitPausing });
      const disposal = circuit.dispose();
      if (state === 'disposed') {
        await disposal;
      }

      if (entry === 'client') {
        expect(await circuit.pauseCircuit()).toBe(false);
      } else {
        const requestPause = jest.mocked(connection.on).mock.calls.find(([method]) => method === 'JS.RequestPause')?.[1];
        expect(requestPause).toBeDefined();
        await requestPause!();
      }

      await disposal;
      expect(onCircuitPausing).not.toHaveBeenCalled();
      expect(connection.invoke).not.toHaveBeenCalledWith('PauseCircuit');
    });

    test('connection closure without renderer interop still aborts pause deferrals', async () => {
      configureHandler('custom');
      await circuit.start();
      const deferral = Promise.withResolvers<void>();
      let signal: AbortSignal | undefined;
      options.circuitHandlers.push({
        onCircuitPausing: abortSignal => {
          signal = abortSignal;
          return deferral.promise;
        },
      });
      const pausing = circuit.pauseCircuit();
      jest.mocked(rendererInterop.isRendererAttached).mockReturnValue(false);
      jest.mocked(rendererInterop.detachWebRendererInterop).mockImplementation(() => {
        throw new Error('Interop methods are not registered for renderer 1');
      });
      jest.spyOn(connection, 'state', 'get').mockReturnValue(HubConnectionState.Disconnected);

      try {
        expect(() => connectionClosed!()).not.toThrow();
        expect(signal!.aborted).toBe(true);
        expect(rendererInterop.detachWebRendererInterop).not.toHaveBeenCalled();
      } finally {
        deferral.resolve();
        await pausing;
        await circuit.dispose();
      }
    });

    test('disposal detaches renderer interop without waiting for transport close', async () => {
      await circuit.start();
      const entered = Promise.withResolvers<void>();
      const release = Promise.withResolvers<void>();
      const onCircuitClosed = jest.fn();
      options.circuitHandlers.push({ onCircuitClosed });
      jest.mocked(connection.stop).mockImplementation(async () => {
        entered.resolve();
        await release.promise;
        connectionClosed?.();
      });

      const disposal = circuit.dispose();
      await entered.promise;
      try {
        await disposal;
        expect(rendererInterop.detachWebRendererInterop).toHaveBeenCalledWith(WebRendererId.Server);
        expect(onCircuitClosed).toHaveBeenCalledTimes(1);
        expect(fetch).toHaveBeenCalledTimes(1);
        jest.mocked(rendererInterop.detachWebRendererInterop).mockClear();
      } finally {
        release.resolve();
        await Promise.allSettled(jest.mocked(connection.stop).mock.results.map(result => result.value));
      }

      expect(rendererInterop.detachWebRendererInterop).not.toHaveBeenCalled();
      expect(onCircuitClosed).toHaveBeenCalledTimes(1);
    });

    test.each(['connection', 'server'])('disposal cleans up a resume awaiting the %s', async boundary => {
      const { onConnectionUp } = configureHandler('custom');
      await circuit.start();
      expect(await circuit.pauseCircuit()).toBe(true);
      const resumedConnection = configureResumeConnection();
      const entered = Promise.withResolvers<void>();
      const release = Promise.withResolvers<void>();
      if (boundary === 'connection') {
        jest.mocked(resumedConnection.start).mockImplementation(async () => {
          entered.resolve();
          await release.promise;
        });
      } else {
        jest.spyOn(resumedConnection, 'invoke').mockImplementation(async method => {
          expect(method).toBe('ResumeCircuit');
          entered.resolve();
          await release.promise;
          return 'resumed-circuit';
        });
      }
      const onCircuitOpened = jest.fn();
      options.circuitHandlers.push({ onCircuitOpened });

      const resuming = circuit.resume();
      await entered.promise;
      const disposal = circuit.dispose();
      onConnectionUp.mockClear();
      let resumed: Awaited<typeof resuming>;
      try {
        await disposal;
        resumed = await resuming;
        expect(resumed).toBe('retired');
        expect(fetch).toHaveBeenCalledTimes(1);
        expect(resumedConnection.stop).toHaveBeenCalledTimes(boundary === 'server' ? 0 : 1);
      } finally {
        release.resolve();
        await resuming;
      }
      await Promise.allSettled(jest.mocked(resumedConnection.invoke).mock.results.map(result => result.value));

      expect(connection.stop).toHaveBeenCalledTimes(boundary === 'connection' ? 2 : 1);
      expect(resumedConnection.stop).toHaveBeenCalledTimes(1);
      expect(fetch).toHaveBeenCalledTimes(boundary === 'server' ? 2 : 1);
      const body = jest.mocked(fetch).mock.calls.at(-1)?.[1]?.body;
      expect(body instanceof FormData && body.get('circuitId'))
        .toBe(boundary === 'server' ? 'resumed-circuit' : 'test-circuit');
      expect(onCircuitOpened).not.toHaveBeenCalled();
      expect(onConnectionUp).not.toHaveBeenCalled();
      expect(componentManager.onComponentReload).not.toHaveBeenCalled();
      expect(resumed).toBe('retired');
      if (boundary === 'connection') {
        expect(resumedConnection.invoke).not.toHaveBeenCalled();
      }
    });

    test('a retired resume with no response stops its connection after the cleanup deadline', async () => {
      configureHandler('custom');
      await circuit.start();
      expect(await circuit.pauseCircuit()).toBe(true);
      const resumedConnection = configureResumeConnection();
      const entered = Promise.withResolvers<void>();
      const response = Promise.withResolvers<string>();
      jest.mocked(resumedConnection.invoke).mockImplementation(
        async <T = any>(methodName: string, ...args: any[]): Promise<T> => {
            expect(methodName).toBe('ResumeCircuit');
            entered.resolve();
            return await response.promise as T;
        });

      const resuming = circuit.resume();
      await entered.promise;
      jest.useFakeTimers();
      try {
        await circuit.dispose();
        expect(await resuming).toBe('retired');
        expect(resumedConnection.stop).not.toHaveBeenCalled();
        jest.advanceTimersByTime(29_999);
        expect(resumedConnection.stop).not.toHaveBeenCalled();
        jest.advanceTimersByTime(1);
        expect(resumedConnection.stop).toHaveBeenCalledTimes(1);
      } finally {
        response.resolve('');
        await response.promise;
        jest.useRealTimers();
      }
    });

    test.each([
      ['connection', 'success'],
      ['connection', 'failure'],
      ['server', 'success'],
      ['server', 'failure'],
    ])('replacement does not wait for retired resume awaiting %s ending in %s', async (boundary, outcome) => {
      configureHandler('custom');
      await circuit.start();
      expect(await circuit.pauseCircuit()).toBe(true);
      const resumedConnection = configureResumeConnection();
      const entered = Promise.withResolvers<void>();
      const release = Promise.withResolvers<void>();
      const resumeOperation = async () => {
        entered.resolve();
        await release.promise;
        if (outcome === 'failure') {
          throw new Error('Retired resume failed');
        }
      };
      if (boundary === 'connection') {
        jest.mocked(resumedConnection.start).mockImplementation(resumeOperation);
      } else {
          jest.mocked(resumedConnection.invoke).mockImplementation(async <T = any>(methodName: string, ...args: any[]): Promise<T> => {
              expect(methodName).toBe('ResumeCircuit');
              await resumeOperation();
              return 'resumed-circuit' as T;
          });
      }
      let retiredConnectionClosed: ((error?: Error) => void) | undefined;
      jest.spyOn(resumedConnection, 'onclose').mockImplementation(callback => { retiredConnectionClosed = callback; });
      jest.spyOn(resumedConnection, 'on');
      const resuming = Promise.allSettled([circuit.resume()]);
      await entered.promise;
      jest.mocked(resumedConnection.stop).mockImplementation(async () => {
        await release.promise;
        retiredConnectionClosed?.();
      });

      jest.mocked(HubConnectionBuilder.prototype.build).mockRestore();
      const replacementConnection = new HubConnectionBuilder().withUrl('http://localhost/_blazor').build();
      jest.spyOn(replacementConnection, 'state', 'get').mockReturnValue(HubConnectionState.Connected);
      jest.spyOn(replacementConnection, 'start').mockResolvedValue();
      jest.spyOn(replacementConnection, 'stop').mockResolvedValue();
      jest.spyOn(replacementConnection, 'invoke').mockResolvedValue('replacement-circuit');
      jest.spyOn(replacementConnection, 'send').mockResolvedValue();
      jest.spyOn(HubConnectionBuilder.prototype, 'build').mockReturnValue(replacementConnection);
      const onCircuitOpened = jest.fn();
      options.circuitHandlers.push({ onCircuitOpened });
      const disposal = circuit.dispose();
      const replacement = new CircuitManager(componentManager, '', options, logger, new JSEventRegistry());
      const startingReplacement = disposal.then(() => replacement.start());
      let deadline: ReturnType<typeof setTimeout> | undefined;
      const timedOut = new Promise<never>((_, reject) => {
        deadline = setTimeout(() => reject(new Error('Replacement blocked by retired resume startup')), 1000);
      });

      try {
        expect(await Promise.race([startingReplacement, timedOut])).toBe(true);
        expect(await resuming).toEqual([{ status: 'fulfilled', value: 'retired' }]);
        await replacement.updateRootComponents('[]', '');
        expect(replacementConnection.send).toHaveBeenCalledWith('UpdateRootComponents', '[]', '');
        expect(onCircuitOpened).toHaveBeenCalledTimes(1);
        expect(resumedConnection.invoke).toHaveBeenCalledTimes(boundary === 'connection' ? 0 : 1);
        expect(resumedConnection.stop).toHaveBeenCalledTimes(boundary === 'server' ? 0 : 1);
        jest.mocked(rendererInterop.detachWebRendererInterop).mockClear();
        const reportError = jest.mocked(resumedConnection.on).mock.calls.find(([method]) => method === 'JS.Error')?.[1];
        expect(reportError).toBeDefined();
        reportError!('Retired circuit error');
        expect(circuit.didRenderingFail()).toBe(false);
        expect(() => circuit.endInvokeJSFromDotNet(1, true, '[]')).not.toThrow();
      } finally {
        clearTimeout(deadline);
        release.resolve();
        await resuming;
        await startingReplacement;
        await Promise.allSettled(jest.mocked(resumedConnection.stop).mock.results.map(result => result.value));
        await Promise.allSettled(jest.mocked(resumedConnection.invoke).mock.results.map(result => result.value));
        try {
          expect(rendererInterop.detachWebRendererInterop).not.toHaveBeenCalled();
          await replacement.updateRootComponents('[]', '');
          expect(replacementConnection.send).toHaveBeenCalledTimes(2);
          if (boundary === 'server' && outcome === 'success') {
            const body = jest.mocked(fetch).mock.calls.at(-1)?.[1]?.body;
            expect(body instanceof FormData && body.get('circuitId')).toBe('resumed-circuit');
          }
        } finally {
          await replacement.dispose();
        }
      }

      expect(resumedConnection.invoke).toHaveBeenCalledTimes(boundary === 'connection' ? 0 : 1);
      expect(onCircuitOpened).toHaveBeenCalledTimes(1);
      expect(componentManager.onComponentReload).not.toHaveBeenCalled();
    });

    test.each(['connection', 'server'])('a retired reconnect awaiting %s cannot reclaim renderer ownership', async boundary => {
    const { onConnectionUp } = configureHandler('custom');
    await circuit.start();
    connectionClosed!();

    const reconnectConnection = configureResumeConnection();
    const entered = Promise.withResolvers<void>();
    const release = Promise.withResolvers<void>();

    if (boundary === 'connection') {
        jest.mocked(reconnectConnection.start).mockImplementation(async () => {
            entered.resolve();
            await release.promise;
        });
    } else {
        jest.mocked(reconnectConnection.invoke).mockImplementation(
            async <T = any>(methodName: string, ...args: any[]): Promise<T> => {
                expect(methodName).toBe('ConnectCircuit');
                entered.resolve();
                await release.promise;
                return false as T;
            });
    }

    const attach = jest.spyOn(rendererInterop, 'attachWebRendererInterop').mockImplementation(() => {});

    const reconnecting = circuit.reconnect();
    await entered.promise;

    try {
        await circuit.dispose();
        attach.mockClear();
        jest.mocked(rendererInterop.detachWebRendererInterop).mockClear();
    } finally {
        release.resolve();
    }

    expect(await reconnecting).toBe(false);
    expect(attach).not.toHaveBeenCalled();
    expect(rendererInterop.detachWebRendererInterop).not.toHaveBeenCalled();
    expect(onConnectionUp).not.toHaveBeenCalled();
    expect(reconnectConnection.stop).toHaveBeenCalledTimes(1);
});

    test('overlapping reconnects share connection startup and circuit attachment', async () => {
      const { onConnectionUp } = configureHandler('custom');
      await circuit.start();
      connectionClosed!();
      const reconnectConnection = configureResumeConnection();
      const starting = Promise.withResolvers<void>();
      const attaching = Promise.withResolvers<boolean>();
      const entered = Promise.withResolvers<void>();
      jest.mocked(reconnectConnection.start).mockReturnValue(starting.promise);
      jest.mocked(reconnectConnection.invoke).mockImplementation(async <T = any>() => {
        entered.resolve();
        return await attaching.promise as T;
      });
      jest.spyOn(rendererInterop, 'attachWebRendererInterop').mockImplementation(() => {});

      const first = circuit.reconnect();
      const second = circuit.reconnect();
      expect(reconnectConnection.start).toHaveBeenCalledTimes(1);
      starting.resolve();
      await entered.promise;
      let thirdSettled = false;
      const third = circuit.reconnect().then(result => {
        thirdSettled = true;
        return result;
      });
      await Promise.resolve();
      expect(thirdSettled).toBe(false);
      attaching.resolve(true);

      expect(await Promise.all([first, second, third])).toEqual([true, true, true]);
      expect(HubConnectionBuilder.prototype.build).toHaveBeenCalledTimes(1);
      expect(reconnectConnection.invoke).toHaveBeenCalledTimes(1);
      expect(reconnectConnection.invoke).toHaveBeenCalledWith('ConnectCircuit', 'test-circuit');
      expect(onConnectionUp).toHaveBeenCalledTimes(1);
      await circuit.dispose();
    });

    test.each(['reconnect', 'resume'] as const)('a pending %s owns the connection until circuit attachment completes', async entry => {
      const { onConnectionUp } = configureHandler('custom');
      await circuit.start();
      connectionClosed!();
      const reconnectConnection = configureResumeConnection();
      const entered = Promise.withResolvers<void>();
      const attaching = Promise.withResolvers<string | boolean>();
      jest.mocked(reconnectConnection.invoke).mockImplementation(async <T = any>() => {
        entered.resolve();
        return await attaching.promise as T;
      });
      jest.spyOn(rendererInterop, 'attachWebRendererInterop').mockImplementation(() => {});

      const first = circuit[entry]();
      await entered.promise;
      const second = entry === 'reconnect' ? circuit.resume() : circuit.reconnect();
      attaching.resolve(entry === 'reconnect' ? true : 'resumed-circuit');

      expect(await Promise.all([first, second])).toEqual([true, true]);
      expect(reconnectConnection.start).toHaveBeenCalledTimes(1);
      expect(reconnectConnection.invoke).toHaveBeenCalledTimes(1);
      expect(jest.mocked(reconnectConnection.invoke).mock.calls[0][0])
        .toBe(entry === 'reconnect' ? 'ConnectCircuit' : 'ResumeCircuit');
      expect(onConnectionUp).toHaveBeenCalledTimes(1);
      await circuit.dispose();
    });

    test('a resume awaiting disconnection joins a reconnect started during the wait', async () => {
      configureHandler('custom');
      await circuit.start();
      const disconnectEntered = Promise.withResolvers<void>();
      const releaseDisconnect = Promise.withResolvers<void>();
      jest.mocked(connection.stop).mockImplementationOnce(() => {
        disconnectEntered.resolve();
        return releaseDisconnect.promise;
      });
      const pausing = circuit.pauseCircuit();
      await disconnectEntered.promise;
      const resuming = circuit.resume();
      const reconnectConnection = configureResumeConnection();
      const connectEntered = Promise.withResolvers<void>();
      const connected = Promise.withResolvers<boolean>();
      jest.mocked(reconnectConnection.invoke).mockImplementation(async <T = any>() => {
        connectEntered.resolve();
        return await connected.promise as T;
      });

      const reconnecting = circuit.reconnect();
      await connectEntered.promise;
      releaseDisconnect.resolve();
      await pausing;
      expect(reconnectConnection.invoke).toHaveBeenCalledTimes(1);
      connected.resolve(true);

      expect(await Promise.all([resuming, reconnecting])).toEqual([true, true]);
      expect(reconnectConnection.invoke).toHaveBeenCalledTimes(1);
      expect(reconnectConnection.invoke).toHaveBeenCalledWith('ConnectCircuit', 'test-circuit');
      await circuit.dispose();
    });

    test('a resume awaiting disconnection does not reopen a disposing circuit', async () => {
      const { onConnectionUp } = configureHandler('custom');
      await circuit.start();
      const entered = Promise.withResolvers<void>();
      const release = Promise.withResolvers<void>();
      jest.mocked(connection.stop).mockImplementationOnce(async () => {
        entered.resolve();
        await release.promise;
      });
      const pausing = circuit.pauseCircuit();
      await entered.promise;
      const onCircuitOpened = jest.fn();
      options.circuitHandlers.push({ onCircuitOpened });
      jest.mocked(connection.invoke).mockClear();

      const resuming = circuit.resume();
      const disposal = circuit.dispose();
      onConnectionUp.mockClear();
      release.resolve();
      await pausing;
      const resumed = await resuming;
      await disposal;

      expect(connection.invoke).not.toHaveBeenCalled();
      expect(onCircuitOpened).not.toHaveBeenCalled();
      expect(onConnectionUp).not.toHaveBeenCalled();
      expect(componentManager.onComponentReload).not.toHaveBeenCalled();
      expect(resumed).toBe('retired');
    });

    test.each(['rejected', 'throwing'])('a %s resume does not prevent pending disposal', async outcome => {
      const { onConnectionUp } = configureHandler('custom');
      await circuit.start();
      expect(await circuit.pauseCircuit()).toBe(true);
      const resumedConnection = configureResumeConnection();
      const entered = Promise.withResolvers<void>();
      const response = Promise.withResolvers<string>();
      jest.spyOn(resumedConnection, 'invoke').mockImplementation(() => {
        entered.resolve();
        return response.promise;
      });
      const onCircuitOpened = jest.fn();
      options.circuitHandlers.push({ onCircuitOpened });
      const error = new Error('Resume failed');
      const log = jest.spyOn(logger, 'log');

      const resuming = Promise.allSettled([circuit.resume()]);
      await entered.promise;
      const disposal = circuit.dispose();
      onConnectionUp.mockClear();
      let result: Awaited<typeof resuming>;
      try {
        await disposal;
        result = await resuming;
      } finally {
        if (outcome === 'throwing') {
          response.reject(error);
        } else {
          response.resolve('');
        }
      }
      await Promise.allSettled([response.promise]);

      expect(result).toEqual([{ status: 'fulfilled', value: 'retired' }]);
      expect(connection.stop).toHaveBeenCalledTimes(1);
      expect(resumedConnection.stop).toHaveBeenCalledTimes(1);
      expect(fetch).toHaveBeenCalledTimes(1);
      const body = jest.mocked(fetch).mock.calls[0][1]?.body;
      expect(body instanceof FormData && body.get('circuitId')).toBe('test-circuit');
      expect(onCircuitOpened).not.toHaveBeenCalled();
      expect(onConnectionUp).not.toHaveBeenCalled();
      expect(componentManager.onComponentReload).not.toHaveBeenCalled();
      expect(log.mock.calls.filter(([level]) => level === LogLevel.Error)).toEqual([]);
    });

    test('an active resume still reports a genuine invocation failure', async () => {
      configureHandler('custom');
      await circuit.start();
      expect(await circuit.pauseCircuit()).toBe(true);
      const resumedConnection = configureResumeConnection();
      const error = new Error('Resume failed');
      jest.mocked(resumedConnection.invoke).mockRejectedValue(error);
      const log = jest.spyOn(logger, 'log');

      await expect(circuit.resume()).rejects.toBe(error);

      expect(log).toHaveBeenCalledWith(LogLevel.Error, `Failed to resume the circuit: ${error}`);
      await circuit.dispose();
    });

    test('disposal from an opened callback suppresses later resume notifications', async () => {
      const { onConnectionUp } = configureHandler('custom');
      await circuit.start();
      expect(await circuit.pauseCircuit()).toBe(true);
      const resumedConnection = configureResumeConnection();
      let disposal: Promise<void> | undefined;
      const laterOpened = jest.fn();
      options.circuitHandlers.push({
        onCircuitOpened: () => {
          disposal = circuit.dispose();
          onConnectionUp.mockClear();
        },
      }, { onCircuitOpened: laterOpened });

      const resumed = await circuit.resume();
      expect(disposal).toBeDefined();
      await disposal;

      expect(laterOpened).not.toHaveBeenCalled();
      expect(onConnectionUp).not.toHaveBeenCalled();
      expect(componentManager.onComponentReload).not.toHaveBeenCalled();
      expect(resumed).toBe('retired');
      expect(resumedConnection.stop).toHaveBeenCalledTimes(1);
      const body = jest.mocked(fetch).mock.calls[0][1]?.body;
      expect(body instanceof FormData && body.get('circuitId')).toBe('resumed-circuit');
    });

    test('an active resume publishes its new circuit before later disposal', async () => {
      const { onConnectionUp } = configureHandler('custom');
      await circuit.start();
      expect(await circuit.pauseCircuit()).toBe(true);
      const resumedConnection = configureResumeConnection();
      const onCircuitOpened = jest.fn();
      options.circuitHandlers.push({ onCircuitOpened });

      expect(await circuit.resume()).toBe(true);

      expect(onCircuitOpened).toHaveBeenCalledTimes(1);
      expect(onConnectionUp).toHaveBeenCalledTimes(1);
      expect(componentManager.onComponentReload).toHaveBeenCalledWith(WebRendererId.Server);
      await circuit.dispose();
      expect(connection.stop).toHaveBeenCalledTimes(1);
      expect(resumedConnection.stop).toHaveBeenCalledTimes(1);
      const body = jest.mocked(fetch).mock.calls[0][1]?.body;
      expect(body instanceof FormData && body.get('circuitId')).toBe('resumed-circuit');
    });

    test('provides the disposal event target before the first circuit is constructed', () => {
      expect(initialCircuitEvents).toBeInstanceOf(EventTarget);
    });

    test('does not show pause UI or request a pause once disposal starts', async () => {
      const { display } = configureHandler('default');
      await circuit.start();
      jest.mocked(connection.invoke).mockClear();

      const disposal = circuit.dispose();
      const pausing = circuit.pause();
      await disposal;
      const paused = await pausing;

      expect(display.show).not.toHaveBeenCalled();
      expect(connection.invoke).not.toHaveBeenCalled();
      expect(paused).toBe(false);
      expect(await circuit.pause()).toBe(false);
      expect(display.show).not.toHaveBeenCalled();
      expect(connection.invoke).not.toHaveBeenCalled();
    });

    test('does not request a resume or reopen the circuit once disposal starts', async () => {
      configureHandler('default');
      await circuit.start();
      expect(await circuit.pauseCircuit()).toBe(true);
      jest.mocked(connection.invoke).mockClear();
      const onCircuitOpened = jest.fn();
      options.circuitHandlers.push({ onCircuitOpened });

      const disposal = circuit.dispose();
      const resuming = circuit.resume();
      await disposal;
      const resumed = await resuming;

      expect(connection.invoke).not.toHaveBeenCalled();
      expect(onCircuitOpened).not.toHaveBeenCalled();
      expect(resumed).toBe('retired');
      expect(await circuit.resume()).toBe('retired');
      expect(connection.invoke).not.toHaveBeenCalled();
      expect(onCircuitOpened).not.toHaveBeenCalled();
    });

    test('disposal preserves JS replies needed to finish initial circuit startup', async () => {
      const entered = Promise.withResolvers<void>();
      const response = Promise.withResolvers<string>();
      jest.mocked(connection.invoke).mockImplementation(
          async <T = any>(methodName: string, ...args: any[]): Promise<T> => {
            entered.resolve();
            return await response.promise as T;
        });
      const send = jest.spyOn(connection, 'send').mockResolvedValue();
      const starting = circuit.start();
      await entered.promise;
      const disposal = circuit.dispose();
      try {
        circuit.endInvokeJSFromDotNet(1, true, '[]');
        expect(send).toHaveBeenCalledWith('EndInvokeJSFromDotNet', 1, true, '[]');
      } finally {
        response.resolve('test-circuit');
        await starting;
        await disposal;
      }
    });

    test('connection closure does not show reconnect UI while disposal awaits startup', async () => {
      const { display } = configureHandler('default');
      const startup = Promise.withResolvers<void>();
      jest.mocked(connection.start).mockReturnValue(startup.promise);
      const starting = circuit.start();
      const disposal = circuit.dispose();
      try {
        expect(circuit.isDisposedOrDisposing()).toBe(true);
        connectionClosed!(new Error('Connection closed during startup'));

        expect(display.show).not.toHaveBeenCalled();
        expect(display.failed).not.toHaveBeenCalled();
      } finally {
        startup.resolve();
        await starting;
        await disposal;
      }
    });

    test('connection closure after a successful disconnect beacon does not show reconnect UI', async () => {
      const { display } = configureHandler('default');
      await circuit.start();
      const descriptor = Object.getOwnPropertyDescriptor(navigator, 'sendBeacon');
      const sendBeacon = jest.fn(() => true);
      Object.defineProperty(navigator, 'sendBeacon', { configurable: true, value: sendBeacon });
      try {
        circuit.sendDisconnectBeacon();
        expect(sendBeacon).toHaveBeenCalledWith('_blazor/disconnect', expect.any(FormData));
        expect(circuit.isDisposedOrDisposing()).toBe(false);
        connectionClosed!();

        expect(display.show).not.toHaveBeenCalled();
      } finally {
        if (descriptor) {
          Object.defineProperty(navigator, 'sendBeacon', descriptor);
        } else {
          Reflect.deleteProperty(navigator, 'sendBeacon');
        }
      }
    });

    test.each(['default', 'custom'])('disposal retires ordinary reconnect UI without reporting connection up (%s)', async kind => {
      const { display, onConnectionUp } = configureHandler(kind);
      await circuit.start();
      connectionClosed!(new Error('Connection lost'));

      await circuit.dispose();

      expect(onConnectionUp).not.toHaveBeenCalled();
      expect(display.hide).toHaveBeenCalledTimes(kind === 'default' ? 1 : 0);
      if (kind === 'default') {
        expect(display.show).toHaveBeenCalledWith({ type: 'reconnect', remote: false, currentAttempt: 0, secondsToNextAttempt: 0 });
      }
    });

    test.each(['default', 'custom'])('disposal clears an outstanding pause display once (%s)', async kind => {
      const { display, onConnectionUp } = configureHandler(kind);
      await circuit.start();
      expect(await circuit.pauseCircuit()).toBe(true);

      const disposal = circuit.dispose();
      expect(circuit.dispose()).toBe(disposal);
      await disposal;

      expect(onConnectionUp).not.toHaveBeenCalled();
      if (kind === 'default') {
        expect(display.show).toHaveBeenCalledWith({ type: 'pause', remote: false, currentAttempt: 0, secondsToNextAttempt: 0 });
        expect(display.hide).toHaveBeenCalledTimes(1);
      }
    });

    test('paused circuit disposal does not call an unrelated custom handler dispose method', async () => {
      const handler = { onConnectionDown: jest.fn(), onConnectionUp: jest.fn(), dispose: jest.fn() };
      options.reconnectionHandler = handler;
      await circuit.start();
      expect(await circuit.pauseCircuit()).toBe(true);

      await circuit.dispose();

      expect(handler.dispose).not.toHaveBeenCalled();
      expect(handler.onConnectionUp).not.toHaveBeenCalled();
    });

    test.each(['default', 'custom'])('paused circuit cleanup leaves the handler reusable by a replacement (%s)', async kind => {
      const { display, onConnectionUp } = configureHandler(kind);
      await circuit.start();
      expect(await circuit.pauseCircuit()).toBe(true);
      await circuit.dispose();

      const replacement = new CircuitManager(componentManager, '', options, logger, new JSEventRegistry());
      await replacement.start();
      expect(await replacement.pauseCircuit()).toBe(true);
      expect(await replacement.resume()).toBe(true);

      expect(onConnectionUp).toHaveBeenCalledTimes(1);
      if (kind === 'default') {
        expect(display.show).toHaveBeenCalledTimes(2);
        expect(display.hide).toHaveBeenCalledTimes(2);
      }
      await replacement.dispose();
    });

    test.each(['default', 'custom'])('connection loss after resuming does not retain pause UI ownership (%s)', async kind => {
      const { display, onConnectionUp } = configureHandler(kind);
      await circuit.start();
      expect(await circuit.pauseCircuit()).toBe(true);
      expect(await circuit.resume()).toBe(true);
      expect(onConnectionUp).toHaveBeenCalledTimes(1);
      onConnectionUp.mockClear();
      display.hide.mockClear();

      connectionClosed!(new Error('Connection lost after resuming'));
      await circuit.dispose();

      expect(onConnectionUp).not.toHaveBeenCalled();
      expect(display.hide).toHaveBeenCalledTimes(kind === 'default' ? 1 : 0);
      if (kind === 'default') {
        expect(display.show).toHaveBeenLastCalledWith({ type: 'reconnect', remote: false, currentAttempt: 0, secondsToNextAttempt: 0 });
        expect(display.failed).toHaveBeenCalledTimes(1);
      }
    });

    test('publishes retirement once before awaiting startup or creating a replacement', async () => {
      const startup = Promise.withResolvers<void>();
      jest.spyOn(connection, 'start').mockReturnValue(startup.promise);
      const reentrantDisposals: Promise<void>[] = [];
      const disposed = jest.fn(() => { reentrantDisposals.push(circuit.dispose()); });
      circuitEvents.addEventListener('disposed', disposed);
      const starting = circuit.start();
      const disposal = circuit.dispose();
      try {
        expect(circuit.isDisposedOrDisposing()).toBe(true);
        expect(disposed).toHaveBeenCalledTimes(1);
        expect(reentrantDisposals).toEqual([disposal]);
        new CircuitManager(componentManager, '', options, logger, new JSEventRegistry());
      } finally {
        startup.resolve();
        await starting;
        await disposal;
      }
      expect(disposed).toHaveBeenCalledTimes(1);
    });

    test('display cleanup errors are logged without preventing transport disposal or handler reuse', async () => {
      const { display, onConnectionUp } = configureHandler('default');
      const error = new Error('Display cleanup failed');
      display.hide.mockImplementationOnce(() => { throw error; });
      await circuit.start();
      expect(await circuit.pauseCircuit()).toBe(true);
      jest.mocked(connection.stop).mockClear();
      const log = jest.spyOn(logger, 'log');
      const onCircuitClosed = jest.fn();
      options.circuitHandlers.push({ onCircuitClosed });

      const disposal = circuit.dispose();

      expect(circuit.dispose()).toBe(disposal);
      const result = await Promise.allSettled([disposal]);
      expect(connection.stop).toHaveBeenCalledTimes(1);
      expect(fetch).toHaveBeenCalledTimes(1);
      expect(fetch).toHaveBeenCalledWith('_blazor/disconnect', { method: 'POST', body: expect.any(FormData) });
      const body = jest.mocked(fetch).mock.calls[0][1]?.body;
      expect(body instanceof FormData && body.get('circuitId')).toBe('test-circuit');
      expect(onCircuitClosed).toHaveBeenCalledTimes(1);
      expect(log.mock.calls.filter(([level]) => level === LogLevel.Error))
        .toEqual([[LogLevel.Error, `Failed to clean up the paused circuit UI: ${error}`]]);
      expect(result).toEqual([{ status: 'fulfilled', value: undefined }]);
      expect(onConnectionUp).not.toHaveBeenCalled();

      const replacement = new CircuitManager(componentManager, '', options, logger, new JSEventRegistry());
      await replacement.start();
      expect(await replacement.pauseCircuit()).toBe(true);
      expect(display.show).toHaveBeenCalledTimes(2);
      await replacement.dispose();

      expect(display.hide).toHaveBeenCalledTimes(2);
      expect(onConnectionUp).not.toHaveBeenCalled();
    });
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
});
