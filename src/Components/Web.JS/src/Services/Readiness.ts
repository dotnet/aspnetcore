// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { IBlazor } from '../GlobalExports';

// Reports the work that Blazor still has to do before users can interact with the page: starting, loading the
// document, an enhanced navigation, and interactive root components that their renderer hasn't rendered yet. It's an
// internal contract with Microsoft.AspNetCore.Components.Testing, whose waits let tests interact with a page only once
// it's ready, because Blazor drops the events of elements that no attached interactive renderer has rendered.

export type PendingWorkKind = 'start' | 'document' | 'navigation' | 'component';

export interface PendingWork {
  kind: PendingWorkKind;
  description: string;
}

export interface Readiness {
  getPendingWork(): PendingWork[];
  isInteractive(node: Node): boolean;
  addListener(listener: () => void): void;
  removeListener(listener: () => void): void;
}

const pendingWorkSources: (() => PendingWork[])[] = [];
const listeners = new Set<() => void>();
let isNotificationQueued = false;

export function addPendingWorkSource(source: () => PendingWork[]): void {
  pendingWorkSources.push(source);
}

// Called wherever the pending work may have changed. Listeners run once, after the current task's synchronous work, so
// that they see the state after a whole operation, such as a .NET call that attaches and renders several root
// components.
export function notifyReadinessChanged(): void {
  if (listeners.size === 0 || isNotificationQueued) {
    return;
  }

  isNotificationQueued = true;
  queueMicrotask(() => {
    isNotificationQueued = false;
    for (const listener of Array.from(listeners)) {
      listener();
    }
  });
}

// The boot scripts pass the check for interactive nodes, so that this module doesn't depend on the renderer.
export function attachReadiness(blazor: IBlazor, isInteractive: (node: Node) => boolean): void {
  blazor._internal.readiness = {
    getPendingWork: () => pendingWorkSources.flatMap(source => source()),
    isInteractive,
    addListener: listener => listeners.add(listener),
    removeListener: listener => listeners.delete(listener),
  };
}
