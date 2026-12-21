 // Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { synchronizeDomContent } from '../Rendering/DomMerging/DomSync';
import { synchronizeAttributes } from '../Rendering/DomMerging/AttributeSync';
import { attachProgrammaticEnhancedNavigationHandler, handleClickForNavigationInterception, hasInteractiveRouter, isForSamePath, notifyEnhancedNavigationListeners, performScrollToElementOnTheSamePage, isSamePageWithHash } from './NavigationUtils';
import { scheduleScrollReset, ScrollResetSchedule } from '../Rendering/Renderer';
import { showErrorNotification } from '../BootErrors';

/*
In effect, we have two separate client-side navigation mechanisms:

[1] Interactive client-side routing. This is the traditional Blazor Server/WebAssembly navigation mechanism for SPAs.
    It is enabled whenever you have a <Router/> rendering as interactive. This intercepts all navigation within the
    base href URI space and tries to display a corresponding [Route] component or the NotFoundContent.
[2] Progressively-enhanced navigation. This is a new mechanism in .NET 8 and is only relevant for multi-page apps.
    It is enabled when you load blazor.web.js and don't have an interactive <Router/>. This intercepts navigation within
    the base href URI space and tries to load it via a `fetch` request and DOM syncing.

Only one of these can be enabled at a time, otherwise both would be trying to intercept click/popstate and act on them.
In fact even if we made the event handlers able to coexist, the two together would still not produce useful behaviors because
[1] implies you have a <Router/>, and that will try to supply UI content for all pages or NotFoundContent if the URL doesn't
match a [Route] component, so there would be nothing left for [2] to handle.

So, whenever [1] is enabled, we automatically disable [2].

However, a single site can use both [1] and [2] on different URLs.
 - You can navigate from [1] to [2] by setting up the interactive <Router/> not to know about any [Route] components in your MPA,
   and so it will fall back on a full-page load to get from the SPA URLs to the MPA URLs.
 - You can navigate from [2] to [1] in that it just works by default. A <Router/> can be added dynamically and will then take
   over and disable [2].

Note that we don't reference NavigationManager.ts from NavigationEnhancement.ts or vice-versa. This is to ensure we could produce
different bundles that only contain minimal content.
*/

const acceptHeader = 'text/html; blazor-enhanced-nav=on';

let currentEnhancedNavigationAbortController: AbortController | null;
let navigationEnhancementCallbacks: NavigationEnhancementCallbacks;
let performingEnhancedPageLoad: boolean;
let rootComponentActivationAllowed = true;

// This gets initialized to the current URL when we load.
// After that, it gets updated every time we successfully complete a navigation.
let currentContentUrl = location.href;

export interface NavigationEnhancementCallbacks {
  enhancedNavigationStarted: () => void;
  beforeDomUpdate: (source: Node) => void;
  isDomPreservationDisabled: () => boolean;
  documentUpdated: () => void;
  enhancedNavigationCompleted: (allowRootComponentActivation: boolean) => void;
}

export function isPageLoading() {
  return performingEnhancedPageLoad || document.readyState === 'loading';
}

export function isRootComponentActivationAllowed() {
  return rootComponentActivationAllowed;
}

export function hasNeverStartedAnyEnhancedPageLoad() {
  return !currentEnhancedNavigationAbortController;
}

export function attachProgressivelyEnhancedNavigationListener(callbacks: NavigationEnhancementCallbacks) {
  navigationEnhancementCallbacks = callbacks;
  document.addEventListener('click', onDocumentClick);
  document.addEventListener('submit', onDocumentSubmit);
  window.addEventListener('popstate', onPopState);

  updateProgrammaticEnhancedNavigationHandler();
}

export function updateProgrammaticEnhancedNavigationHandler() {
  attachProgrammaticEnhancedNavigationHandler(navigationEnhancementCallbacks.isDomPreservationDisabled() ? undefined : performProgrammaticEnhancedNavigation);
}

