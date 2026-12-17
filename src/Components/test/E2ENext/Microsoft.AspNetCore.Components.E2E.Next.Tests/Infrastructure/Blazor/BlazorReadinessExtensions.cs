// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Waits until a Blazor page is ready for a test to interact with it.
/// </summary>
/// <remarks>
/// <para>
/// A server can render a page, for example with prerendering, before Blazor makes it interactive. Until the interactive
/// renderer has rendered a component, Blazor ignores the clicks and other events of its elements, so a test that
/// interacts with them too early fails at random. These methods observe what Blazor does in the page, so they don't
/// depend on timing. They observe each document of the browser contexts that <see cref="BrowserTest"/>
/// creates from its start. In other contexts, they start with the documents that load after the first wait.
/// </para>
/// <para>
/// A page is ready when it has loaded, including the content that the server streams, Blazor has started, no
/// enhanced navigation is in progress, and the interactive renderer of every interactive component on the page has
/// rendered it and is connected. A standalone WebAssembly or WebView app attaches its root components to elements one
/// at a time, so its page is ready once Blazor has rendered the root components that it has attached so far. A page
/// without Blazor is ready once it has loaded.
/// </para>
/// <para>
/// Readiness only covers Blazor's own work. It doesn't cover what the app or its components do after they render, such
/// as loading data, setting up JavaScript, or moving the focus. For those, wait for something that the page shows when
/// they're done: a loading indicator that goes away, a control that becomes enabled, or an attribute that a component
/// sets. Playwright's assertions retry until that happens. A component library that sets up JavaScript after it renders
/// should mark in the page when the setup is done, so that tests can wait for it.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// await page.GotoAndWaitForBlazorReadyAsync(url);
/// await page.GetByRole(AriaRole.Button, new() { Name = "Increment" }).ClickAsync();
///
/// var navigation = await page.RunAndWaitForBlazorNavigationAsync(() => page.GetByText("Next").ClickAsync());
/// Assert.AreEqual(BlazorNavigationKind.Enhanced, navigation.Kind);
/// </code>
/// </example>
public static class BlazorReadinessExtensions
{

    private const int MaxConsoleErrorsInExceptions = 5;

    private static readonly ConditionalWeakTable<IBrowserContext, Task> s_installations = new();

