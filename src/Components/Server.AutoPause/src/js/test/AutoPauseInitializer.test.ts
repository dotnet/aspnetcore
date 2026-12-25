// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { beforeWebStart, afterWebStarted, beforeServerStart, afterServerStarted } from '../autopause.lib.module';
import { BlazorActivityHost } from '../AutoPauseManager';
import { jest } from '@jest/globals';

type ActivityHandler = (ev: { busy: boolean }) => void;

interface TrackingBlazor extends BlazorActivityHost, Record<string, unknown> {
  added: ActivityHandler[];
  removed: ActivityHandler[];
}

function createBlazor(): TrackingBlazor {
  const added: ActivityHandler[] = [];
  const removed: ActivityHandler[] = [];
  return {
    added,
    removed,
    pauseCircuit: () => Promise.resolve(true),
    resumeCircuit: () => Promise.resolve(true),
    addEventListener: (_type, handler) => { added.push(handler); },
    removeEventListener: (_type, handler) => { removed.push(handler); },
  } as TrackingBlazor;
}

function enable(blazor: TrackingBlazor): void {
  beforeWebStart({ circuit: { autoPauseEnabled: true, autoPauseHiddenDelayMilliseconds: 100 } });
  afterWebStarted(blazor);
}

describe('autopause initializer', () => {
  it('afterWebStarted starts the manager when enabled', () => {
    const blazor = createBlazor();
    enable(blazor);
    expect(blazor.added).toHaveLength(1);
  });

  it('afterWebStarted does not start when config is disabled', () => {
    const blazor = createBlazor();
    beforeWebStart({ circuit: { autoPauseEnabled: false, autoPauseHiddenDelayMilliseconds: 100 } });
    afterWebStarted(blazor);
    expect(blazor.added).toHaveLength(0);
  });

  it('afterWebStarted does not start when config is absent', () => {
    const blazor = createBlazor();
    beforeWebStart({ circuit: {} });
    afterWebStarted(blazor);
    expect(blazor.added).toHaveLength(0);
  });

  it('does not expose any package-specific global on blazor', () => {
    const blazor = createBlazor();
    enable(blazor);
    // The single public API is the framework's CircuitHandler.onCircuitPausing; the package adds nothing.
    expect(blazor.autoPause).toBeUndefined();
  });

  it('a second afterWebStarted disposes the previous manager so listeners do not accumulate', () => {
    const blazor = createBlazor();
    enable(blazor);
    expect(blazor.added).toHaveLength(1);
    expect(blazor.removed).toHaveLength(0);

    // A fresh afterWebStarted must tear down the prior instance, detaching its
    // circuitactivitychanged listener before attaching the new one.
    afterWebStarted(blazor);
    expect(blazor.removed).toEqual([blazor.added[0]]);
    expect(blazor.added).toHaveLength(2);
  });

  it('a disabled second afterWebStarted disposes the previous manager', () => {
    const blazor = createBlazor();
    enable(blazor);
    expect(blazor.added).toHaveLength(1);

    // Restart with auto-pause now disabled: the prior manager must still be torn down so
    // its listeners cannot pause/resume the new circuit unexpectedly.
    beforeWebStart({ circuit: { autoPauseEnabled: false } });
    afterWebStarted(blazor);
    expect(blazor.removed).toEqual([blazor.added[0]]);
  });

  it('a config-less server start does not disable auto-pause configured by the web start', () => {
    // Regression: in a Blazor Web app the initializer runs once per runtime start. The
    // server-emitted config is merged only into the web start options, so the server
    // start path carries no auto-pause keys. It must not clobber the config nor leave the
    // circuit without a running manager.
    const blazor = createBlazor();
    beforeWebStart({ circuit: { autoPauseEnabled: true, autoPauseHiddenDelayMilliseconds: 100 } });
    afterWebStarted(blazor);
    expect(blazor.added).toHaveLength(1);

    // The server runtime start (no merged config) must keep auto-pause active.
    beforeServerStart({ circuit: undefined });
    afterServerStarted(blazor);

    // The latest manager is still attached (the prior one was replaced, not removed-without-replacement).
    const attached = blazor.added.filter(h => !blazor.removed.includes(h));
    expect(attached).toHaveLength(1);
  });

  it('server start reads auto-pause configuration discovered during enhanced navigation', () => {
    const blazor = createBlazor();

    beforeWebStart({ circuit: { autoPauseEnabled: false } });
    afterWebStarted(blazor);
    expect(blazor.added).toHaveLength(0);

    beforeServerStart({ autoPauseEnabled: true, autoPauseHiddenDelayMilliseconds: 100 });
    afterServerStarted(blazor);
    expect(blazor.added).toHaveLength(1);
  });

  it('retries a rejected resume after normal circuit-closed callbacks', async () => {
    // Resume raises onCircuitClosed too; it must not invalidate disposal-version bookkeeping.
    jest.useFakeTimers();
    const blazor = createBlazor();
    const circuitHandlers: Array<{ onCircuitClosed?: () => void }> = [];
    let resumeAttempts = 0;
    blazor.resumeCircuit = async () => {
      resumeAttempts++;
      circuitHandlers.forEach(handler => handler.onCircuitClosed?.());
      return false;
    };
    const setVisibility = (state: 'visible' | 'hidden') => {
      Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => state });
      document.dispatchEvent(new Event('visibilitychange'));
    };
    try {
      setVisibility('visible');
      beforeServerStart({ autoPauseEnabled: true, autoPauseHiddenDelayMilliseconds: 100, circuitHandlers });
      afterServerStarted(blazor);
      setVisibility('hidden');
      await jest.advanceTimersByTimeAsync(100);
      setVisibility('visible');
      await jest.advanceTimersByTimeAsync(0);
      expect(resumeAttempts).toBe(1);

      setVisibility('hidden');
      await jest.advanceTimersByTimeAsync(10);
      setVisibility('visible');
      await jest.advanceTimersByTimeAsync(0);
      expect(resumeAttempts).toBe(2);
    } finally {
      beforeServerStart({ autoPauseEnabled: false });
      afterServerStarted(blazor);
      setVisibility('visible');
      jest.useRealTimers();
    }
  });
});