export function detachProgressivelyEnhancedNavigationListener() {
  document.removeEventListener('click', onDocumentClick);
  document.removeEventListener('submit', onDocumentSubmit);
  window.removeEventListener('popstate', onPopState);
}

function performProgrammaticEnhancedNavigation(absoluteInternalHref: string, replace: boolean) : void {
  const originalLocation = location.href;

  if (replace) {
    history.replaceState(null, /* ignored title */ '', absoluteInternalHref);
  } else {
    history.pushState(null, /* ignored title */ '', absoluteInternalHref);
  }

  if (!isForSamePath(absoluteInternalHref, originalLocation)) {
    scheduleScrollReset(ScrollResetSchedule.AfterDocumentUpdate);
  }

  performEnhancedPageLoad(absoluteInternalHref, /* interceptedLink */ false);
}

function onDocumentClick(event: MouseEvent) {
  if (hasInteractiveRouter() || navigationEnhancementCallbacks.isDomPreservationDisabled()) {
    return;
  }

  if (event.target instanceof Element && !enhancedNavigationIsEnabledForElement(event.target)) {
    return;
  }

  handleClickForNavigationInterception(event, absoluteInternalHref => {
    const originalLocation = location.href;

    const shouldScrollToHash = isSamePageWithHash(originalLocation, absoluteInternalHref);
    history.pushState(null, /* ignored title */ '', absoluteInternalHref);

    if (shouldScrollToHash) {
      performScrollToElementOnTheSamePage(absoluteInternalHref);
    } else {
      const isSelfNavigation = isForSamePath(absoluteInternalHref, originalLocation);
      performEnhancedPageLoad(absoluteInternalHref, /* interceptedLink */ true);
      if (!isSelfNavigation) {
        scheduleScrollReset(ScrollResetSchedule.AfterDocumentUpdate);
      }
    }
  });
}

function onPopState(state: PopStateEvent) {
  if (hasInteractiveRouter()) {
    return;
  }

  if (state.state == null && isSamePageWithHash(currentContentUrl, location.href)) {
    currentContentUrl = location.href;
    return;
  }

  if (navigationEnhancementCallbacks.isDomPreservationDisabled()) {
    if (!hasNeverStartedAnyEnhancedPageLoad()) {
      location.reload();
    }
    return;
  }

  // load the new page
  performEnhancedPageLoad(location.href, /* interceptedLink */ false);
}

function onDocumentSubmit(event: SubmitEvent) {
  if (hasInteractiveRouter() || event.defaultPrevented || navigationEnhancementCallbacks.isDomPreservationDisabled()) {
    return;
  }

  // We need to be careful not to interfere with existing interactive forms. As it happens, EventDelegator always
  // uses a capturing event handler for 'submit', so it will necessarily run before this handler, and so we won't
  // even get here if there's an interactive submit (because it will have set defaultPrevented which we check above).
  // However if we ever change that, we would need to change this code to integrate properly with EventDelegator
  // to make sure this handler only ever runs after interactive handlers.
  const formElem = event.target;
  if (formElem instanceof HTMLFormElement) {
    if (!enhancedNavigationIsEnabledForForm(formElem)) {
      return;
    }

    const method = event.submitter?.getAttribute('formmethod') || formElem.method;
    if (method.toLowerCase() === 'dialog') {
      console.warn('A form cannot be enhanced when its method is "dialog".');
      return;
    }

    const target = event.submitter?.getAttribute('formtarget') || formElem.target;
    if (target !== '' && target !== '_self') {
      console.warn('A form cannot be enhanced when its target is different from the default value "_self".');
      return;
    }

    event.preventDefault();

    const url = new URL(event.submitter?.getAttribute('formaction') || formElem.action, document.baseURI);
    const fetchOptions: RequestInit = { method: method};
    const formData = new FormData(formElem);

    const submitterName = event.submitter?.getAttribute('name');
    const submitterValue = event.submitter?.getAttribute('value');
    if (submitterName && submitterValue) {
      formData.append(submitterName, submitterValue);
    }

    const urlSearchParams = new URLSearchParams(formData as any).toString();
    if (fetchOptions.method?.toLowerCase() === 'get') { // method may be any case, e.g., 'GET', 'get', or 'GeT'
      url.search = urlSearchParams;

      // For forms with method=get, we need to push a URL history entry equivalent to how it
      // would be pushed for a native <form method=get> submission. This is also equivalent to
      // how we push a URL history entry before starting enhanced page load on an <a> click.
      history.pushState(null, /* ignored title */ '', url.toString());
    } else {
      // Setting request body and content-type header depending on enctype
      const enctype = event.submitter?.getAttribute('formenctype') || formElem.enctype;
      if (enctype === 'multipart/form-data') {
        // Content-Type header will be set to 'multipart/form-data'
        fetchOptions.body = formData;
      } else {
        fetchOptions.body = urlSearchParams;
        fetchOptions.headers = {
          'content-type': enctype,
          // Setting Accept header here as well so it wouldn't be lost when coping headers
          'accept': acceptHeader,
        };
      }
    }

    performEnhancedPageLoad(url.toString(), /* interceptedLink */ false, fetchOptions, undefined, true, true).catch(error => {
      console.error(error);
      showErrorNotification();
    });
  }
}

