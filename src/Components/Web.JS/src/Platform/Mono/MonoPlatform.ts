// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/* eslint-disable @typescript-eslint/no-explicit-any */
/* eslint-disable @typescript-eslint/no-non-null-assertion */
/* eslint-disable no-prototype-builtins */
import * as DotNet from '../../JSInterop/Microsoft.JSInterop';
import { attachDebuggerHotkey } from './MonoDebugger';
import { showErrorNotification } from '../../BootErrors';
import { Platform, System_Array, Pointer, System_Object, HeapLock, PlatformApi } from '../Platform';
import { WebAssemblyBootResourceType, WebAssemblyStartOptions } from '../WebAssemblyStartOptions';
import { Blazor } from '../../GlobalExports';
import { fetchAndInvokeInitializers } from '../../JSInitializers/JSInitializers.WebAssembly';
import { JSInitializer } from '../../JSInitializers/JSInitializers';
import { GlobalizationMode } from '@microsoft/dotnet-runtime';
import type { DotnetModuleConfig, LoaderConfig, ModuleAPI, RuntimeAPI } from '@microsoft/dotnet-runtime';

// initially undefined and only fully initialized after createEmscriptenModuleInstance()
export let dispatcher: DotNet.ICallDispatcher = undefined as any;
let MONO_INTERNAL: any = undefined as any;
let isMonoRuntime = true;
let runtime: RuntimeAPI = undefined as any;
let dotnet: any = undefined;
let jsInitializer: JSInitializer;

let currentHeapLock: MonoHeapLock | null = null;
let textDecoderUtf16: TextDecoder = null as any;

export function getInitializer() {
  return jsInitializer;
}

export const monoPlatform: Platform = {
  load: function load(options: Partial<WebAssemblyStartOptions>, onConfigLoaded?: (loadedConfig: LoaderConfig) => void, justDownload?: boolean): Promise<void> {
    return createRuntimeInstance(options, onConfigLoaded, justDownload);
  },

  start: function start() {
    return configureRuntimeInstance();
  },

  callEntryPoint: async function callEntryPoint(): Promise<any> {
    try {
      await runtime.runMain(runtime.getConfig().mainAssemblyName!, []);
    } catch (error) {
      console.error(error);
      showErrorNotification();
    }
  },

  getArrayEntryPtr: function getArrayEntryPtr<TPtr extends Pointer>(array: System_Array<TPtr>, index: number, itemSize: number): TPtr {
    const address = isMonoRuntime
      ? getArrayDataPointer(array) + 4 + index * itemSize
      : getArrayDataPointer(array) + (index * itemSize);
    return address as any as TPtr;
  },

  getObjectFieldsBaseAddress: function getObjectFieldsBaseAddress(referenceTypedObject: System_Object): Pointer {
    return (isMonoRuntime
      ? (referenceTypedObject as any + 8)
      : (referenceTypedObject as any + 4)) as any as Pointer;
  },

  readInt16Field: function readHeapInt16(baseAddress: Pointer, fieldOffset?: number): number {
    return runtime.getHeapI16((baseAddress as any) + (fieldOffset || 0));
  },

  readInt32Field: function readHeapInt32(baseAddress: Pointer, fieldOffset?: number): number {
    return runtime.getHeapI32((baseAddress as any) + (fieldOffset || 0));
  },

  readUint64Field: function readHeapUint64(baseAddress: Pointer, fieldOffset?: number): number {
    return runtime.getHeapU52((baseAddress as any) + (fieldOffset || 0));
  },

  readObjectField: function readObjectField<T extends System_Object>(baseAddress: Pointer, fieldOffset?: number): T {
    return runtime.getHeapU32((baseAddress as any) + (fieldOffset || 0)) as any as T;
  },

  readStringField: function readStringField(baseAddress: Pointer, fieldOffset?: number): string | null {
    const fieldValue = runtime.getHeapU32((baseAddress as any) + (fieldOffset || 0));
    if (fieldValue === 0) {
      return null;
    }

    if (!isMonoRuntime) {
      if (!textDecoderUtf16) {
        textDecoderUtf16 = new TextDecoder('utf-16le');
      }
      // TODO-WASM cache interned strings
      // https://github.com/dotnet/runtime/issues/121415
      const length = runtime.getHeapU32(fieldValue as any + 4);
      const ptr = fieldValue + 8;
      const view = runtime.localHeapViewU8();
      return textDecoderUtf16.decode(view.subarray(ptr, ptr + length * 2));
    }

    return MONO_INTERNAL.monoStringToStringUnsafe(fieldValue);
  },

  readStructField: function readStructField<T extends Pointer>(baseAddress: Pointer, fieldOffset?: number): T {
    return ((baseAddress as any as number) + (fieldOffset || 0)) as any as T;
  },

  beginHeapLock: function beginHeapLock() {
    assertHeapIsNotLocked();
    currentHeapLock = MonoHeapLock.create();
    return currentHeapLock;
  },

  invokeWhenHeapUnlocked: function invokeWhenHeapUnlocked(callback) {
    // This is somewhat like a sync context. If we're not locked, just pass through the call directly.
    if (!currentHeapLock) {
      callback();
    } else {
      currentHeapLock.enqueuePostReleaseAction(callback);
    }
  },
};