    // Observes Blazor in a document, through what Blazor's scripts already do in the page. The library adds it to each
    // document of the browser contexts that it creates, before the page's scripts run, so it sees everything that Blazor
    // does; the waits also add it to a document that doesn't have it. The waits run when the document, the location, or
    // what the helper observes changes, so they don't poll. The tests of this library check the behavior it relies on.
    private const string HelperScript = """
        (globalThis.__componentsTestingReadiness ??= (() => {
          const blazorScript = /\/_framework\/blazor\.(web|webassembly|server|webview)(?:\.[^/?]+)?\.js(?:\?.*)?$/;
          // The start comment of an interactive root component, before Blazor has found it ('Blazor:{...}') and after
          // ('bl-root'). Blazor replaces its text with '!' when its renderer renders the component for the first time.
          const unrenderedRootComment = /^(?:bl-root|\s*Blazor:\s*\{.*"type"\s*:.*)$/s;
          const reconnectionClasses = [
            'components-reconnect-show', 'components-reconnect-retrying', 'components-reconnect-failed',
            'components-reconnect-paused', 'components-reconnect-resume-failed', 'components-reconnect-rejected',
          ];
          const componentKinds = { server: 'Server', webassembly: 'WebAssembly', auto: 'Auto' };
          const listeners = new Set();
          const observed = new WeakSet();
          let isNotificationQueued = false;

          // Only a helper that runs before Blazor's script sees the root components that Blazor attaches to elements.
          const isTrackingFromStart = window.Blazor === undefined;
          const state = {
            enhancedNavigationsStarted: 0,
            isEnhancedNavigationInProgress: false,
            canEnhancedResponseReplaceDocument: true,
            isReplacingDocument: false,
            // The navigate events of the page loads that started in this document (see countPageLoads).
            pageLoads: [],
            // The events that Blazor dispatched to .NET from this document, and whether .NET has handled each one.
            dispatchedEvents: [],
            // The root components that Blazor attached to the elements that selectors find (standalone WebAssembly and
            // WebView), and whether Blazor has applied a render batch since, which renders them.
            selectorRoots: new Map(),
            // Whether an interactive router has asked Blazor to handle the page's navigations.
            isNavigationInterceptionEnabled: false,
            // The calls of Blazor.resumeCircuit in this document, and how each one ended: 'resumed', 'rejected' (Blazor
            // didn't resume the circuit), 'failed' (Blazor couldn't reach the server), or null while it runs.
            resumes: [],
          };

          function notify() {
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

          // Calls onValue with the value of the property, and with each value that the page assigns to it later.
          function observeProperty(target, name, onValue) {
            let value = target[name];
            try {
              Object.defineProperty(target, name, {
                configurable: true,
                enumerable: true,
                get: () => value,
                set: newValue => {
                  value = newValue;
                  onValue(newValue);
                },
              });
            } catch {
              // Only the current value can be observed.
            }

            if (value !== undefined) {
              onValue(value);
            }
          }

          // Replaces the function that the property holds, and each function that the page assigns to it later.
          function interceptFunction(target, name, intercept) {
            const replace = fn => {
              if (typeof fn !== 'function' || observed.has(fn)) {
                return fn;
              }

              const replacement = intercept(fn);
              observed.add(replacement);
              return replacement;
            };

            let current = replace(target[name]);
            try {
              Object.defineProperty(target, name, {
                configurable: true,
                enumerable: true,
                get: () => current,
                set: fn => {
                  current = replace(fn);
                },
              });
            } catch {
              try {
                target[name] = current;
              } catch {
                // The function can't be observed.
              }
            }
          }

          // Returns a promise that settles like the given one, after calling the matching callback. The page gets the
          // returned promise instead of the original, so a rejection that the page doesn't handle is still reported as
          // uncaught.
          function observeSettlement(promise, onFulfilled, onRejected) {
            return Promise.resolve(promise).then(
              value => {
                onFulfilled?.(value);
                return value;
              },
              error => {
                onRejected?.(error);
                throw error;
              });
          }

          // Calls after with the arguments of each call of the function that the property holds, once it returns.
          function observeCalls(target, name, after) {
            interceptFunction(target, name, fn => function (...args) {
              const result = fn.apply(this, args);
              after(...args);
              return result;
            });
          }

          function addSelectorRoot(key, selector) {
            state.selectorRoots.set(key, { selector, isRendered: false });
            notify();
          }

          function markSelectorRootsRendered() {
            let changed = false;
            for (const root of state.selectorRoots.values()) {
              changed ||= !root.isRendered;
              root.isRendered = true;
            }

            if (changed) {
              notify();
            }
          }

          function observeBlazor(blazor) {
            if (!blazor || typeof blazor !== 'object' || observed.has(blazor)) {
              return;
            }

            observed.add(blazor);

            // Blazor defines its event registry when it starts.
            observeProperty(blazor, 'addEventListener', addEventListener => {
              if (typeof addEventListener !== 'function' || observed.has(addEventListener)) {
                return;
              }

              observed.add(addEventListener);
              addEventListener('enhancednavigationstart', () => {
                state.enhancedNavigationsStarted++;
                state.isEnhancedNavigationInProgress = true;
                state.canEnhancedResponseReplaceDocument = true;
                state.isReplacingDocument = false;
                notify();
              });

              // Blazor doesn't complete an enhanced navigation that a later one aborted.
              addEventListener('enhancednavigationend', () => {
                state.isEnhancedNavigationInProgress = false;
                notify();
              });
            });

            // Blazor defines resumeCircuit when it starts a circuit. Its reconnection UI, auto-pause, and apps resume a
            // paused circuit with it, and its promise resolves to whether the circuit resumed.
            interceptFunction(blazor, 'resumeCircuit', resumeCircuit => function () {
              const resume = { result: null };
              state.resumes.push(resume);
              notify();
              return observeSettlement(
                resumeCircuit.apply(this, arguments),
                resumed => {
                  resume.result = resumed === true ? 'resumed' : 'rejected';
                  notify();
                },
                () => {
                  resume.result = 'failed';
                  notify();
                });
            });

            const internal = blazor._internal;
            if (internal && typeof internal === 'object') {
              observeProperty(internal, 'isBlazorWeb', notify);
              observeProperty(internal, 'isWebStartCompleted', notify);

              // Standalone WebAssembly attaches its root components to elements, and renders each in the next batch.
              observeCalls(internal, 'attachRootComponentToElement', (selector, componentId, rendererId) =>
                addSelectorRoot(`${rendererId}:${componentId}`, selector));
              observeCalls(internal, 'renderBatch', markSelectorRootsRendered);
              observeCalls(internal, 'renderBatchOutOfProcess', markSelectorRootsRendered);

              // An interactive router asks Blazor to handle the page's navigations after its first render, through JS
              // interop.
              observeProperty(internal, 'navigationManager', navigationManager => {
                if (navigationManager && typeof navigationManager === 'object') {
                  observeCalls(navigationManager, 'enableNavigationInterception', () => {
                    state.isNavigationInterceptionEnabled = true;
                    notify();
                  });
                }
              });
            }

            notify();
          }

          // Every renderer dispatches an event to .NET through DispatchEventAsync on its interop object, a DotNetObject of
          // Blazor's JS interop. The call's promise resolves when the handler's task has completed, after the renders that
          // the handler caused.
          function observeDotNet(dotNet) {
            const prototype = dotNet?.DotNetObject?.prototype;
            if (!prototype || observed.has(prototype)) {
              return;
            }

            observed.add(prototype);
            interceptFunction(prototype, 'invokeMethodAsync', invokeMethodAsync => function (methodIdentifier, eventDescriptor) {
              const result = invokeMethodAsync.apply(this, arguments);
              if (methodIdentifier === 'DispatchEventAsync') {
                const dispatched = { name: eventDescriptor?.eventName ?? 'unknown', isHandled: false };
                state.dispatchedEvents.push(dispatched);
                const handled = () => {
                  dispatched.isHandled = true;
                  notify();
                };
                return observeSettlement(result, handled, handled);
              }

              return result;
            });
          }

          // A WebView host passes the messages of its WebViewManager to the callback that Blazor's script registers.
          function observeWebView(external) {
            if (!external || typeof external !== 'object' || observed.has(external)) {
              return;
            }

            observed.add(external);
            interceptFunction(external, 'receiveMessage', receiveMessage => function (callback) {
              return receiveMessage.call(this, function (message) {
                const result = callback.apply(this, arguments);
                observeWebViewMessage(message);
                return result;
              });
            });
          }

          function observeWebViewMessage(message) {
            if (typeof message !== 'string') {
              return;
            }

            if (message.startsWith('__bwv:["AttachToDocument",')) {
              try {
                const [, componentId, selector] = JSON.parse(message.substring('__bwv:'.length));
                addSelectorRoot(`webview:${componentId}`, selector);
              } catch {
                // Not a message of Blazor's script.
              }
            } else if (message.startsWith('__bwv:["RenderBatch",')) {
              markSelectorRootsRendered();
            }
          }

          function isEnhancedNavigationRequest(input, init) {
            try {
              const headers = new Headers(init?.headers ?? (input instanceof Request ? input.headers : undefined));
              return headers.get('accept')?.includes('blazor-enhanced-nav=on') === true;
            } catch {
              return false;
            }
          }

          function* getComments() {
            const walker = document.createTreeWalker(document, NodeFilter.SHOW_COMMENT);
            for (let comment = walker.nextNode(); comment; comment = walker.nextNode()) {
              yield comment;
            }
          }

          // Blazor keeps the descriptor of a root component in the text of its start comment until it finds the
          // component, and in a property of the comment after.
          function getDescriptor(comment) {
            const text = comment.textContent;
            if (/^\s*Blazor:/.test(text)) {
              try {
                return JSON.parse(text.substring(text.indexOf('{')));
              } catch {
                return null;
              }
            }

            for (const symbol of Object.getOwnPropertySymbols(comment)) {
              const value = comment[symbol];
              if (value && typeof value === 'object' && value.start === comment && typeof value.type === 'string') {
                return value;
              }
            }

            return null;
          }

          function describeRootComponent(comment) {
            const descriptor = getDescriptor(comment);
            const kind = componentKinds[descriptor?.type];
            const name = descriptor?.typeName ? ` '${descriptor.typeName}'` : '';
            return kind
              ? `The ${kind} component${name} hasn't rendered interactively.`
              : 'An interactive root component hasn\'t rendered.';
          }

          function hasRootComments() {
            for (const comment of getComments()) {
              const text = comment.textContent;
              if (unrenderedRootComment.test(text) || (text === '!' && getDescriptor(comment))) {
                return true;
              }
            }

            return false;
          }

          function getHost() {
            for (const script of document.scripts) {
              const match = blazorScript.exec(script.src);
              if (match) {
                return match[1];
              }
            }

            return null;
          }

          // While the circuit is disconnected, Blazor shows its reconnection UI and ignores the events of the components
          // that the circuit renders. The UI has this ID unless the app configures another one.
          function getReconnectionState() {
            const display = document.getElementById('components-reconnect-modal');
            if (!display) {
              return null;
            }

            return reconnectionClasses.find(name => display.classList.contains(name)) ??
              (display.shadowRoot?.querySelector('.components-reconnect-visible') ? 'components-reconnect-visible' : null);
          }

          // What keeps the page from being ready, or null if the helper can't tell.
          function getPendingWork() {
            if (document.readyState === 'loading') {
              return ['The page is loading.'];
            }

            const host = getHost();
            const blazor = window.Blazor;
            if (!blazor) {
              return host ? ['The Blazor script hasn\'t run.'] : [];
            }

            const pending = [];
            if (state.isReplacingDocument) {
              pending.push('An enhanced navigation is loading the page in full.');
            } else if (state.isEnhancedNavigationInProgress) {
              pending.push('An enhanced navigation is in progress.');
            }

            if (host === 'web' && blazor._internal?.isBlazorWeb !== true) {
              pending.push('Blazor hasn\'t started.');
            }

            // A Blazor Web App runs its JavaScript initializers' beforeWebStart callbacks after it starts. Older versions of
            // the script don't report when they're done.
            if (host === 'web' && blazor._internal?.isWebStartCompleted === false) {
              pending.push('Blazor hasn\'t finished running the app\'s JavaScript initializers.');
            }

            for (const comment of getComments()) {
              if (unrenderedRootComment.test(comment.textContent)) {
                pending.push(describeRootComponent(comment));
              }
            }

            if ((host === 'webassembly' || host === 'webview') && state.selectorRoots.size === 0 && !hasRootComments()) {
              if (!isTrackingFromStart) {
                return null;
              }

              pending.push('Blazor hasn\'t attached its root components.');
            }

            for (const root of state.selectorRoots.values()) {
              if (!root.isRendered) {
                pending.push(`The root component of '${root.selector}' hasn't rendered.`);
              }
            }

            const reconnection = getReconnectionState();
            if (reconnection) {
              pending.push(`The circuit is disconnected, and Blazor shows its reconnection UI (${reconnection}).`);
            }

            return pending;
          }

          // Blazor dispatches an event to the handlers that an interactive renderer added to the element and its
          // ancestors, which it keeps in a property of each element.
          function isInteractive(element) {
            if (getReconnectionState()) {
              return false;
            }

            for (let node = element; node; node = node.parentNode ?? node.host) {
              if (Object.keys(node).some(key => key.startsWith('_blazorEvents_'))) {
                return true;
              }
            }

            return false;
          }

          function describePendingWork() {
            const pending = getPendingWork() ?? [];
            const errorUi = document.getElementById('blazor-error-ui');
            if (errorUi && getComputedStyle(errorUi).display !== 'none') {
              pending.push('Blazor shows its error UI.');
            }

            return pending;
          }

          // The fields that fail validation, which keep the browser, or Blazor's client validation, from submitting their
          // form.
          function describeInvalidFields() {
            return Array.from(document.querySelectorAll('input, select, textarea, [aria-invalid="true"]'))
              .filter(field => field.getAttribute('aria-invalid') === 'true' || field.matches(':invalid'))
              .slice(0, 5)
              .map(field => {
                const name = field.getAttribute('name');
                const target = name ? `${field.localName}[name="${name}"]` : field.id ? `#${field.id}` : field.localName;
                return field.validationMessage ? `${target}: ${field.validationMessage}` : target;
              });
          }

          // Runs the check whenever its result can change, until it returns a result or the time is up.
          function waitFor(check, timeoutMs, onTimeout) {
            return new Promise(resolve => {
              let done = false;
              const scripts = Array.from(document.scripts).filter(script => blazorScript.test(script.src));
              const events = [[document, 'DOMContentLoaded'], [window, 'load'], [window, 'hashchange'], [window, 'popstate']];
              const observer = new MutationObserver(() => run());
              const finish = result => {
                done = true;
                clearTimeout(timer);
                observer.disconnect();
                listeners.delete(run);
                events.forEach(([target, name]) => target.removeEventListener(name, run));
                scripts.forEach(script => script.removeEventListener('load', run));
                resolve(result);
              };
              const run = () => {
                if (done) {
                  return;
                }

                const result = check();
                if (result) {
                  finish(result);
                }
              };

              // Rendering, discovering root components, and the reconnection UI change the document.
              observer.observe(document, { subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ['class', 'style'] });
              listeners.add(run);
              events.forEach(([target, name]) => target.addEventListener(name, run));
              scripts.forEach(script => script.addEventListener('load', run));
              const timer = setTimeout(() => finish(onTimeout()), timeoutMs);
              run();
            });
          }

          const timedOut = () => ({ status: 'timeout', pending: describePendingWork() });

          observeProperty(window, 'Blazor', observeBlazor);
          observeProperty(window, 'external', observeWebView);
          observeProperty(window, 'DotNet', observeDotNet);

          // The Navigation API fires navigate in this document when a navigation starts, including a page load that will
          // replace the document. The document keeps running until the new one replaces it.
          globalThis.navigation?.addEventListener?.('navigate', event => {
            if (event.destination.sameDocument || typeof event.downloadRequest === 'string') {
              return;
            }

            state.pageLoads.push(event);

            // Blazor loads the page in full when an enhanced navigation can't update the document, and still completes
            // the enhanced navigation on this document.
            if (state.isEnhancedNavigationInProgress && state.canEnhancedResponseReplaceDocument) {
              state.isReplacingDocument = true;
            }

            notify();
          });

          // A listener that runs later can cancel the page load.
          const countPageLoads = () => state.pageLoads.filter(event => !event.defaultPrevented).length;

          // The browser downloads an attachment, and keeps the document for a response without content, instead of
          // loading it in full.
          interceptFunction(globalThis, 'fetch', fetch => function (input, init) {
            const response = fetch.apply(this, arguments);
            if (isEnhancedNavigationRequest(input, init)) {
              return observeSettlement(response, value => {
                state.canEnhancedResponseReplaceDocument = value.status !== 204 && value.status !== 205 &&
                  !value.headers.get('content-disposition')?.trim().toLowerCase().startsWith('attachment');
              });
            }

            return response;
          });

          return {
            waitUntilReady: timeoutMs => waitFor(() => {
              const pending = getPendingWork();
              return pending === null ? { status: 'untracked' } : pending.length === 0 ? { status: 'ready' } : null;
            }, timeoutMs, timedOut),

            // A Blazor Web App starts when its script runs, while a streaming response can still be loading the page.
            // Standalone WebAssembly and WebView apps start by attaching their root components.
            waitUntilStarted: timeoutMs => waitFor(() => {
              const host = getHost();
              if (!host) {
                return document.readyState === 'loading' ? null : { status: 'noBlazor' };
              }

              const internal = window.Blazor?._internal;
              switch (host) {
                case 'web':
                  return internal?.isBlazorWeb === true ? { status: 'started' } : null;
                case 'server':
                  return typeof internal?.forceCloseConnection === 'function' ? { status: 'started' } : null;
                default:
                  return state.selectorRoots.size > 0 ? { status: 'started' } : isTrackingFromStart ? null : { status: 'untracked' };
              }
            }, timeoutMs, () => ({ status: 'timeout', pending: ['Blazor hasn\'t started.'] })),

            // A WebView app handles navigations from its start, before it attaches its root components.
            waitUntilInteractiveRouter: timeoutMs => waitFor(() => {
              const isEnabled = getHost() === 'webview' ? state.selectorRoots.size > 0 : state.isNavigationInterceptionEnabled;
              return isEnabled ? { status: 'ready' } : isTrackingFromStart ? null : { status: 'untracked' };
            }, timeoutMs, () => ({ status: 'timeout', pending: ['No interactive router handles the page\'s navigations.'] })),

            waitUntilInteractive: (element, timeoutMs) => waitFor(
              () => !element.isConnected ? { status: 'detached' } : isInteractive(element) ? { status: 'interactive' } : null,
              timeoutMs,
              timedOut),

            startNavigation: () => ({
              timeOrigin: performance.timeOrigin,
              url: location.href,
              enhancedStarted: state.enhancedNavigationsStarted,
              pageLoadsStarted: countPageLoads(),
            }),

            // A page load can follow a change of the URL in the document: Blazor reloads the current URL by changing it
            // first. After a page load starts, the wait reports nothing from this document, and the waits run again in
            // the new one.
            waitForNavigation: (start, timeoutMs) => {
              const isNewDocument = performance.timeOrigin !== start.timeOrigin;
              const isLeavingDocument = () => !isNewDocument && countPageLoads() > start.pageLoadsStarted;
              const getKind = () => isNewDocument ? 'FullPageLoad'
                : isLeavingDocument() ? null
                : state.enhancedNavigationsStarted > start.enhancedStarted ? 'Enhanced'
                : location.href !== start.url ? 'SameDocument'
                : null;
              return waitFor(() => {
                const pending = getPendingWork();
                if (pending === null) {
                  return { status: 'untracked' };
                }

                const kind = getKind();
                return kind && pending.length === 0 ? { status: 'navigated', kind, url: location.href } : null;
              }, timeoutMs, () => {
                const result = { ...timedOut(), navigated: getKind() !== null };
                if (isLeavingDocument()) {
                  result.pending.push('A page load started, but the browser kept the document, as it does for a download or a response without content.');
                }

                if (!result.navigated) {
                  result.invalidFields = describeInvalidFields();
                }

                return result;
              });
            },

            startEvents: () => ({ timeOrigin: performance.timeOrigin, count: state.dispatchedEvents.length }),

            // Waits until .NET has handled the events that Blazor dispatched from this document since the start.
            waitForEvents: (start, timeoutMs) => {
              if (performance.timeOrigin !== start.timeOrigin) {
                return { status: 'navigated' };
              }

              const dispatched = () => state.dispatchedEvents.slice(start.count);
              return waitFor(
                () => dispatched().every(event => event.isHandled) ? { status: 'handled', events: dispatched().map(event => event.name) } : null,
                timeoutMs,
                () => ({
                  status: 'timeout',
                  pending: dispatched().filter(event => !event.isHandled).map(event => `.NET hasn't finished handling the '${event.name}' event.`),
                }));
            },

            startCircuitWait: () => ({ timeOrigin: performance.timeOrigin, resumes: state.resumes.length, pageLoadsStarted: countPageLoads() }),

            // Waits until a resume that started in this document since the start has resumed the circuit, and the page
            // is ready. Blazor's reconnection UI loads the page again when it can't resume the circuit.
            waitForResume: (start, timeoutMs) => {
              if (performance.timeOrigin !== start.timeOrigin) {
                return { status: 'reloaded' };
              }

              const resumes = () => state.resumes.slice(start.resumes);
              return waitFor(() => {
                if (countPageLoads() > start.pageLoadsStarted) {
                  return { status: 'reloaded' };
                }

                const unsuccessful = resumes().find(resume => resume.result === 'rejected' || resume.result === 'failed');
                if (unsuccessful) {
                  return { status: unsuccessful.result };
                }

                if (!resumes().some(resume => resume.result === 'resumed')) {
                  return null;
                }

                const pending = getPendingWork();
                return pending === null ? { status: 'untracked' } : pending.length === 0 ? { status: 'resumed' } : null;
              }, timeoutMs, () => {
                const result = timedOut();
                if (resumes().length === 0) {
                  result.pending.unshift('Blazor hasn\'t started to resume the circuit.');
                } else if (!resumes().some(resume => resume.result === 'resumed')) {
                  result.pending.unshift('Blazor is resuming the circuit.');
                }

                return result;
              });
            },

            // Waits until the page is ready on the circuit that it had at the start. When the server no longer has the
            // circuit, Blazor's reconnection fails, and Blazor resumes the circuit in a new one or loads the page again.
            waitForReconnection: (start, timeoutMs) => {
              if (performance.timeOrigin !== start.timeOrigin) {
                return { status: 'reloaded' };
              }

              return waitFor(() => {
                if (countPageLoads() > start.pageLoadsStarted) {
                  return { status: 'reloaded' };
                }

                if (state.resumes.length > start.resumes) {
                  return { status: 'resumed' };
                }

                const pending = getPendingWork();
                return pending === null ? { status: 'untracked' } : pending.length === 0 ? { status: 'ready' } : null;
              }, timeoutMs, timedOut);
            },
          };
        })())
        """;