export async function performEnhancedPageLoad(internalDestinationHref: string, interceptedLink: boolean, fetchOptions?: RequestInit, treatAsRedirectionFromMethod?: 'get' | 'post', changeUrl = true, suppressErrorIfSuperseded = false) {
  performingEnhancedPageLoad = true;

  // First, stop any preceding enhanced page load
  currentEnhancedNavigationAbortController?.abort();

  const abortController = new AbortController();
  currentEnhancedNavigationAbortController = abortController;

  // Notify any interactive runtimes that an enhanced navigation is starting
  notifyEnhancedNavigationListeners(internalDestinationHref, interceptedLink);
  if (currentEnhancedNavigationAbortController !== abortController || abortController.signal.aborted) {
    return;
  }

  // Notify handlers that enhanced navigation is starting
  navigationEnhancementCallbacks.enhancedNavigationStarted();
  if (currentEnhancedNavigationAbortController !== abortController || abortController.signal.aborted) {
    return;
  }

  // Now request the new page via fetch, and a special header that tells the server we want it to inject
  // framing boundaries to distinguish the initial document and each subsequent streaming SSR update.
  const abortSignal = abortController.signal;
  const responsePromise = fetch(internalDestinationHref, Object.assign(<RequestInit>{
    signal: abortSignal,
    mode: 'no-cors', // If there's a redirection to an external origin, even if it enables CORS, we don't want to receive its content and patch it into our DOM on this origin
    headers: {
      // Because of no-cors, we can only send CORS-safelisted headers, so communicate the info about
      // enhanced nav as a MIME type parameter
      'accept': acceptHeader,
    },
  }, fetchOptions));
  const isGetRequest = !fetchOptions?.method || fetchOptions.method.toLowerCase() === 'get';
  let shouldAppendHistoryEntry = changeUrl && treatAsRedirectionFromMethod === 'post';
  let response: Response;
  try {
    response = await responsePromise;
  } catch (ex) {
    handleEnhancedNavigationFailure(ex, internalDestinationHref, isGetRequest, abortController, true, shouldAppendHistoryEntry, changeUrl, suppressErrorIfSuperseded);
    return;
  }

  let isNonRedirectedPostToADifferentUrlMessage: string | null = null;
  const responseBodyPromise = getResponsePartsWithFraming(
    response,
    (response, initialContent) => {
      const isSuccessResponse = response.status >= 200 && response.status < 300;

      // For true 301/302/etc redirections to external URLs, we'll receive an opaque response
      // (even if it has CORS enabled, since we passed no-cors), and the browser won't disclose
      // the target URL to JS code. We must therefore retry as a non-enhanced-nav page load to reach
      // the destination. This also has the benefit that we can be certain not to introduce content
      // from an external origin into the DOM here.
      if (response.type === 'opaque') {
        if (isGetRequest) {
          retryEnhancedNavAsFullPageLoad(internalDestinationHref);
          return;
        } else {
          throw new Error('Enhanced navigation does not support making a non-GET request to an endpoint that redirects to an external origin. Avoid enabling enhanced navigation for form posts that may perform external redirections.');
        }
      }

      if (isSuccessResponse && response.headers.get('blazor-enhanced-nav') !== 'allow') {
        // This appears to be a non-Blazor-Endpoint success response. We don't want to use enhanced nav
        // because the content we receive is not designed to be patched into an existing frame,
        // and may be incompatible with the Blazor JS that's already here.
        // The reason we don't apply the same logic for non-success responses is that:
        //  - We don't want to retry as then developers will get double-failures in logs
        //  - We really want to show error pages to avoid losing vital debugging info
        // ... and since error pages can be considered terminally fatal, we don't have to worry about
        // whether the page has complex client-side behaviors that are incompatible with our JS.
        if (isGetRequest) {
          retryEnhancedNavAsFullPageLoad(internalDestinationHref);
          return;
        } else {
          throw new Error('Enhanced navigation does not support making a non-GET request to a non-Blazor endpoint. Avoid enabling enhanced navigation for forms that post to a non-Blazor endpoint.');
        }
      }

      // For 301/302/etc redirections to internal URLs, the browser will already have followed the chain of redirections
      // to the end, and given us the final content. We do still need to update the current URL to match the final location,
      // then let the rest of enhanced nav logic run to patch the new content into the DOM.
      if (changeUrl && (response.redirected || treatAsRedirectionFromMethod)) {
        const treatAsGet = treatAsRedirectionFromMethod ? (treatAsRedirectionFromMethod === 'get') : isGetRequest;
        if (treatAsGet) {
          // For gets, the intermediate (redirecting) URL is already in the address bar, so we have to use 'replace'
          // so that 'back' would go to the page before the redirection
          history.replaceState(null, '', response.url);
        } else {
          // For non-gets, we're still on the source page, so need to append a whole new history entry
          if (response.url !== location.href) {
            history.pushState(null, '', response.url);
          }
        }
        internalDestinationHref = response.url;
        shouldAppendHistoryEntry = false;
      }

      // For enhanced nav redirecting to an external URL, we'll get a special Blazor-specific redirection command
      const externalRedirectionUrl = response.headers.get('blazor-enhanced-nav-redirect-location');
      if (changeUrl && externalRedirectionUrl) {
        location.replace(externalRedirectionUrl);
        return;
      }

      if (changeUrl && !response.redirected && !isGetRequest && isSuccessResponse) {
        // If this is the result of a form post that didn't trigger a redirection.
        if (!isForSamePath(response.url, currentContentUrl)) {
          // In this case we don't want to push the currentContentUrl to the history stack because we don't know if this is a location
          // we can navigate back to (as we don't know if the location supports GET) and we are not able to replicate the Resubmit form?
          // browser behavior.
          // The only case where this is acceptable is when the last content URL, is the same as the URL for the form we posted to.
          isNonRedirectedPostToADifferentUrlMessage = `Cannot perform enhanced form submission that changes the URL (except via a redirection), because then back/forward would not work. Either remove this form's 'action' attribute, or change its method to 'get', or do not mark it as enhanced.\nOld URL: ${location.href}\nNew URL: ${response.url}`;
        } else {
          if (location.href !== currentContentUrl) {
            // The url on the browser might be out of data, so push an entry to the stack to update the url in place.
            history.pushState(null, '', currentContentUrl);
          }
        }
      }

      // Set the currentContentUrl to the location of the last completed navigation.
      if (changeUrl) {
        currentContentUrl = response.url;
      }

      const responseContentType = response.headers.get('content-type');
      if (responseContentType?.startsWith('text/html') && initialContent) {
        // For HTML responses, regardless of the status code, display it
        const parsedHtml = new DOMParser().parseFromString(initialContent, 'text/html');
        navigationEnhancementCallbacks.beforeDomUpdate(parsedHtml);
        rootComponentActivationAllowed = false;
        if (navigationEnhancementCallbacks.isDomPreservationDisabled()) {
          if (isGetRequest) {
            retryEnhancedNavAsFullPageLoad(internalDestinationHref, /* warn */ false);
            return;
          }

          synchronizeAttributes(document.documentElement, parsedHtml.documentElement);
          synchronizeDomContent(document.documentElement, parsedHtml.documentElement, /* preserveExisting */ false);
          replaceDocumentLevelComments(parsedHtml);
        } else {
          synchronizeDomContent(document, parsedHtml);
        }
        navigationEnhancementCallbacks.documentUpdated();
      } else if (responseContentType?.startsWith('text/') && initialContent) {
        // For any other text-based content, we'll just display it, because that's what
        // would happen if this was a non-enhanced request.
        replaceDocumentWithPlainText(initialContent);
      } else if (!isSuccessResponse && !initialContent) {
        // For any non-success response that has no content at all, make up our own error UI
        replaceDocumentWithPlainText(`Error: ${response.status} ${response.statusText}`);
      } else {
        // For any other response, it's not HTML and we don't know what to do. It might be plain text,
        // or an image, or something else.
        if (isGetRequest) {
          // If it's a get request, we'll trust that it's idempotent and cheap enough to request
          // a second time, so we can fall back on a full reload.
          retryEnhancedNavAsFullPageLoad(internalDestinationHref);
        } else {
          // For non-get requests, we can't safely re-request, so just treat it as an error
          replaceDocumentWithPlainText(`Error: ${fetchOptions.method} request to ${internalDestinationHref} returned non-HTML content of type ${responseContentType || 'unspecified'}.`);
        }
      }
    },
    (streamingElementMarkup) => {
      rootComponentActivationAllowed = false;
      const fragment = document.createRange().createContextualFragment(streamingElementMarkup);
      while (fragment.firstChild) {
        document.body.appendChild(fragment.firstChild);
      }
    }
  );

  try {
    await responseBodyPromise;
  } catch (ex) {
    const isResponseReadFailure = ex instanceof ResponseReadError;
    const originalError = isResponseReadFailure ? ex.cause : ex;
    handleEnhancedNavigationFailure(originalError, internalDestinationHref, isGetRequest, abortController, isResponseReadFailure, shouldAppendHistoryEntry, changeUrl, suppressErrorIfSuperseded);
    return;
  }

  if (!abortSignal.aborted) {
    // The whole response including any streaming SSR is now finished, and it was not aborted (no other navigation
    // has since started). So finally, recreate the native "scroll to hash" behavior.
    const hashPosition = internalDestinationHref.indexOf('#');
    if (hashPosition >= 0) {
      const hash = internalDestinationHref.substring(hashPosition + 1);
      const targetElem = document.getElementById(hash);
      targetElem?.scrollIntoView();
    }

    performingEnhancedPageLoad = false;
    rootComponentActivationAllowed = true;
    navigationEnhancementCallbacks.enhancedNavigationCompleted(true);

    // For non-GET requests, the destination has to be the same URL you're already on, or result in a redirection
    // (post/redirect/get). You're not allowed to POST to a different URL without redirecting, because then back/forwards
    // won't work - we can't recreate the "Resubmit form?" behavior.
    // See https://github.com/dotnet/aspnetcore/issues/50945
    // The reason we delay throwing until after SSR completes is that SSR might include a redirection signal. If we get
    // here without navigating away, it's an error.
    if (isNonRedirectedPostToADifferentUrlMessage) {
      throw new Error(isNonRedirectedPostToADifferentUrlMessage);
    }
  }
}

