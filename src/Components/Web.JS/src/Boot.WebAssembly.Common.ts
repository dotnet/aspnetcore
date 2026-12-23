// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { Blazor } from './GlobalExports';
import * as Environment from './Environment';
import { wasmPlatform, dispatcher, getInitializer, invokeAfterSharedMemoryRender, printErr, withSharedMemoryRender } from './Platform/WasmPlatform';
import { renderBatch, getRendererer, attachRootComponentToElement, attachRootComponentToLogicalElement } from './Rendering/Renderer';
import { SharedMemoryRenderBatch } from './Rendering/RenderBatch/SharedMemoryRenderBatch';
import { OutOfProcessRenderBatch } from './Rendering/RenderBatch/OutOfProcessRenderBatch';
import { Pointer } from './Platform/Platform';
import { WebAssemblyStartOptions } from './Platform/WebAssemblyStartOptions';
import { addDispatchEventMiddleware, attachRendererIdResolver } from './Rendering/WebRendererInteropMethods';
import { WebAssemblyComponentDescriptor, WebAssemblyServerOptions, discoverWebAssemblyPersistedState } from './Services/ComponentDescriptorDiscovery';
import { receiveDotNetDataStream } from './StreamingInterop';
import { WebAssemblyComponentAttacher } from './Platform/WebAssemblyComponentAttacher';
import { LoaderConfig } from '@microsoft/dotnet-runtime';
import { RootComponentManager } from './Services/RootComponentManager';
import { WebRendererId } from './Rendering/WebRendererId';

let platformLoadPromise: Promise<void> | undefined;
let loadedWebAssemblyPlatform = false;
let firstUpdate = true;
let waitForRootComponents = false;
let startPromise: Promise<void> | undefined;
let initialBatchId: number | undefined;
let pendingRootUpdates: { operations: string; state: string }[] | undefined;
const reportedStartupFailures = new WeakSet<object>();

export function reportStartupFailure(error: unknown): void {
  if (typeof error === 'object' && error !== null) {
    if (reportedStartupFailures.has(error)) {
      return;
    }
    reportedStartupFailures.add(error);
  }
  printErr(error);
}

let resolveBootConfigPromise: (value: LoaderConfig) => void;
const bootConfigPromise = new Promise<LoaderConfig>(resolve => {
  resolveBootConfigPromise = resolve;
});

let resolveInitialUpdatePromise: (value: string) => void;
const initialUpdatePromise = new Promise<string>(resolve => {
  resolveInitialUpdatePromise = resolve;
});

export function resolveInitialUpdate(value: string, batchId: number): void {
  initialBatchId = batchId;
  pendingRootUpdates = [];
  resolveInitialUpdatePromise(value);
  firstUpdate = false;
}

let optionsConfigured = false;
const { promise: optionsPromise, resolve: resolveOptions } = Promise.withResolvers<
  { options: Partial<WebAssemblyStartOptions> } | { error: unknown }
>();

export function isFirstUpdate() {
  return firstUpdate;
}

export function setWaitForRootComponents(): void {
  waitForRootComponents = true;
}

export function setWebAssemblyOptions(initializersReady: Promise<Partial<WebAssemblyStartOptions>>) {
  if (optionsConfigured) {
    throw new Error('WebAssembly options have already been configured.');
  }
  optionsConfigured = true;
  initializersReady.then(options => resolveOptions({ options }), error => resolveOptions({ error }));
}

export function startWebAssembly(components: RootComponentManager<WebAssemblyComponentDescriptor>, options: WebAssemblyServerOptions | undefined): Promise<void> {
  if (startPromise !== undefined) {
    throw new Error('Blazor WebAssembly has already started.');
  }

  startPromise = startCore(components, options);

  return startPromise;
}

