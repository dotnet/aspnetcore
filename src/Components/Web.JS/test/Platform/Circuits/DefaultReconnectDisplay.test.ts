// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { describe, test, expect, beforeEach } from '@jest/globals';
import { DefaultReconnectDisplay } from '../../../src/Platform/Circuits/DefaultReconnectDisplay';
import { ConsoleLogger } from '../../../src/Platform/Logging/Loggers';
import { LogLevel } from '../../../src/Platform/Logging/Logger';

describe('DefaultReconnectDisplay pause UI', () => {
  let display: DefaultReconnectDisplay;
  let document: Document;

  beforeEach(() => {
    document = global.document;
    display = new DefaultReconnectDisplay('test-modal', document, new ConsoleLogger(LogLevel.Warning));
  });

  test('disables resume button during pausing', () => {
    display.show({ type: 'pause', remote: false });
    display.update({ type: 'pause', remote: false, paused: false });
    expect(display.resumeButton.style.display).not.toBe('none');
    expect(display.resumeButton.disabled).toBe(true);
    expect(display.status.innerHTML).toContain('Pausing');
  });

  test('enables resume button after pause completes', () => {
    display.show({ type: 'pause', remote: false });
    display.update({ type: 'pause', remote: false, paused: false });
    expect(display.resumeButton.disabled).toBe(true);

    display.update({ type: 'pause', remote: false, paused: true });
    expect(display.resumeButton.disabled).toBe(false);
    expect(display.status.innerHTML).toContain('paused');
  });

  test('shows correct messages during and after pause', () => {
    display.update({ type: 'pause', remote: false, paused: false });
    expect(display.status.innerHTML).toContain('Pausing');

    display.update({ type: 'pause', remote: false, paused: true });
    expect(display.status.innerHTML).toContain('paused');
  });
});