function handleEnhancedNavigationFailure(ex: unknown, internalDestinationHref: string, isGetRequest: boolean, abortController: AbortController, isResponseReadFailure: boolean, shouldAppendHistoryEntry: boolean, changeUrl: boolean, suppressErrorIfSuperseded: boolean) {
  if (isResponseReadFailure && (ex as Error | null)?.name === 'AbortError' && abortController.signal.aborted) {
    return;
  }

  const contentOnlyRetryKey = changeUrl ? undefined : JSON.stringify([location.href, internalDestinationHref]);
  if (isResponseReadFailure && isGetRequest && currentEnhancedNavigationAbortController === abortController
      && (contentOnlyRetryKey === undefined || history.state?._enhancedNavigationRetry !== contentOnlyRetryKey)) {
    const locationBeforeCompletion = location.href;
    let nativeNavigationStarted = false;
    const onBeforeUnload = () => {
      nativeNavigationStarted = true;
    };
    window.addEventListener('beforeunload', onBeforeUnload);
    // Keep new roots inactive while the incomplete document is awaiting replacement.
    try {
      navigationEnhancementCallbacks.enhancedNavigationCompleted(false);
    } finally {
      // Give native navigation scheduled by an enhancednavigationend listener a chance to start.
      let retryScheduled = false;
      const retry = () => {
        if (retryScheduled) {
          return;
        }
        retryScheduled = true;
        cancelAnimationFrame(animationFrameId);
        window.removeEventListener('beforeunload', onBeforeUnload);
        if (!nativeNavigationStarted && currentEnhancedNavigationAbortController === abortController && !abortController.signal.aborted) {
          if (changeUrl && location.href !== locationBeforeCompletion) {
            internalDestinationHref = location.href;
          }

          if (shouldAppendHistoryEntry && location.href !== internalDestinationHref) {
            history.pushState(null, '', internalDestinationHref);
          }

          if (contentOnlyRetryKey !== undefined) {
            history.replaceState({ ...history.state, _enhancedNavigationRetry: contentOnlyRetryKey }, '', location.href);
          }
          retryEnhancedNavAsFullPageLoad(internalDestinationHref, /* warn */ true, changeUrl);
        }
      };
      const animationFrameId = requestAnimationFrame(retry);
      window.setTimeout(retry, 100);
    }
    return;
  }

  if (currentEnhancedNavigationAbortController === abortController) {
    performingEnhancedPageLoad = false;
    if (isResponseReadFailure && isGetRequest && contentOnlyRetryKey !== undefined) {
      // The streamed not-found content could not be recovered by reloading this history entry.
      rootComponentActivationAllowed = false;
    }
    try {
      navigationEnhancementCallbacks.enhancedNavigationCompleted(rootComponentActivationAllowed);
    } catch (completionError) {
      // A completion listener must not replace the original failure.
      console.error(completionError);
      throw ex;
    }
    if (isResponseReadFailure && suppressErrorIfSuperseded && currentEnhancedNavigationAbortController !== abortController) {
      // The completion listener replaced this navigation; do not report its stale transport failure on the new page.
      return;
    }
  }

  throw ex;
}

