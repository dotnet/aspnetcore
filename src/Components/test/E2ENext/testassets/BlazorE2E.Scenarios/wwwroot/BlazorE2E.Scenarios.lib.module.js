// The JavaScript initializer of the scenarios. blazor.web.js, blazor.webassembly.js, and blazor.webview.js import the
// initializers of the app's libraries and call them before Blazor starts, so what it defines exists before Blazor
// renders anything, in every host. blazor.web.js calls beforeWebStart, the others call beforeStart.

export function beforeWebStart(options) {
  recordCircuitPausing(options);
  trackDotNetCallsFromQuery();
  configureSignalRTransport(options);
  configureAuthenticationRefresh(options);
  configureBrowserOptionsFromQuery(options);
  configureRuntimeFromQuery(options, /* nested */ true);
  exposeUICulture(options);
  exposeCustomLoggerRequest(options);
  defineCustomElements();
  defineJSRootComponentInitializers(window.Blazor);
  markInitializerCallback('initializer-start', 'Before starting');
}

export function afterWebStarted(blazor) {
  markInitializerCallback('initializer-end', 'After started');
  listenForPreserveContentUpdates(blazor);
  listenForCircuitActivity(blazor);
}

export function beforeStart(options) {
  configureRuntimeFromQuery(options, /* nested */ false);
  exposeUICulture(options);
  exposeCustomLoggerRequest(options);
  exposeLazyLoadingRequest(options);
  defineCustomElements();
  defineJSRootComponentInitializers(window.Blazor);
  markInitializerCallback('initializer-start', 'Before starting');
}

export function afterStarted() {
  markInitializerCallback('initializer-end', 'After started');
}

// Configuration/ConfigureRuntime, on the pages whose URL has the "configure-runtime" query parameter: sets an environment
// variable for the .NET runtime through Blazor.start's configureRuntime option, in blazor.web.js's nested format
// (webAssembly.configureRuntime) or, for blazor.webassembly.js, in its top-level format unless the parameter is
// "nested". Also exposes Blazor's runtime API for the page.
function configureRuntimeFromQuery(options, isWebStart) {
  window.getRuntimeBuildConfiguration = () => Blazor.runtime.runtimeBuildInfo.buildConfiguration;
  const format = new URLSearchParams(location.search).get('configure-runtime');
  if (format === null || !options) {
    return;
  }

  const configureRuntime = dotnet => {
    dotnet.withEnvironmentVariable('CONFIGURE_RUNTIME', 'true');
  };
  if (isWebStart || format === 'nested') {
    options.webAssembly ??= {};
    options.webAssembly.configureRuntime = configureRuntime;
  } else {
    options.configureRuntime = configureRuntime;
  }
}

// BrowserConfiguration, on the pages whose URL has "initializer-*" query parameters: the initializer changes the options
// that the server's browser configuration set, in place or by replacing the "ssr" object, and records that it ran. From
// the Selenium suite's Components.TestServer initializer.
function configureBrowserOptionsFromQuery(options) {
  const query = new URLSearchParams(location.search);
  if (![...query.keys()].some(key => key.startsWith('initializer-'))) {
    return;
  }

  options.ssr ??= {};
  if (query.has('initializer-circuit-log-trace')) {
    options.circuit.logLevel = 0;
    window.circuitLogInitializerRan = true;
  }
  if (query.has('initializer-preserve-dom')) {
    options.ssr.disableDomPreservation = false;
    window.preserveDomInitializerRan = true;
  }
  if (query.has('initializer-inactivity-timeout')) {
    options.ssr.circuitInactivityTimeoutMs = 500;
    window.inactivityTimeoutInitializerRan = true;
  }
  if (query.has('initializer-replace-ssr')) {
    options.ssr = { ...options.ssr, disableDomPreservation: false, circuitInactivityTimeoutMs: 500 };
    window.preserveDomInitializerRan = true;
    window.inactivityTimeoutInitializerRan = true;
  }
  if (query.has('initializer-replace-and-update-ssr')) {
    options.ssr = { ...options.ssr, disableDomPreservation: true, circuitInactivityTimeoutMs: 5000 };
    options.ssr.disableDomPreservation = false;
    options.ssr.circuitInactivityTimeoutMs = 500;
    window.preserveDomInitializerRan = true;
    window.inactivityTimeoutInitializerRan = true;
  }
  if (query.has('initializer-retry-interval')) {
    options.circuit.reconnectionOptions.retryIntervalMilliseconds = () => {
      window.retryIntervalInitializerRan = true;
      return 200;
    };
  }
}

