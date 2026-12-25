// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { afterEach, describe, expect, jest, test } from '@jest/globals';
import { Blazor } from '../../../src/GlobalExports';
import { DefaultReconnectDisplay } from '../../../src/Platform/Circuits/DefaultReconnectDisplay';

const initialReconnect = Blazor.reconnect;
const initialResumeCircuit = Blazor.resumeCircuit;

describe('DefaultReconnectDisplay retry retirement', () => {
  afterEach(() => {
    Blazor.reconnect = initialReconnect;
    Blazor.resumeCircuit = initialResumeCircuit;
    document.body.replaceChildren();
    jest.restoreAllMocks();
  });

  test.each([
    ['reconnect', 'rejection'],
    ['reconnect', 'exception'],
    ['resume', 'rejection'],
    ['resume', 'exception'],
  ])('hiding invalidates Retry awaiting %s ending in %s', async (boundary, outcome) => {
    const logger = { log: jest.fn() };
    const display = new DefaultReconnectDisplay('reconnect-modal', document, logger);
    const rejected = jest.spyOn(display, 'rejected').mockImplementation(() => {});
    const failed = jest.spyOn(display, 'failed');
    const entered = Promise.withResolvers<void>();
    const pending = Promise.withResolvers<boolean>();
    const waitForResult = () => {
      entered.resolve();
      return pending.promise;
    };
    Blazor.reconnect = jest.fn(boundary === 'reconnect' ? waitForResult : async () => false);
    Blazor.resumeCircuit = jest.fn(boundary === 'resume' ? waitForResult : async () => false);
    display.show({ type: 'reconnect', currentAttempt: 1, secondsToNextAttempt: 0 });
    display.reloadButton.click();
    await entered.promise;

    display.hide();
    display.show({ type: 'pause', remote: false });
    display.update({ type: 'pause', remote: false });
    const status = display.status.innerHTML;
    if (outcome === 'exception') {
      pending.reject(new Error('Retired connection failed'));
    } else {
      pending.resolve(false);
    }
    await pending.promise.catch(() => {});
    await Promise.resolve();

    expect(Blazor.resumeCircuit).toHaveBeenCalledTimes(boundary === 'resume' ? 1 : 0);
    expect(rejected).not.toHaveBeenCalled();
    expect(failed).not.toHaveBeenCalled();
    expect(logger.log).not.toHaveBeenCalled();
    expect(display.status.innerHTML).toBe(status);
    display.hide();
  });

  test('an active Retry still resumes and rejects an unavailable circuit', async () => {
    const display = new DefaultReconnectDisplay('reconnect-modal', document, { log: jest.fn() });
    const rejected = Promise.withResolvers<void>();
    jest.spyOn(display, 'rejected').mockImplementation(() => rejected.resolve());
    Blazor.reconnect = jest.fn(async () => false);
    Blazor.resumeCircuit = jest.fn(async () => false);
    display.show({ type: 'reconnect', currentAttempt: 1, secondsToNextAttempt: 0 });

    display.reloadButton.click();
    await rejected.promise;

    expect(Blazor.reconnect).toHaveBeenCalledTimes(1);
    expect(Blazor.resumeCircuit).toHaveBeenCalledTimes(1);
    display.hide();
  });

  test('hiding removes automatic visibility retries', () => {
    jest.spyOn(document, 'visibilityState', 'get').mockReturnValue('visible');
    const display = new DefaultReconnectDisplay('reconnect-modal', document, { log: jest.fn() });
    Blazor.reconnect = jest.fn(async () => true);
    display.show({ type: 'reconnect', currentAttempt: 1, secondsToNextAttempt: 0 });
    display.failed();

    display.hide();
    document.dispatchEvent(new Event('visibilitychange'));

    expect(Blazor.reconnect).not.toHaveBeenCalled();
  });
});