async function getResponsePartsWithFraming(response: Response, onInitialDocument: (response: Response, initialDocumentText: string) => void, onStreamingElement: (streamingElementMarkup) => void) {
  if (!response.body) { // Not sure how this can happen, but the TypeScript annotations suggest it can
    onInitialDocument(response, '');
    return;
  }

  const frameBoundary = response.headers.get('ssr-framing');
  if (!frameBoundary) {
    // Shouldn't happen, but perhaps some proxy stripped the headers. In that case we just won't respect streaming and will
    // wait for the whole response.
    const allResponseText = await response.text().catch(ex => {
      throw new ResponseReadError(ex);
    });
    onInitialDocument(response, allResponseText);
    return;
  }

  // This is going to be a framed response, so split it into chunks based on our framing boundaries
  let isFirstFramedChunk = true;
  let callbackFailure: { error: unknown } | undefined;
  await response.body
    .pipeThrough(new TextDecoderStream())
    .pipeThrough(splitStream(`<!--${frameBoundary}-->`))
    .pipeTo(new WritableStream({
      write(chunk) {
        // Inside here, we know the chunks correspond precisely to frames within our message framing mechanism.
        // The first one is always the initial document that we will merge into the existing DOM. All subsequent ones
        // are blocks of <blazor-ssr>...</blazor-ssr> markup whose insertion would trigger a streaming SSR DOM update.
        try {
          if (isFirstFramedChunk) {
            isFirstFramedChunk = false;
            onInitialDocument(response, chunk);
          } else {
            onStreamingElement(chunk);
          }
        } catch (ex) {
          callbackFailure = { error: ex };
          throw ex;
        }
      },
    })).catch(ex => {
      // A rejected write is an application callback failure, not a failed response read.
      if (callbackFailure) {
        throw callbackFailure.error;
      }

      throw new ResponseReadError(ex);
    });
}