    // Adds the helper to the documents that the context loads from now on.
    internal static Task InstallAsync(IBrowserContext context)
        => s_installations.GetValue(context, context => context.AddInitScriptAsync(HelperScript + ";"));

    /// <summary>
    /// Waits until the page that <paramref name="page"/> shows is ready for interaction.
    /// </summary>
    /// <remarks>
    /// The wait applies to the document that the page shows when the wait starts, or loads while it waits. After an
    /// action that navigates, use <see cref="RunAndWaitForBlazorNavigationAsync(IPage, Func{Task}, TimeSpan?)"/>
    /// instead, so that the wait doesn't finish on the page before the navigation.
    /// </remarks>
    /// <param name="page">The page.</param>
    /// <param name="timeout">How long to wait. The default is 15 seconds.</param>
    /// <exception cref="TimeoutException">The page isn't ready in time. The message lists what Blazor still has to do.</exception>
    /// <exception cref="InvalidOperationException">
    /// The page is a standalone WebAssembly or WebView app, which started before the methods could observe it.
    /// </exception>
    public static async Task WaitForBlazorReadyAsync(this IPage page, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(page);

        await InstallAsync(page.Context).ConfigureAwait(false);
        var actualTimeout = timeout ?? WaitTimeouts.Default;
        var result = await EvaluateUntilDoneAsync(
            remaining => page.EvaluateAsync<JsonElement>(
                $"timeoutMs => {HelperScript}.waitUntilReady(timeoutMs)",
                ToMilliseconds(remaining)),
            actualTimeout).ConfigureAwait(false);

        if (GetStatus(result) != "ready")
        {
            throw await CreateExceptionAsync(page, result, $"The page wasn't ready for interaction within {FormatTimeout(actualTimeout)}.").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Navigates to <paramref name="url"/> and waits until the page is ready for interaction.
    /// </summary>
    /// <remarks>
    /// It's <see cref="IPage.GotoAsync(string, PageGotoOptions?)"/> followed by
    /// <see cref="WaitForBlazorReadyAsync(IPage, TimeSpan?)"/>, except that it prepares the browser context before the
    /// page loads, so it also works in a context that the test infrastructure didn't create.
    /// </remarks>
    /// <example>
    /// <code>
    /// await Page.GotoAndWaitForBlazorReadyAsync("/counter");
    /// await Page.GetByRole(AriaRole.Button, new() { Name = "Click me" }).ClickAsync();
    /// </code>
    /// </example>
    /// <param name="page">The page.</param>
    /// <param name="url">The URL to navigate to, relative to the context's base URL or absolute.</param>
    /// <param name="timeout">
    /// How long to wait for the page to be ready once it has loaded. The default is 15 seconds. The navigation uses the
    /// page's navigation timeout.
    /// </param>
    /// <returns>The response of the navigation, as <see cref="IPage.GotoAsync(string, PageGotoOptions?)"/> returns it.</returns>
    /// <exception cref="TimeoutException">The page isn't ready in time. The message lists what Blazor still has to do.</exception>
    public static async Task<IResponse?> GotoAndWaitForBlazorReadyAsync(this IPage page, string url, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(url);

        await InstallAsync(page.Context).ConfigureAwait(false);
        var response = await page.GotoAsync(url).ConfigureAwait(false);
        await page.WaitForBlazorReadyAsync(timeout).ConfigureAwait(false);
        return response;
    }

    /// <summary>
    /// Waits until Blazor has started in the page that <paramref name="page"/> shows.
    /// </summary>
    /// <remarks>
    /// <para>
    /// In a Blazor Web App, Blazor has started once its script has run: it handles enhanced navigation and form posts,
    /// and applies the content that the server streams. It activates interactive components only after the page has
    /// loaded, which for a page that streams is when its response ends, so
    /// <see cref="WaitForBlazorReadyAsync(IPage, TimeSpan?)"/> waits until then. Use this method to interact with a
    /// page while its response streams, for example while a <see cref="ServerLock"/> holds it.
    /// </para>
    /// <para>
    /// In a standalone WebAssembly or WebView app, Blazor has started once it has attached a root component.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// await Page.GotoAsync("/products", new() { WaitUntil = WaitUntilState.Commit });
    /// await Page.WaitForBlazorStartedAsync();
    /// await Page.GetByRole(AriaRole.Link, new() { Name = "Home" }).ClickAsync(); // an enhanced navigation
    /// </code>
    /// </example>
    /// <param name="page">The page.</param>
    /// <param name="timeout">How long to wait. The default is 15 seconds.</param>
    /// <exception cref="TimeoutException">Blazor doesn't start in time.</exception>
    /// <exception cref="InvalidOperationException">
    /// The page has no Blazor script, or it's a standalone WebAssembly or WebView app that started before the methods
    /// could observe it.
    /// </exception>
    public static async Task WaitForBlazorStartedAsync(this IPage page, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(page);

        await InstallAsync(page.Context).ConfigureAwait(false);
        var actualTimeout = timeout ?? WaitTimeouts.Default;
        var result = await EvaluateUntilDoneAsync(
            remaining => page.EvaluateAsync<JsonElement>(
                $"timeoutMs => {HelperScript}.waitUntilStarted(timeoutMs)",
                ToMilliseconds(remaining)),
            actualTimeout).ConfigureAwait(false);

        switch (GetStatus(result))
        {
            case "started":
                return;
            case "noBlazor":
                throw new InvalidOperationException("The page has loaded without a Blazor script, so Blazor doesn't start.");
            default:
                throw await CreateExceptionAsync(page, result, $"Blazor didn't start within {FormatTimeout(actualTimeout)}.").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Runs <paramref name="action"/>, waits for the navigation that it causes, and then waits until the page that it
    /// navigated to is ready for interaction.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The navigation can be an enhanced navigation, a full page load, or a change of the URL within the document. In
    /// the last case, for example a navigation of an interactive router, the router renders the new page after the
    /// URL changes, so assert on its content. If the action changes the URL and then loads a page, as Blazor does to
    /// reload the current URL, the navigation is the page load.
    /// </para>
    /// <para>
    /// The method waits for one navigation. If the page that the action navigates to navigates again by itself, for
    /// example a page that submits its form when it loads, wait for the last page's URL with Playwright's
    /// <c>Expect(page).ToHaveURLAsync</c>, and then until it's ready with
    /// <see cref="WaitForBlazorReadyAsync(IPage, TimeSpan?)"/>. Playwright's <c>WaitForURLAsync</c> waits for the page's
    /// load event when the URL already matches, even with <c>WaitUntilState.Commit</c>, and Playwright doesn't always
    /// report the load event of a page that a click loads.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // The login page redirects to a page that submits itself, and then to the return URL.
    /// await page.GetByRole(AriaRole.Button, new() { Name = "Log in" }).ClickAsync();
    /// await Expect(page).ToHaveURLAsync(new Regex("/orders$"));
    /// await page.WaitForBlazorReadyAsync();
    /// </code>
    /// </example>
    /// <param name="page">The page.</param>
    /// <param name="action">The action that navigates, such as clicking a link or submitting a form.</param>
    /// <param name="timeout">How long to wait for the navigation and the page. The default is 15 seconds.</param>
    /// <returns>The navigation.</returns>
    /// <exception cref="TimeoutException">
    /// The action didn't navigate, or the page isn't ready in time. If the action didn't navigate, the message lists the
    /// fields that fail validation, such as those of a form whose submit Blazor's client validation stopped.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The page is a standalone WebAssembly or WebView app, which started before the methods could observe it.
    /// </exception>
    public static async Task<BlazorNavigation> RunAndWaitForBlazorNavigationAsync(this IPage page, Func<Task> action, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(action);

        await InstallAsync(page.Context).ConfigureAwait(false);
        var actualTimeout = timeout ?? WaitTimeouts.Default;
        var start = await page.EvaluateAsync<string>($"() => JSON.stringify({HelperScript}.startNavigation())").ConfigureAwait(false);
        await action().ConfigureAwait(false);

        var result = await EvaluateUntilDoneAsync(
            remaining => page.EvaluateAsync<JsonElement>(
                $"({{ start, timeoutMs }}) => {HelperScript}.waitForNavigation(JSON.parse(start), timeoutMs)",
                new { start, timeoutMs = ToMilliseconds(remaining) }),
            actualTimeout).ConfigureAwait(false);

        if (GetStatus(result) != "navigated")
        {
            var navigated = result.TryGetProperty("navigated", out var value) && value.GetBoolean();
            throw await CreateExceptionAsync(
                page,
                result,
                navigated
                    ? $"The page that the action navigated to wasn't ready for interaction within {FormatTimeout(actualTimeout)}."
                    : $"The action didn't navigate within {FormatTimeout(actualTimeout)}.").ConfigureAwait(false);
        }

        return new BlazorNavigation(
            Enum.Parse<BlazorNavigationKind>(result.GetProperty("kind").GetString()!),
            result.GetProperty("url").GetString()!);
    }

    /// <summary>
    /// Runs <paramref name="action"/>, and waits until Blazor has handled the events that the action dispatched to the
    /// interactive components of the page.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Blazor has handled an event when the handler has completed, including the work that it awaits, and the page
    /// shows what the handler rendered. Work that continues after the handler, such as a timer, isn't part of it, so
    /// wait for what that work renders with Playwright's assertions.
    /// </para>
    /// <para>
    /// The method returns the names of the events in the order that Blazor dispatched them, which shows which events
    /// reached .NET. It's empty for an action whose events have no handlers, or that Blazor ignores, for example because
    /// the element isn't interactive yet. Events that Blazor dispatches after the action returns, such as those of a
    /// timer, aren't included.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var events = await page.RunAndWaitForBlazorEventsAsync(() => page.Locator("#name").PressAsync("a"));
    /// CollectionAssert.AreEqual(new[] { "keydown", "input", "keyup" }, events.ToArray());
    /// </code>
    /// </example>
    /// <param name="page">The page.</param>
    /// <param name="action">The action, such as a click or a key press.</param>
    /// <param name="timeout">How long to wait after the action. The default is 15 seconds.</param>
    /// <returns>The names of the events that Blazor dispatched, such as <c>click</c>.</returns>
    /// <exception cref="TimeoutException">Blazor didn't handle the events in time. The message lists them.</exception>
    /// <exception cref="InvalidOperationException">The action loaded another document.</exception>
    public static async Task<IReadOnlyList<string>> RunAndWaitForBlazorEventsAsync(this IPage page, Func<Task> action, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(action);

        await InstallAsync(page.Context).ConfigureAwait(false);
        var actualTimeout = timeout ?? WaitTimeouts.Default;
        var start = await page.EvaluateAsync<string>($"() => JSON.stringify({HelperScript}.startEvents())").ConfigureAwait(false);
        await action().ConfigureAwait(false);

        var result = await EvaluateUntilDoneAsync(
            remaining => page.EvaluateAsync<JsonElement>(
                $"({{ start, timeoutMs }}) => {HelperScript}.waitForEvents(JSON.parse(start), timeoutMs)",
                new { start, timeoutMs = ToMilliseconds(remaining) }),
            actualTimeout).ConfigureAwait(false);

        return GetStatus(result) switch
        {
            "handled" => result.GetProperty("events").EnumerateArray().Select(name => name.GetString()!).ToArray(),
            "navigated" => throw new InvalidOperationException(
                $"The action loaded another document, so the events of the page it started on can't be observed. " +
                $"Use {nameof(RunAndWaitForBlazorNavigationAsync)} for an action that navigates."),
            _ => throw await CreateExceptionAsync(
                page,
                result,
                $"Blazor didn't finish handling the events that the action dispatched within {FormatTimeout(actualTimeout)}.").ConfigureAwait(false),
        };
    }

    // Runs an action that makes Blazor resume the page's paused circuit, and waits until the page is ready again (see
    // BlazorCircuitExtensions.RunAndWaitForCircuitResumeAsync).
    internal static async Task RunAndWaitForCircuitResumeCoreAsync(IPage page, Func<Task> action, TimeSpan? timeout)
    {
        await InstallAsync(page.Context).ConfigureAwait(false);
        var actualTimeout = timeout ?? WaitTimeouts.Default;
        var start = await page.EvaluateAsync<string>($"() => JSON.stringify({HelperScript}.startCircuitWait())").ConfigureAwait(false);
        await action().ConfigureAwait(false);

        var result = await EvaluateUntilDoneAsync(
            remaining => page.EvaluateAsync<JsonElement>(
                $"({{ start, timeoutMs }}) => {HelperScript}.waitForResume(JSON.parse(start), timeoutMs)",
                new { start, timeoutMs = ToMilliseconds(remaining) }),
            actualTimeout).ConfigureAwait(false);

        switch (GetStatus(result))
        {
            case "resumed":
                return;
            case "rejected":
                throw new InvalidOperationException(
                    "Blazor didn't resume the circuit: Blazor.resumeCircuit() returned false. The circuit isn't paused, or the server " +
                    "doesn't have its state, for example because it hasn't finished persisting the state after the pause.");
            case "failed":
                throw new InvalidOperationException(
                    "Blazor didn't resume the circuit: Blazor.resumeCircuit() failed, for example because the page couldn't reach the server.");
            case "reloaded":
                throw new InvalidOperationException(
                    "The page loaded again instead of resuming the circuit. Blazor's reconnection UI loads the page again when it " +
                    "can't resume the circuit.");
            default:
                throw await CreateExceptionAsync(
                    page,
                    result,
                    $"Blazor didn't resume the circuit within {FormatTimeout(actualTimeout)}.").ConfigureAwait(false);
        }
    }

    // Runs an action that lets Blazor reconnect the page's circuit, and waits until the page is ready on that circuit.
    internal static async Task RunAndWaitForCircuitReconnectionAsync(IPage page, Func<Task> action, TimeSpan? timeout)
    {
        await InstallAsync(page.Context).ConfigureAwait(false);
        var actualTimeout = timeout ?? WaitTimeouts.Default;
        var start = await page.EvaluateAsync<string>($"() => JSON.stringify({HelperScript}.startCircuitWait())").ConfigureAwait(false);
        await action().ConfigureAwait(false);

        var result = await EvaluateUntilDoneAsync(
            remaining => page.EvaluateAsync<JsonElement>(
                $"({{ start, timeoutMs }}) => {HelperScript}.waitForReconnection(JSON.parse(start), timeoutMs)",
                new { start, timeoutMs = ToMilliseconds(remaining) }),
            actualTimeout).ConfigureAwait(false);

        switch (GetStatus(result))
        {
            case "ready":
                return;
            case "resumed":
                throw new InvalidOperationException(
                    "Blazor didn't reconnect the circuit: the server no longer had it, for example because it evicted the " +
                    "disconnected circuit, so Blazor resumed the circuit in a new one. To test a resume, let the page reconnect " +
                    $"with {nameof(CircuitDisconnection)}.{nameof(CircuitDisconnection.DisposeAsync)} inside {nameof(BlazorCircuitExtensions.RunAndWaitForCircuitResumeAsync)}.");
            case "reloaded":
                throw new InvalidOperationException(
                    "Blazor didn't reconnect the circuit, and the page loaded again, as Blazor's reconnection UI does when the " +
                    "server no longer has the circuit.");
            default:
                throw await CreateExceptionAsync(
                    page,
                    result,
                    $"Blazor didn't reconnect the circuit within {FormatTimeout(actualTimeout)}.").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Waits until an interactive router handles the navigations of the page that <paramref name="page"/> shows.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An interactive router asks Blazor to handle the page's link clicks and programmatic navigations after its first
    /// render, so possibly after <see cref="WaitForBlazorReadyAsync(IPage, TimeSpan?)"/> returns. Until then, a link
    /// that the router would handle starts an enhanced navigation in a Blazor Web App, or loads the page in full in the
    /// other apps. Call this method on a page with an interactive router, once it's ready, before a navigation that the
    /// router should handle. A WebView app handles navigations from its start.
    /// </para>
    /// <para>
    /// The method only observes Blazor: it doesn't make Blazor handle navigations itself.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// await page.GotoAndWaitForBlazorReadyAsync("/products");
    /// await page.WaitForInteractiveRouterAsync();
    /// var navigation = await page.RunAndWaitForBlazorNavigationAsync(() => page.GetByRole(AriaRole.Link, new() { Name = "Home" }).ClickAsync());
    /// Assert.AreEqual(BlazorNavigationKind.SameDocument, navigation.Kind);
    /// </code>
    /// </example>
    /// <param name="page">The page.</param>
    /// <param name="timeout">How long to wait. The default is 15 seconds.</param>
    /// <exception cref="TimeoutException">
    /// No interactive router handles the page's navigations in time, for example because the page has none.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Blazor started in the page before the methods could observe it.
    /// </exception>
    public static async Task WaitForInteractiveRouterAsync(this IPage page, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(page);

        await InstallAsync(page.Context).ConfigureAwait(false);
        var actualTimeout = timeout ?? WaitTimeouts.Default;
        var result = await EvaluateUntilDoneAsync(
            remaining => page.EvaluateAsync<JsonElement>(
                $"timeoutMs => {HelperScript}.waitUntilInteractiveRouter(timeoutMs)",
                ToMilliseconds(remaining)),
            actualTimeout).ConfigureAwait(false);

        if (GetStatus(result) != "ready")
        {
            throw await CreateExceptionAsync(page, result, $"No interactive router handled the page's navigations within {FormatTimeout(actualTimeout)}.").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Waits until Blazor dispatches the events of the element that <paramref name="locator"/> finds: an interactive
    /// component on the page has rendered it with an event handler on the element or one of its ancestors, and the
    /// circuit, if the page has one, is connected.
    /// </summary>
    /// <remarks>
    /// Use it when only part of the page has to be interactive, for example while another component still waits for
    /// the WebAssembly runtime. The first interactive render can replace the element that the server rendered, so the
    /// method finds the element again until it's interactive. It doesn't check whether the element is enabled. While
    /// the circuit reconnects, no element is interactive.
    /// </remarks>
    /// <param name="locator">The locator of one element.</param>
    /// <param name="timeout">How long to wait. The default is 15 seconds.</param>
    /// <exception cref="TimeoutException">The element isn't interactive in time.</exception>
    public static async Task WaitForInteractiveAsync(this ILocator locator, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(locator);

        await InstallAsync(locator.Page.Context).ConfigureAwait(false);
        var actualTimeout = timeout ?? WaitTimeouts.Default;
        var deadline = Stopwatch.GetTimestamp() + (long)(actualTimeout.TotalSeconds * Stopwatch.Frequency);
        while (true)
        {
            var remaining = GetRemaining(deadline);
            var result = await EvaluateUntilDoneAsync(
                remaining => locator.EvaluateAsync<JsonElement>(
                    $"(element, timeoutMs) => {HelperScript}.waitUntilInteractive(element, timeoutMs)",
                    ToMilliseconds(remaining),
                    new() { Timeout = (float)Math.Max(1, remaining.TotalMilliseconds) }),
                remaining).ConfigureAwait(false);

            switch (GetStatus(result))
            {
                case "interactive":
                    return;
                case "detached" when GetRemaining(deadline) > TimeSpan.Zero:
                    // The interactive render replaced the element, so find it again.
                    continue;
                default:
                    throw await CreateExceptionAsync(
                        locator.Page,
                        result,
                        $"The element of {locator} wasn't interactive within {FormatTimeout(actualTimeout)}.").ConfigureAwait(false);
            }
        }
    }

    // Runs a wait in the page again when a navigation replaces the document that it runs in, until it finishes.
    private static async Task<JsonElement> EvaluateUntilDoneAsync(Func<TimeSpan, Task<JsonElement>> evaluate, TimeSpan timeout)
    {
        var deadline = Stopwatch.GetTimestamp() + (long)(timeout.TotalSeconds * Stopwatch.Frequency);
        while (true)
        {
            try
            {
                return await evaluate(GetRemaining(deadline)).ConfigureAwait(false);
            }
            catch (PlaywrightException exception) when (IsNavigation(exception) && GetRemaining(deadline) > TimeSpan.Zero)
            {
            }
            catch (TimeoutException) when (GetRemaining(deadline) <= TimeSpan.Zero)
            {
                // A locator didn't find its element in time.
                return JsonDocument.Parse("""{ "status": "timeout", "pending": [] }""").RootElement;
            }
        }
    }

    private static bool IsNavigation(PlaywrightException exception)
        => exception.Message.Contains("Execution context was destroyed", StringComparison.Ordinal) ||
            exception.Message.Contains("Cannot find context with specified id", StringComparison.Ordinal) ||
            exception.Message.Contains("navigation", StringComparison.OrdinalIgnoreCase);

    private static string? GetStatus(JsonElement result) => result.GetProperty("status").GetString();

    private static async Task<Exception> CreateExceptionAsync(IPage page, JsonElement result, string message)
    {
        if (GetStatus(result) == "untracked")
        {
            return new InvalidOperationException(
                "Blazor attached the root components of the page before Microsoft.AspNetCore.Components.Testing could observe it. " +
                "Create the browser context with BrowserTest, or load the page again, which the library now observes from its start.");
        }

        var builder = new StringBuilder(message);
        if (result.TryGetProperty("pending", out var pending) && pending.GetArrayLength() > 0)
        {
            builder.Append(" Blazor still had to do this:");
            foreach (var work in pending.EnumerateArray())
            {
                builder.AppendLine().Append("  ").Append(work.GetString());
            }
        }

        if (result.TryGetProperty("invalidFields", out var invalidFields) && invalidFields.GetArrayLength() > 0)
        {
            builder.AppendLine().Append("The page has fields that fail validation, which keeps their form from being submitted:");
            foreach (var field in invalidFields.EnumerateArray())
            {
                builder.AppendLine().Append("  ").Append(field.GetString());
            }
        }

        if (BrowserConsoleExtensions.TryGetRecordedBrowserConsole(page.Context) is { } console)
        {
            var errors = (await console.GetMessagesAsync().ConfigureAwait(false))
                .Where(entry => entry.Level is BrowserConsoleLevel.Error)
                .TakeLast(MaxConsoleErrorsInExceptions)
                .ToArray();
            if (errors.Length > 0)
            {
                builder.AppendLine().Append(CultureInfo.InvariantCulture, $"The last {errors.Length} errors in the browser console:");
                foreach (var error in errors)
                {
                    builder.AppendLine().Append("  ").Append(error.ToString().ReplaceLineEndings(Environment.NewLine + "    "));
                }
            }
        }

        return new TimeoutException(builder.ToString());
    }

    private static TimeSpan GetRemaining(long deadline)
        => TimeSpan.FromSeconds((double)(deadline - Stopwatch.GetTimestamp()) / Stopwatch.Frequency);

    private static double ToMilliseconds(TimeSpan remaining) => Math.Max(0, Math.Floor(remaining.TotalMilliseconds));

    private static string FormatTimeout(TimeSpan timeout) => $"{timeout.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)} seconds";
}
