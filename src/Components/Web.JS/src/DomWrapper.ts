// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import './JSInterop/Microsoft.JSInterop';
import { afterHeadStylesheetTransitions } from './Rendering/HeadStylesheetTransition';

export const domFunctions = {
  focus,
  focusBySelector,
};

function focus(element: HTMLOrSVGElement, preventScroll: boolean): void {
  if (element instanceof HTMLElement) {
    element.focus({ preventScroll });
  } else if (element instanceof SVGElement) {
    if (element.hasAttribute('tabindex')) {
      element.focus({ preventScroll });
    } else {
      throw new Error('Unable to focus an SVG element that does not have a tabindex.');
    }
  } else {
    throw new Error('Unable to focus an invalid element.');
  }
}

let latestSelectorFocus = 0;

function focusBySelector(selector: string) {
  const request = ++latestSelectorFocus;
  const element = document.querySelector(selector) as HTMLElement;
  if (element) {
    // If no explicit tabindex is defined, mark it as programmatically-focusable.
    // This does actually add a new HTML attribute, but it shouldn't interfere with
    // diffing because diffing only deals with the attributes you have in your code.
    if (!element.hasAttribute('tabindex')) {
      element.tabIndex = -1;
    }

    const activeElement = document.activeElement;
    element.focus({ preventScroll: true });
    if (document.activeElement === activeElement && activeElement !== element) {
      const url = location.href;
      const cancellation = new AbortController();
      let focusMoved = false;
      const retryFocus = () => {
        if (request === latestSelectorFocus && !focusMoved && location.href === url && document.activeElement === activeElement && document.querySelector(selector) === element) {
          element.focus({ preventScroll: true });
          if (document.activeElement === activeElement && afterHeadStylesheetTransitions(retryFocus)) {
            return;
          }
        }
        cancellation.abort();
      };
      if (afterHeadStylesheetTransitions(retryFocus)) {
        document.addEventListener('focusin', () => {
          focusMoved = true;
        }, { capture: true, once: true, signal: cancellation.signal });
      }
    }
  }
}