// Circuits/Transports, when the test chooses how the circuit's SignalR connection starts (the "scenarios.signalRTransport"
// option of Blazor.start, which can't take functions from a test): debug logging, and the transport that the client
// allows ("LongPolling" or "WebSockets"), or a WebSocket that fails to connect ("RejectWebSockets"). "Default" keeps the
// transports. From the Selenium suite's Transports page.
function configureSignalRTransport(options) {
  const transport = options?.scenarios?.signalRTransport;
  if (!transport) {
    return;
  }

  options.circuit ??= {};
  options.circuit.configureSignalR = builder => {
    builder.configureLogging('debug');
    switch (transport) {
      case 'LongPolling':
        builder.withUrl('_blazor', 4);
        break;
      case 'WebSockets':
        builder.withUrl('_blazor', 1);
        break;
      case 'RejectWebSockets':
        builder.withUrl('_blazor', { WebSocket: function WebSocketNotAllowed() { throw new Error("Don't allow Websockets."); } });
        break;
    }
  };
}

// Auth/ServerAuthTest, when the test refreshes the circuit's authentication (the "scenarios.authenticationRefresh"
// option of Blazor.start): exposes the circuit's connection as window.authenticationRefreshConnection. With "LongPolling",
// the circuit connects with long polling, without automatic refreshes. With "Timer", the test runs the automatic refresh,
// which the connection schedules five minutes before its authentication expires (in 40 minutes, see
// ServerEndpointScenarios), with window.runAuthenticationRefreshTimer. From the Selenium suite's _ServerHost page.
function configureAuthenticationRefresh(options) {
  const refresh = options?.scenarios?.authenticationRefresh;
  if (!refresh) {
    return;
  }

  if (refresh === 'Timer') {
    const setTimeout = window.setTimeout;
    window.setTimeout = (handler, timeout, ...args) => {
      if (timeout >= 34 * 60 * 1000 && timeout <= 35 * 60 * 1000) {
        window.runAuthenticationRefreshTimer = () => handler(...args);
      }

      return setTimeout(handler, timeout, ...args);
    };
  }

  options.circuit ??= {};
  const configureSignalR = options.circuit.configureSignalR;
  options.circuit.configureSignalR = builder => {
    configureSignalR?.(builder);
    if (refresh === 'LongPolling') {
      builder.withUrl('_blazor', 4).withAuthenticationRefresh({ enableAutoRefresh: false });
    }

    const build = builder.build.bind(builder);
    builder.build = () => {
      const connection = build();
      window.authenticationRefreshConnection = connection;
      return connection;
    };
  };
}

// Globalization, when the test runs the scenarios in a UI culture that isn't their culture (the "scenarios.uiCulture"
// option of Blazor.start): Blazor's applicationCulture sets both cultures of WebAssembly's .NET code, so the app reads the
// UI culture from here and sets it before it runs (ScenarioUICulture).
function exposeUICulture(options) {
  window.getScenarioUICulture = () => options?.scenarios?.uiCulture ?? null;
}

// Configuration/WebAssemblyLoggingTest, when the test asks for the WebAssembly app's custom logger (the
// "scenarios.customLogger" option of Blazor.start): the app registers it when it creates its loggers (ScenarioLogging).
function exposeCustomLoggerRequest(options) {
  window.isScenarioCustomLoggerRequested = () => options?.scenarios?.customLogger === true;
}

// RouterTest, when the test asks the standalone app's router to load assemblies lazily (the "scenarios.lazyLoading"
// option of Blazor.start): the app registers the router's lazy loading enabled (LazyRouteAssemblies).
function exposeLazyLoadingRequest(options) {
  window.isScenarioLazyLoadingRequested = () => options?.scenarios?.lazyLoading === true;
}