async function importDotnetJs(startOptions: Partial<WebAssemblyStartOptions>): Promise<ModuleAPI> {
  const browserSupportsNativeWebAssembly = typeof WebAssembly !== 'undefined' && WebAssembly.validate;
  if (!browserSupportsNativeWebAssembly) {
    throw new Error('This browser does not support WebAssembly.');
  }


  // Allow overriding the URI from which the dotnet.*.js file is loaded
  if (startOptions.loadBootResource) {
    const resourceType: WebAssemblyBootResourceType = 'dotnetjs';
    const customSrc = startOptions.loadBootResource(resourceType, 'dotnet.js', '_framework/dotnet.js', '', 'js-module-dotnet');
    if (typeof (customSrc) === 'string') {
      const absoluteSrc = (new URL(customSrc, document.baseURI)).toString();
      return await import(/* webpackIgnore: true */ absoluteSrc);
    } else if (customSrc) {
      // Since we must load this via a import, it's only valid to supply a URI (and not a Request, say)
      throw new Error(`For a ${resourceType} resource, custom loaders must supply a URI string.`);
    }
  }

  // eslint-disable-next-line @typescript-eslint/ban-ts-comment
  // @ts-ignore: This dynamic import is handled at runtime and does not need a type declaration.
  return await import(/* webpackIgnore: true */ './dotnet.js');
}

