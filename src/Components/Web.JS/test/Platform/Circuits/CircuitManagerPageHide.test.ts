// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { expect, jest, test } from '@jest/globals';
import { CircuitManager } from '../../../src/Platform/Circuits/CircuitManager';
import { resolveOptions } from '../../../src/Platform/Circuits/CircuitStartOptions';
import { LogLevel } from '../../../src/Platform/Logging/Logger';
import { ConsoleLogger } from '../../../src/Platform/Logging/Loggers';
import { JSEventRegistry } from '../../../src/Services/JSEventRegistry';

test('ignores JS interop completion after non-persisted pagehide with a queued disconnect beacon', () => {
  const sendBeacon = jest.fn(() => true);
  const originalSendBeacon = Object.getOwnPropertyDescriptor(navigator, 'sendBeacon');
  Object.defineProperty(navigator, 'sendBeacon', { configurable: true, value: sendBeacon });

  try {
    const circuit = new CircuitManager(
      { initialComponents: [], resolveRootComponent: () => { throw new Error('Unexpected root component lookup.'); } },
      '',
      resolveOptions({}),
      new ConsoleLogger(LogLevel.None),
      new JSEventRegistry());

    circuit.onPageHide(new PageTransitionEvent('pagehide', { persisted: false }));

    expect(sendBeacon).toHaveBeenCalledTimes(1);
    expect(() => circuit.endInvokeJSFromDotNet(1, false, '[1,false,"Import canceled"]')).not.toThrow();
  } finally {
    if (originalSendBeacon) {
      Object.defineProperty(navigator, 'sendBeacon', originalSendBeacon);
    } else {
      Reflect.deleteProperty(navigator, 'sendBeacon');
    }
  }
});