// Circuits/AutoPause, on the pages whose URL has the "auto-pause-delay-ms" query parameter: records each call of the
// circuit's pausing handlers, with the visibility of the page at that time, in window.autoPauseEvents, and runs the
// pausing handlers that a test adds to window.autoPausePausingHandlers. With the circuit's activity changes
// (listenForCircuitActivity), window.autoPauseLog has both in order.
function recordCircuitPausing(options) {
  if (!new URLSearchParams(location.search).has('auto-pause-delay-ms')) {
    return;
  }

  window.autoPauseEvents = [];
  window.autoPauseLog = [];
  window.autoPausePausingHandlers = [];
  options.circuit ??= {};
  options.circuit.circuitHandlers = [
    ...(options.circuit.circuitHandlers ?? []),
    {
      onCircuitPausing: async (signal) => {
        window.autoPauseEvents.push({ visibility: document.visibilityState, aborted: signal.aborted });
        window.autoPauseLog.push('pausing');
        await Promise.all(window.autoPausePausingHandlers.map(handler => handler(signal)));
      },
    },
  ];
}

// AutoPause: records the circuit's activity changes in window.autoPauseLog, as "busy" and "idle". Auto-pause waits until
// the circuit is idle before it pauses.
function listenForCircuitActivity(blazor) {
  if (!new URLSearchParams(location.search).has('auto-pause-delay-ms')) {
    return;
  }

  blazor.addEventListener('circuitactivitychanged', event => window.autoPauseLog.push(event.busy ? 'busy' : 'idle'));
}

// Virtualization, on the pages whose URL has the "track-dotnet-calls" query parameter: counts the calls into .NET through
// .NET object references that haven't completed, in window.pendingDotNetCalls. Virtualize reports what it measures this
// way, and Blazor dispatches events this way.
function trackDotNetCallsFromQuery() {
  if (!new URLSearchParams(location.search).has('track-dotnet-calls')) {
    return;
  }

  window.pendingDotNetCalls = 0;
  const prototype = window.DotNet.DotNetObject.prototype;
  const invokeMethodAsync = prototype.invokeMethodAsync;
  prototype.invokeMethodAsync = function (...args) {
    window.pendingDotNetCalls++;
    return invokeMethodAsync.apply(this, args).finally(() => window.pendingDotNetCalls--);
  };
}

// Virtualization: resolves when a virtualized list has settled. Virtualize settles through calls into .NET, renders, the
// browser's observers, animation frames, and a 50 ms throttle of its observers' callbacks. The list has settled when no call
// into .NET is in flight (trackDotNetCallsFromQuery), the scenario's items provider has no request in flight
// (#provider-pending), and nothing in the list and its scroll position has changed for quietMilliseconds, which is longer
// than the throttle and two frames. Checks once per frame.
window.waitForVirtualizeSettled = (container, quietMilliseconds = 100) => new Promise(resolve => {
  const scrollElement = container === document.body ? document.scrollingElement : container;
  let lastChange = performance.now();
  let lastScrollTop = scrollElement.scrollTop;
  const observer = new MutationObserver(() => lastChange = performance.now());
  observer.observe(container, { subtree: true, childList: true, attributes: true, characterData: true });
  const check = () => {
    const pendingProviderRequests = Number(document.getElementById('provider-pending')?.dataset.pending ?? 0);
    if ((window.pendingDotNetCalls ?? 0) > 0 || pendingProviderRequests > 0 || scrollElement.scrollTop !== lastScrollTop) {
      lastScrollTop = scrollElement.scrollTop;
      lastChange = performance.now();
    }

    if (performance.now() - lastChange >= quietMilliseconds) {
      observer.disconnect();
      resolve();
    } else {
      requestAnimationFrame(check);
    }
  };
  requestAnimationFrame(check);
});

// EnhancedNav/PreserveContent, on the pages whose URL has the "preserve-content" query parameter: lets the page count
// Blazor's 'enhancedload' events while it listens. Blazor has an event registry once it has started.
function listenForPreserveContentUpdates(blazor) {
  if (!new URLSearchParams(location.search).has('preserve-content')) {
    return;
  }

  const onEnhancedLoad = () => {
    window.enhancedPageUpdateCount++;
  };

  window.listenForEnhancedUpdates = () => {
    window.enhancedPageUpdateCount = 0;
    blazor.addEventListener('enhancedload', onEnhancedLoad);
  };

  window.stopListeningForEnhancedUpdates = () => {
    blazor.removeEventListener('enhancedload', onEnhancedLoad);
  };
}