async function createRuntimeInstance(options: Partial<WebAssemblyStartOptions>, onConfigLoaded?: (loadedConfig: LoaderConfig) => void, justDownload?: boolean): Promise<void> {
  const module = await importDotnetJs(options);
  dotnet = module.dotnet;
  const config: LoaderConfig = {
    maxParallelDownloads: 1000000, // disable throttling parallel downloads
    enableDownloadRetry: false, // disable retry downloads
  };

  type ConfigLoadedCallback = (config: LoaderConfig) => void | Promise<void>;
  const moduleConfig: DotnetModuleConfig & { onConfigLoaded?: ConfigLoadedCallback } = {
    ...((window['Module'] || {}) as any),
    config,
    out: print,
    err: printErr,
  };

  if (options.loadBootResource) {
    dotnet.withResourceLoader(options.loadBootResource);
  }

  const onModuleConfigLoaded = moduleConfig.onConfigLoaded;
  if (onModuleConfigLoaded) {
    // Keep the runtime's legacy callback reset, but invoke it after applying the startup options.
    moduleConfig.onConfigLoaded = () => undefined;
  }

  const anyDotnet = (dotnet as any);
  anyDotnet.withModuleConfig(moduleConfig);

  const configLoadedCallbacks: ConfigLoadedCallback[] = [];

  async function captureConfigLoadedCallbacks(action: () => void | Promise<void>) {
    const withConfigLoaded = dotnet.withConfigLoaded;
    // The runtime has already snapshotted its callbacks when initializers run.
    dotnet.withConfigLoaded = (callback?: ConfigLoadedCallback) => {
      if (callback) {
        configLoadedCallbacks.push(callback);
      }
      return dotnet;
    };
    try {
      await action();
    } finally {
      dotnet.withConfigLoaded = withConfigLoaded;
    }
  }

  dotnet.withConfigLoaded(async (loadedConfig: LoaderConfig) => {
    const defaultEnvironment = loadedConfig.applicationEnvironment;
    const defaultApplicationCulture = loadedConfig.applicationCulture;

    if (options.applicationCulture) {
      dotnet.withApplicationCulture(options.applicationCulture);
    }

    if (options.environment) {
      dotnet.withApplicationEnvironment(options.environment);
    }

    if (options.configureRuntime) {
      const configureRuntime = options.configureRuntime;
      let invoked = false;

      // Initializers may decorate this callback after its initial invocation.
      options.configureRuntime = builder => {
        if (!invoked) {
          invoked = true;
          configureRuntime.call(options, builder);
        }
      };
      await captureConfigLoadedCallbacks(() => options.configureRuntime!(dotnet));
    }

    await onModuleConfigLoaded?.(loadedConfig);

    if (!loadedConfig.environmentVariables) {
      loadedConfig.environmentVariables = {};
    }

    if (loadedConfig.globalizationMode === GlobalizationMode.Sharded) {
      loadedConfig.environmentVariables['__BLAZOR_SHARDED_ICU'] = '1';
    }

    Blazor._internal.getApplicationEnvironment = () => loadedConfig.applicationEnvironment!;
    Blazor._internal.getApplicationCulture = () => loadedConfig.applicationCulture!;

    onConfigLoaded?.(loadedConfig);

    // Capture the option values before invoking initializers. The JS initializer's
    // beforeStart may replace any of these on options, and we want the new values
    // to take effect for resource loading, runtime configuration, and
    // environment/culture reads during startup. The initial values were already
    // applied to the dotnet host builder above, so we only re-apply on change.
    const initialLoadBootResource = options.loadBootResource;
    const initialEnvironment = options.environment;
    const initialApplicationCulture = options.applicationCulture;
    const initialConfigureRuntime = options.configureRuntime;

    jsInitializer = await fetchAndInvokeInitializers(options, loadedConfig);

    if (options.loadBootResource !== initialLoadBootResource) {
      dotnet.withResourceLoader(options.loadBootResource);
    }

    if (options.environment !== initialEnvironment) {
      const environment = options.environment ?? defaultEnvironment;
      dotnet.withApplicationEnvironment(environment);
      loadedConfig.applicationEnvironment = environment;
    }

    if (options.applicationCulture !== initialApplicationCulture) {
      const applicationCulture = options.applicationCulture ?? defaultApplicationCulture;
      dotnet.withApplicationCulture(applicationCulture);
      loadedConfig.applicationCulture = applicationCulture;
    }

    if (options.configureRuntime && options.configureRuntime !== initialConfigureRuntime) {
      await captureConfigLoadedCallbacks(() => options.configureRuntime!(dotnet));
    }
  });
  dotnet.withDownloadResourceProgress(setProgress);

  // Preserve the order of callbacks registered before startup and by initializers.
  dotnet.withConfigLoaded(async (loadedConfig: LoaderConfig) => {
    await captureConfigLoadedCallbacks(async () => {
      for (const callback of [...configLoadedCallbacks]) {
        await callback(loadedConfig);
      }
    });
  });

  if (justDownload) {
    await dotnet.download(true);
  } else {
    runtime = await dotnet.create();
  }
}

async function configureRuntimeInstance(): Promise<PlatformApi> {
  if (!runtime) {
    runtime = await dotnet.create();
  }
  if (!runtime) {
    throw new Error('The runtime must be loaded before it gets configured.');
  }

  const { setModuleImports, INTERNAL: mono_internal, getConfig, invokeLibraryInitializers } = runtime;
  MONO_INTERNAL = mono_internal;
  isMonoRuntime = typeof MONO_INTERNAL.monoStringToStringUnsafe === 'function';

  attachDebuggerHotkey(getConfig());

  Blazor.runtime = runtime;
  Blazor._internal.dotNetCriticalError = printErr;
  setModuleImports('blazor-internal', {
    Blazor: { _internal: Blazor._internal },
  });
  const exports = await runtime.getAssemblyExports('Microsoft.AspNetCore.Components.WebAssembly');
  Object.assign(Blazor._internal, {
    dotNetExports: {
      ...exports.Microsoft.AspNetCore.Components.WebAssembly.Services.DefaultWebAssemblyJSRuntime,
    },
  });
  attachInteropInvoker();

  return {
    invokeLibraryInitializers,
  };
}

