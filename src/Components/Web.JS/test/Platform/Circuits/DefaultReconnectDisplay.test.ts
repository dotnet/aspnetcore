// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { afterEach, describe, expect, jest, test } from '@jest/globals';
import { Blazor } from '../../../src/GlobalExports';
import { DefaultReconnectDisplay } from '../../../src/Platform/Circuits/DefaultReconnectDisplay';
import { ConsoleLogger } from '../../../src/Platform/Logging/Loggers';
import { LogLevel } from '../../../src/Platform/Logging/Logger';

const initialResumeCircuit = Blazor.resumeCircuit;

describe('DefaultReconnectDisplay', () => {
  afterEach(() => {
    Blazor.resumeCircuit = initialResumeCircuit;
    document.body.replaceChildren();
    jest.restoreAllMocks();
  });

  test.each(['rejection', 'exception'])('hiding invalidates a pending Resume action ending in %s', async result => {
    const display = new DefaultReconnectDisplay('reconnect-modal', document, new ConsoleLogger(LogLevel.None));
    const rejected = jest.spyOn(display, 'rejected').mockImplementation(() => {});
    const failed = jest.spyOn(display, 'failed');
    const pendingResume = Promise.withResolvers<boolean>();
    Blazor.resumeCircuit = jest.fn(() => pendingResume.promise);
    display.show({ type: 'pause', remote: false });
    display.update({ type: 'pause', remote: false });

    display.resumeButton.click();
    expect(Blazor.resumeCircuit).toHaveBeenCalledTimes(1);
    display.hide();
    display.show({ type: 'pause', remote: false });
    display.update({ type: 'pause', remote: false });
    const status = display.status.innerHTML;

    if (result === 'rejection') {
      pendingResume.resolve(false);
    } else {
      pendingResume.reject(new Error('Connection closed'));
    }
    await pendingResume.promise.catch(() => {});

    expect(rejected).not.toHaveBeenCalled();
    expect(failed).not.toHaveBeenCalled();
    expect(display.status.innerHTML).toBe(status);

    Blazor.resumeCircuit = jest.fn(async () => false);
    display.resumeButton.click();
    await Promise.resolve();

    expect(rejected).toHaveBeenCalledTimes(1);
  });
});