// JSInitializersTest checks that Blazor calls the app's initializer before and after it starts, on the pages whose URL
// has the "initializers" query parameter.
function markInitializerCallback(id, text) {
  if (new URLSearchParams(location.search).has('initializers')) {
    const element = document.createElement('p');
    element.id = id;
    element.innerText = text;
    document.body.appendChild(element);
  }
}

// The JavaScript initializer of the JSRootComponents scenarios' 'component-with-many-parameters', which the hosts register
// with RegisterScenarioJSComponents. Blazor calls it when it enables JavaScript root components, as the app starts, so it
// must exist before then. It only records the calls.
function defineJSRootComponentInitializers(blazor) {
  const callLog = [];
  const state = {};

  // JSRootComponents/CannotUpdateParametersOnNonJSRootComponent sets the parameters of a root component that JavaScript
  // didn't add, which the public API can't do, so it captures the renderer's internal interop methods. Only the pages
  // that ask for it do that.
  if (new URLSearchParams(location.search).has('capture-renderer-interop')) {
    const originalAttachWebRendererInterop = blazor._internal.attachWebRendererInterop;
    blazor._internal.attachWebRendererInterop = function (rendererId, interopMethods, ...configuration) {
      state.rendererInterop = interopMethods;
      return originalAttachWebRendererInterop.call(this, rendererId, interopMethods, ...configuration);
    };
  }

  window.myJsRootComponentInitializers = {
    testInitializer(name, parameters) {
      // Just keep track of the info we received so the E2E test can assert it was correct
      callLog.push({ name: name, parameters: parameters });
    },

    getCallLog() {
      return callLog;
    },

    async setRootComponentParameters(componentId, parameters) {
      try {
        await state.rendererInterop.invokeMethodAsync(
          'SetRootComponentParameters',
          componentId,
          Object.keys(parameters).length,
          parameters);
        return null;
      } catch (error) {
        return error.toString();
      }
    }
  };
}

// Custom elements that scenarios render. They must exist before Blazor creates their elements, like the global scripts
// that define them in the Selenium suite's BasicTestApp.
function defineCustomElements() {
  // Used by Events/RenderAttributesBeforeConnectedCallback: it shows whether Blazor set the element's attributes before
  // it added the element to the document.
  defineCustomElement('custom-web-component-data-from-attribute', class extends HTMLElement {
    connectedCallback() {
      const myattribute = this.getAttribute('myattribute') || 'failed';
      this.innerHTML = myattribute;
    }
  });

  // Used by Events/EventDuringBatchRendering: it calls .NET while Blazor adds it to the document.
  defineCustomElement('custom-web-component-performing-js-interop', class extends HTMLElement {
    connectedCallback() {
      this.attachShadow({ mode: 'open' });
      this.shadowRoot.innerHTML = `
        <div style='border: 2px dashed red; margin: 10px 0; padding: 5px; background: #dddddd;'>
          <slot></slot>
        </div>
      `;

      // Since this happens during batch rendering, it will be blocked.
      // In the future we could allow async calls, but this is enough of an edge case
      // that it doesn't need to be implemented currently. Developers who need to do this
      // can wrap their interop call in requestAnimationFrame or setTimeout(..., 0).
      (async function () {
        try {
          await DotNet.invokeMethodAsync('SomeAssembly', 'SomeMethodThatDoesntNeedToExistForThisTest');
        } catch (ex) {
          document.getElementById('web-component-error-log').innerText += ex.toString() + '\n';
        }
      })();
    }
  });

  // Used by RouterTest/Links: a link in an open shadow root, which Blazor's navigation handles like other links.
  defineCustomElement('custom-link-with-shadow-root', class extends HTMLElement {
    connectedCallback() {
      const shadowRoot = this.shadowRoot ?? this.attachShadow({ mode: 'open' });
      const href = this.getAttribute('target-url');
      shadowRoot.innerHTML = `<a href='${href}'>Anchor tag within shadow root</a>`;
    }
  });
}

function defineCustomElement(name, constructor) {
  if (!customElements.get(name)) {
    customElements.define(name, constructor);
  }
}