function setProgress(resourcesLoaded, totalResources) {
  const percentage = resourcesLoaded / totalResources * 100;
  document.documentElement.style.setProperty('--blazor-load-percentage', `${percentage}%`);
  document.documentElement.style.setProperty('--blazor-load-percentage-text', `"${Math.floor(percentage)}%"`);
}

const suppressMessages = ['DEBUGGING ENABLED'];
const print = line => (suppressMessages.indexOf(line) < 0 && console.log(line));
export const printErr = line => {
  // If anything writes to stderr, treat it as a critical exception. The underlying runtime writes
  // to stderr if a truly critical problem occurs outside .NET code. Note that .NET unhandled
  // exceptions also reach this, but via a different code path - see dotNetCriticalError below.
  console.error(line || '(null)');
  showErrorNotification();
};

function getArrayDataPointer<T>(array: System_Array<T>): number {
  if (isMonoRuntime) {
    return <number><any>array + 12;
  } else {
    return <number><any>array + 8;
  }
}

function attachInteropInvoker(): void {
  dispatcher = DotNet.attachDispatcher({
    beginInvokeDotNetFromJS: (callId: number, assemblyName: string | null, methodIdentifier: string, dotNetObjectId: any | null, argsJson: string): void => {
      assertHeapIsNotLocked();
      if (!dotNetObjectId && !assemblyName) {
        throw new Error('Either assemblyName or dotNetObjectId must have a non null value.');
      }
      // As a current limitation, we can only pass 4 args. Fortunately we only need one of
      // 'assemblyName' or 'dotNetObjectId', so overload them in a single slot
      const assemblyNameOrDotNetObjectId: string = dotNetObjectId
        ? dotNetObjectId.toString()
        : assemblyName;

      Blazor._internal.dotNetExports!.BeginInvokeDotNet!(
        callId ? callId.toString() : null,
        assemblyNameOrDotNetObjectId,
        methodIdentifier,
        argsJson,
      );
    },
    endInvokeJSFromDotNet: (asyncHandle, succeeded, serializedArgs): void => {
      Blazor._internal.dotNetExports!.EndInvokeJS(serializedArgs);
    },
    sendByteArray: (id: number, data: Uint8Array): void => {
      Blazor._internal.dotNetExports!.ReceiveByteArrayFromJS(id, data);
    },
    invokeDotNetFromJS: (assemblyName, methodIdentifier, dotNetObjectId, argsJson) => {
      assertHeapIsNotLocked();
      return Blazor._internal.dotNetExports!.InvokeDotNet(
        assemblyName ? assemblyName : null,
        methodIdentifier,
        dotNetObjectId ?? 0,
        argsJson,
      ) as string;
    },
  });
}

function assertHeapIsNotLocked() {
  if (currentHeapLock) {
    throw new Error('Assertion failed - heap is currently locked');
  }
}

class MonoHeapLock implements HeapLock {
  // eslint-disable-next-line @typescript-eslint/ban-types
  private postReleaseActions?: Function[];

  // eslint-disable-next-line @typescript-eslint/ban-types
  enqueuePostReleaseAction(callback: Function): void {
    if (!this.postReleaseActions) {
      this.postReleaseActions = [];
    }

    this.postReleaseActions.push(callback);
  }

  release() {
    if (currentHeapLock !== this) {
      throw new Error('Trying to release a lock which isn\'t current');
    }

    if (isMonoRuntime) {
      MONO_INTERNAL.mono_wasm_gc_unlock();
    }

    currentHeapLock = null;

    while (this.postReleaseActions?.length) {
      const nextQueuedAction = this.postReleaseActions.shift()!;

      // It's possible that the action we invoke here might itself take a succession of heap locks,
      // but since heap locks must be released synchronously, by the time we get back to this stack
      // frame, we know the heap should no longer be locked.
      nextQueuedAction();
      assertHeapIsNotLocked();
    }
  }

  static create(): MonoHeapLock {
    if (isMonoRuntime) {
      MONO_INTERNAL.mono_wasm_gc_lock();
    }
    return new MonoHeapLock();
  }
}
