// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { afterEach, beforeEach, describe, expect, jest, test } from '@jest/globals';
import { Blazor } from '../../../src/GlobalExports';
import { DefaultReconnectionHandler } from '../../../src/Platform/Circuits/DefaultReconnectionHandler';

const initialCircuitEvents = Blazor._internal.circuitEvents;

describe('DefaultReconnectionHandler retirement', () => {
  beforeEach(() => {
    Blazor._internal.circuitEvents = new EventTarget();
    jest.useFakeTimers();
    jest.spyOn(document, 'visibilityState', 'get').mockReturnValue('visible');
  });

  afterEach(() => {
    Blazor._internal.circuitEvents = initialCircuitEvents;
    jest.useRealTimers();
    jest.restoreAllMocks();
  });

  test.each(['reconnect', 'resume'])('retirement ignores a pending %s result and leaves the handler reusable', async boundary => {
    const display = { show: jest.fn(), update: jest.fn(), hide: jest.fn(), failed: jest.fn(), rejected: jest.fn() };
    const logger = { log: jest.fn() };
    const entered = Promise.withResolvers<void>();
    const pending = Promise.withResolvers<boolean>();
    const waitForResult = () => {
      entered.resolve();
      return pending.promise;
    };
    const reconnect = jest.fn(boundary === 'reconnect' ? waitForResult : async () => false);
    const resume = jest.fn(boundary === 'resume' ? waitForResult : async () => false);
    const handler = new DefaultReconnectionHandler(logger, display, reconnect, resume);
    const options = { maxRetries: 1, retryIntervalMilliseconds: 0, dialogId: 'reconnect-modal' };

    handler.onConnectionDown(options);
    await entered.promise;
    Blazor._internal.circuitEvents!.dispatchEvent(new Event('disposed'));
    handler.onConnectionDown(options, undefined, true);
    pending.resolve(false);
    await pending.promise;
    await Promise.resolve();

    expect(display.hide).toHaveBeenCalledTimes(1);
    expect(display.show).toHaveBeenCalledTimes(2);
    expect(resume).toHaveBeenCalledTimes(boundary === 'resume' ? 1 : 0);
    expect(display.rejected).not.toHaveBeenCalled();
    expect(display.failed).not.toHaveBeenCalled();

    handler.onConnectionUp();
    reconnect.mockResolvedValue(false);
    resume.mockResolvedValue(false);
    handler.onConnectionDown(options);
    await jest.runAllTimersAsync();
    expect(display.rejected).toHaveBeenCalledTimes(1);
    handler.onConnectionUp();
  });

  test('retirement ignores a pending reconnect exception', async () => {
    const display = { show: jest.fn(), update: jest.fn(), hide: jest.fn(), failed: jest.fn(), rejected: jest.fn() };
    const logger = { log: jest.fn() };
    const entered = Promise.withResolvers<void>();
    const pending = Promise.withResolvers<boolean>();
    const reconnect = jest.fn(() => {
      entered.resolve();
      return pending.promise;
    });
    const handler = new DefaultReconnectionHandler(logger, display, reconnect, async () => false);
    handler.onConnectionDown({ maxRetries: 1, retryIntervalMilliseconds: 0, dialogId: 'reconnect-modal' });
    await entered.promise;

    Blazor._internal.circuitEvents!.dispatchEvent(new Event('disposed'));
    pending.reject(new Error('Retired connection failed'));
    await pending.promise.catch(() => {});
    await jest.runAllTimersAsync();

    expect(logger.log).not.toHaveBeenCalled();
    expect(display.failed).not.toHaveBeenCalled();
    expect(display.rejected).not.toHaveBeenCalled();
  });

  test('retirement during the retry timer cannot update or fail the hidden display', async () => {
    const display = { show: jest.fn(), update: jest.fn(), hide: jest.fn(), failed: jest.fn(), rejected: jest.fn() };
    const reconnect = jest.fn(async () => false);
    const handler = new DefaultReconnectionHandler({ log: jest.fn() }, display, reconnect, async () => false);
    handler.onConnectionDown({ maxRetries: 1, retryIntervalMilliseconds: 1000, dialogId: 'reconnect-modal' });
    display.update.mockClear();

    Blazor._internal.circuitEvents!.dispatchEvent(new Event('disposed'));
    document.dispatchEvent(new Event('visibilitychange'));
    await jest.runAllTimersAsync();

    expect(display.update).not.toHaveBeenCalled();
    expect(reconnect).not.toHaveBeenCalled();
    expect(display.failed).not.toHaveBeenCalled();
  });
});