class ResponseReadError extends Error {
  constructor(cause: unknown) {
    super('Failed to read the enhanced navigation response.', { cause });
  }
}

export function replaceDocumentWithPlainText(text: string) {
  document.documentElement.textContent = text;
  const docStyle = document.documentElement.style;
  docStyle.fontFamily = 'consolas, monospace';
  docStyle.whiteSpace = 'pre-wrap';
  docStyle.padding = '1rem';
}

function splitStream(frameBoundaryMarker: string) {
  let buffer = '';

  return new TransformStream({
    transform(chunk, controller) {
      buffer += chunk;

      // Only call 'split' if we can see at least one marker, and only look for it within the new content (allowing for it to split over chunks)
      if (buffer.indexOf(frameBoundaryMarker, buffer.length - chunk.length - frameBoundaryMarker.length) >= 0) {
        const frames = buffer.split(frameBoundaryMarker);
        frames.slice(0, -1).forEach(part => controller.enqueue(part));
        buffer = frames[frames.length - 1];
      }
    },
    flush(controller) {
      controller.enqueue(buffer);
    },
  });
}

function enhancedNavigationIsEnabledForElement(element: Element): boolean {
  // For links, they default to being enhanced, but you can override at any ancestor level (both positively and negatively)
  const closestOverride = element.closest('[data-enhance-nav]');
  if (closestOverride) {
    const attributeValue = closestOverride.getAttribute('data-enhance-nav')!;
    return attributeValue === '' || attributeValue.toLowerCase() === 'true';
  } else {
    return true;
  }
}