async function startCore(components: RootComponentManager<WebAssemblyComponentDescriptor>, options: WebAssemblyServerOptions | undefined): Promise<void> {
  if (inAuthRedirectIframe()) {
    await new Promise(() => { }); // See inAuthRedirectIframe for explanation
  }

  const platformLoadPromise = loadWebAssemblyPlatformIfNotStarted(options);

  addDispatchEventMiddleware((browserRendererId, eventHandlerId, continuation) => {
    // It's extremely unusual, but an event can be raised while we're in the middle of synchronously applying a
    // renderbatch. For example, a renderbatch might mutate the DOM in such a way as to cause an <input> to lose
    // focus, in turn triggering a 'change' event. It may also be possible to listen to other DOM mutation events
    // that are themselves triggered by the application of a renderbatch.
    const renderer = getRendererer(browserRendererId);
    if (renderer?.eventDelegator.getHandler(eventHandlerId)) {
      invokeAfterSharedMemoryRender(continuation);
    }
  });

  // Configure JS interop
  Blazor._internal.invokeJSJson = invokeJSJson;
  Blazor._internal.endInvokeDotNetFromJS = endInvokeDotNetFromJS;
  Blazor._internal.receiveWebAssemblyDotNetDataStream = receiveWebAssemblyDotNetDataStream;
  Blazor._internal.receiveByteArray = receiveByteArray;

  // Configure environment for execution under WebAssembly with shared-memory rendering
  const platform = Environment.setPlatform(wasmPlatform);
  Blazor.platform = platform;
  Blazor._internal.renderBatch = (browserRendererId: number, batchAddress: Pointer) => {
    // Keep JS-to-.NET calls from reentering managed code while reading raw pointers on the single runtime thread.
    withSharedMemoryRender(() => {
      renderBatch(browserRendererId, new SharedMemoryRenderBatch(batchAddress));
    });
  };

  Blazor._internal.renderBatchOutOfProcess = (browserRendererId: number, batchData: Uint8Array): void => {
    // Uses UTF-16LE string table encoding to avoid UTF-8 transcoding on both sides.
    renderBatch(browserRendererId, new OutOfProcessRenderBatch(batchData, /* useUtf16StringTable */ true));
  };

  Blazor._internal.navigationManager.listenForNavigationEvents(WebRendererId.WebAssembly, async (uri: string, state: string | undefined, intercepted: boolean): Promise<void> => {
    await dispatcher.invokeDotNetStaticMethodAsync(
      'Microsoft.AspNetCore.Components.WebAssembly',
      'NotifyLocationChanged',
      uri,
      state,
      intercepted
    );
  }, async (callId: number, uri: string, state: string | undefined, intercepted: boolean): Promise<void> => {
    const shouldContinueNavigation = await dispatcher.invokeDotNetStaticMethodAsync<boolean>(
      'Microsoft.AspNetCore.Components.WebAssembly',
      'NotifyLocationChangingAsync',
      uri,
      state,
      intercepted
    );

    Blazor._internal.navigationManager.endLocationChanging(callId, shouldContinueNavigation);
  });

  // Leverage the time while we are loading boot.config.json from the network to discover any potentially registered component on
  // the document.
  const componentAttacher = new WebAssemblyComponentAttacher(components);
  Blazor._internal.registeredComponents = {
    getRegisteredComponentsCount: () => componentAttacher.getCount(),
    getAssembly: (id) => componentAttacher.getAssembly(id),
    getTypeName: (id) => componentAttacher.getTypeName(id),
    getParameterDefinitions: (id) => componentAttacher.getParameterDefinitions(id) || '',
    getParameterValues: (id) => componentAttacher.getParameterValues(id) || '',
  };

  Blazor._internal.getPersistedState = () => discoverWebAssemblyPersistedState(document) || '';

  Blazor._internal.getInitialComponentsUpdate = () => initialUpdatePromise;

  Blazor._internal.updateRootComponents = (operations: string, webAssemblyState: string) => {
    Blazor._internal.dotNetExports?.UpdateRootComponentsCore(operations, webAssemblyState);
  };

  Blazor._internal.endUpdateRootComponents = (batchId: number) => {
    components.onAfterUpdateRootComponents?.(batchId);
    if (batchId === initialBatchId) {
      initialBatchId = undefined;
      // The acknowledgement is a managed-to-JS call. Don't reenter the renderer on that stack.
      queueMicrotask(() => {
        const updates = pendingRootUpdates!;
        pendingRootUpdates = undefined;
        for (const { operations, state } of updates) {
          updateWebAssemblyRootComponents(operations, state);
        }
      });
    }
  };

  Blazor._internal.attachRootComponentToElement = (selector, componentId, rendererId) => {
    const element = componentAttacher.resolveRegisteredElement(selector);
    if (!element) {
      attachRootComponentToElement(selector, componentId, rendererId);
    } else {
      attachRootComponentToLogicalElement(rendererId, element, componentId, false);
    }
  };

  try {
    await platformLoadPromise;
    await platform.start();
  } catch (ex) {
    throw new Error(`Failed to start platform. Reason: ${ex}`, { cause: ex });
  }

  const { promise: attached, resolve: resolveAttached } = Promise.withResolvers<void>();
  const { promise: entryPointFailure, reject: rejectEntryPointFailure } = Promise.withResolvers<never>();
  let rendererAttached = false;
  let startupSettled = false;
  attachRendererIdResolver(WebRendererId.WebAssembly, () => {
    rendererAttached = true;
    resolveAttached();
  }, Promise.race([attached, entryPointFailure]));

  function reportEntryPointFailure(error: unknown) {
    reportStartupFailure(error);
    if (!startupSettled) {
      rejectEntryPointFailure(error);
    }
  }

  platform.callEntryPoint().then(() => {
    if (!rendererAttached) {
      reportEntryPointFailure(new Error('The WebAssembly entry point exited before the renderer attached.'));
    }
  }, reportEntryPointFailure);

  try {
    await Promise.race([getInitializer().invokeAfterStartedCallbacks(Blazor), entryPointFailure]);
  } finally {
    startupSettled = true;
  }
}

