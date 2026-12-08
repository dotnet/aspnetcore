// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

const registeredLocks = new Map<string, string>();

export const NavigationLock = {
  enableNavigationPrompt,
  disableNavigationPrompt,
};

function onBeforeUnload(event: BeforeUnloadEvent) {
  event.preventDefault();
  // Modern browsers display a confirmation prompt when returnValue is some value other than
  // null or undefined.
  // See: https://developer.mozilla.org/en-US/docs/Web/API/Window/beforeunload_event#compatibility_notes
  event.returnValue = true;
}

function enableNavigationPrompt(id: string, rendererName: string) {
  if (registeredLocks.size === 0) {
    window.addEventListener('beforeunload', onBeforeUnload);
  }

  registeredLocks.set(id, rendererName);
}

function disableNavigationPrompt(id: string) {
  registeredLocks.delete(id);

  if (registeredLocks.size === 0) {
    window.removeEventListener('beforeunload', onBeforeUnload);
  }
}

export function getNavigationPromptIds(rendererName: string): string[] {
  const ids: string[] = [];
  for (const [id, registeredRendererName] of registeredLocks) {
    if (registeredRendererName === rendererName) {
      ids.push(id);
    }
  }

  return ids;
}

export function clearNavigationPrompts(ids: string[]) {
  for (const id of ids) {
    disableNavigationPrompt(id);
  }
}