function enhancedNavigationIsEnabledForForm(form: HTMLFormElement): boolean {
  // For forms, they default *not* to being enhanced, and must be enabled explicitly on the form element itself (not an ancestor).
  const attributeValue = form.getAttribute('data-enhance');
  return typeof (attributeValue) === 'string'
    && attributeValue === '' || attributeValue?.toLowerCase() === 'true';
}

function retryEnhancedNavAsFullPageLoad(internalDestinationHref: string, warn = true, changeUrl = true) {
  if (warn) {
    console.warn(`Enhanced navigation failed for destination ${internalDestinationHref}. Falling back to full page load.`);
  }
  if (changeUrl) {
    // The ? trick here is the same workaround as described in #10839, and without it, the user
    // would not be able to use the back button afterwards.
    const retryUrl = new URL(internalDestinationHref);
    retryUrl.search += '?';
    history.replaceState(null, '', retryUrl.href);
    location.replace(internalDestinationHref);
  } else {
    // Clear any native POST submission data without changing the URL or history state.
    history.replaceState(history.state, '', location.href);
    location.reload();
  }
}

// Comments after </html>, such as persisted component state, are children of the document rather than <html>.
function replaceDocumentLevelComments(newDocument: Document) {
  for (const node of Array.from(document.childNodes)) {
    if (node.nodeType === Node.COMMENT_NODE) {
      document.removeChild(node);
    }
  }

  for (const node of Array.from(newDocument.childNodes)) {
    if (node.nodeType === Node.COMMENT_NODE) {
      document.appendChild(document.importNode(node, true));
    }
  }
}