export function hasStartedWebAssembly(): boolean {
  return startPromise !== undefined;
}

export function waitForBootConfigLoaded(): Promise<LoaderConfig> {
  return platformLoadPromise
    ? Promise.race([bootConfigPromise, platformLoadPromise.then(() => bootConfigPromise)])
    : bootConfigPromise;
}

export function loadWebAssemblyPlatformIfNotStarted(serverOptions: WebAssemblyServerOptions | undefined, justDownload?: boolean): Promise<void> {
  platformLoadPromise ??= (async () => {
    const result = await optionsPromise;
    if ('error' in result) {
      throw result.error;
    }
    const finalOptions = result.options;
    if (!finalOptions.environment) {
      finalOptions.environment = serverOptions?.environmentName ?? undefined;
    }
    if (!finalOptions.applicationCulture) {
      finalOptions.applicationCulture = serverOptions?.applicationCulture;
    }
    const existingConfig = finalOptions.configureRuntime;
    finalOptions.configureRuntime = (config) => {
      existingConfig?.(config);
      if (justDownload) {
        config.withConfig({ maxParallelDownloads: 1 });
      }
      if (serverOptions?.environmentVariables) {
        config.withEnvironmentVariables(serverOptions.environmentVariables);
      }
      if (waitForRootComponents) {
        config.withEnvironmentVariable('__BLAZOR_WEBASSEMBLY_WAIT_FOR_ROOT_COMPONENTS', 'true');
      }
    };
    await wasmPlatform.load(finalOptions, resolveBootConfigPromise, justDownload);
    if (!justDownload) {
      loadedWebAssemblyPlatform = true;
    }
  })();
  return platformLoadPromise;
}

export function hasStartedLoadingWebAssemblyPlatform(): boolean {
  return platformLoadPromise !== undefined;
}

export function hasLoadedWebAssemblyPlatform(): boolean {
  return loadedWebAssemblyPlatform;
}

export function updateWebAssemblyRootComponents(operations: string, webAssemblyState: string): void {
  if (!startPromise) {
    throw new Error('Blazor WebAssembly has not started.');
  }

  if (!Blazor._internal.updateRootComponents) {
    throw new Error('Blazor WebAssembly has not initialized.');
  }

  if (pendingRootUpdates) {
    pendingRootUpdates.push({ operations, state: webAssemblyState });
  } else {
    Blazor._internal.updateRootComponents(operations, webAssemblyState);
  }
}

function invokeJSJson(identifier: string, targetInstanceId: number, resultType: number, argsJson: string, asyncHandle: number, callType: number): string | null {
  if (asyncHandle !== 0) {
    dispatcher.beginInvokeJSFromDotNet(asyncHandle, identifier, argsJson, resultType, targetInstanceId, callType);
    return null;
  } else {
    return dispatcher.invokeJSFromDotNet(identifier, argsJson, resultType, targetInstanceId, callType);
  }
}

function endInvokeDotNetFromJS(callId: string, success: boolean, resultJsonOrErrorMessage: string): void {
  dispatcher.endInvokeDotNetFromJS(callId, success, resultJsonOrErrorMessage);
}

function receiveWebAssemblyDotNetDataStream(streamId: number, data: Uint8Array, bytesRead: number, errorMessage: string): void {
  receiveDotNetDataStream(dispatcher, streamId, data, bytesRead, errorMessage);
}

function receiveByteArray(id: number, data: Uint8Array): void {
  dispatcher.receiveByteArray(id, data);
}

function inAuthRedirectIframe(): boolean {
  // We don't want the .NET runtime to start up a second time inside the AuthenticationService.ts iframe. It uses resources
  // unnecessarily and can lead to errors (#37355), plus the behavior is not well defined as the frame will be terminated shortly.
  // So, if we're in that situation, block the startup process indefinitely so that anything chained to Blazor.start never happens.
  // The detection logic here is based on the equivalent check in AuthenticationService.ts.
  // TODO: Later we want AuthenticationService.ts to become responsible for doing this via a JS initializer. Doing it here is a
  //       tactical fix for .NET 6 so we don't have to change how authentication is initialized.
  if (window.parent !== window && !window.opener && window.frameElement) {
    const settingsJson = window.sessionStorage && window.sessionStorage['Microsoft.AspNetCore.Components.WebAssembly.Authentication.CachedAuthSettings'];
    const settings = settingsJson && JSON.parse(settingsJson);
    return settings && settings.redirect_uri && location.href.startsWith(settings.redirect_uri);
  }

  return false;
}
