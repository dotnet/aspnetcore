// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/* eslint-disable @typescript-eslint/no-explicit-any */
/* eslint-disable @typescript-eslint/no-non-null-assertion */
/* eslint-disable no-prototype-builtins */
import * as DotNet from '../JSInterop/Microsoft.JSInterop';
import { showErrorNotification } from '../BootErrors';
import { Platform, System_Array, Pointer, System_Object, PlatformApi } from './Platform';
import { WebAssemblyBootResourceType, WebAssemblyStartOptions } from './WebAssemblyStartOptions';
import { Blazor } from '../GlobalExports';
import { fetchAndInvokeInitializers } from '../JSInitializers/JSInitializers.WebAssembly';
import { JSInitializer } from '../JSInitializers/JSInitializers';
import { GlobalizationMode } from '@microsoft/dotnet-runtime';
import type { DotnetModuleConfig, LoaderConfig, ModuleAPI, RuntimeAPI } from '@microsoft/dotnet-runtime';

// initially undefined and only fully initialized after createEmscriptenModuleInstance()
export let dispatcher: DotNet.ICallDispatcher = undefined as any;
let runtime: RuntimeAPI = undefined as any;
let dotnet: any = undefined;
let jsInitializer: JSInitializer;

let deferredRenderEvents: (() => void)[] | undefined;
let textDecoderUtf16: TextDecoder = null as any;

export function getInitializer() {
  return jsInitializer;
}

export const wasmPlatform: Platform = {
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
    const address = getArrayDataPointer(array) + (index * itemSize);
    return address as any as TPtr;
  },

  getObjectFieldsBaseAddress: function getObjectFieldsBaseAddress(referenceTypedObject: System_Object): Pointer {
    return (referenceTypedObject as any + 4) as any as Pointer;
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

    if (!textDecoderUtf16) {
      textDecoderUtf16 = new TextDecoder('utf-16le');
    }
    // TODO-WASM cache interned strings
    // https://github.com/dotnet/runtime/issues/121415
    const length = runtime.getHeapU32(fieldValue as any + 4);
    const ptr = fieldValue + 8;
    const view = runtime.localHeapViewU8();
    return textDecoderUtf16.decode(view.subarray(ptr, ptr + length * 2));
  },

  readStructField: function readStructField<T extends Pointer>(baseAddress: Pointer, fieldOffset?: number): T {
    return ((baseAddress as any as number) + (fieldOffset || 0)) as any as T;
  },
};

export function withSharedMemoryRender(render: () => void): void {
  assertNotRenderingSharedMemoryBatch();
  const events: (() => void)[] = [];
  deferredRenderEvents = events;
  try {
    render();
  } finally {
    deferredRenderEvents = undefined;
    for (const dispatchEvent of events) {
      dispatchEvent();
    }
  }
}

export function invokeAfterSharedMemoryRender(callback: () => void): void {
  if (deferredRenderEvents) {
    deferredRenderEvents.push(callback);
  } else {
    callback();
  }
}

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
  };

  const moduleConfig: DotnetModuleConfig = {
    ...((window['Module'] || {}) as any),
    config,
    out: print,
    err: printErr,
  };

  if (options.applicationCulture) {
    dotnet.withApplicationCulture(options.applicationCulture);
  }

  if (options.environment) {
    dotnet.withApplicationEnvironment(options.environment);
  }

  if (options.loadBootResource) {
    dotnet.withResourceLoader(options.loadBootResource);
  }

  const anyDotnet = (dotnet as any);
  anyDotnet.withModuleConfig(moduleConfig);

  dotnet.withConfigLoaded(async (loadedConfig: LoaderConfig) => {
    if (!loadedConfig.environmentVariables) {
      loadedConfig.environmentVariables = {};
    }

    if (loadedConfig.globalizationMode === GlobalizationMode.Sharded) {
      loadedConfig.environmentVariables['__BLAZOR_SHARDED_ICU'] = '1';
    }

    Blazor._internal.getApplicationEnvironment = () => loadedConfig.applicationEnvironment!;
    Blazor._internal.getApplicationCulture = () => loadedConfig.applicationCulture!;

    onConfigLoaded?.(loadedConfig);

    jsInitializer = await fetchAndInvokeInitializers(options, loadedConfig);
  });
  dotnet.withDownloadResourceProgress(setProgress);

  if (options.configureRuntime) {
    options.configureRuntime(dotnet);
  }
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

  const { setModuleImports, invokeLibraryInitializers } = runtime;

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
  return <number><any>array + 8;
}

function attachInteropInvoker(): void {
  dispatcher = DotNet.attachDispatcher({
    beginInvokeDotNetFromJS: (callId: number, assemblyName: string | null, methodIdentifier: string, dotNetObjectId: any | null, argsJson: string): void => {
      const byteArrays = takeByteArraysToDotNet();
      assertNotRenderingSharedMemoryBatch();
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
        byteArrays.data,
        byteArrays.lengths,
      );
    },
    endInvokeJSFromDotNet: (asyncHandle, succeeded, serializedArgs): void => {
      const byteArrays = takeByteArraysToDotNet();
      Blazor._internal.dotNetExports!.EndInvokeJS(serializedArgs, byteArrays.data, byteArrays.lengths);
    },
    sendByteArray: (id: number, data: Uint8Array): void => {
      // Each serialization of a call's JSON numbers its byte arrays from 0.
      if (id === 0) {
        byteArraysToDotNet = [];
      }
      byteArraysToDotNet!.push(data);
    },
    invokeDotNetFromJS: (assemblyName, methodIdentifier, dotNetObjectId, argsJson) => {
      const byteArrays = takeByteArraysToDotNet();
      assertNotRenderingSharedMemoryBatch();
      return Blazor._internal.dotNetExports!.InvokeDotNet(
        assemblyName ? assemblyName : null,
        methodIdentifier,
        dotNetObjectId ?? 0,
        argsJson,
        byteArrays.data,
        byteArrays.lengths,
      ) as string;
    },
  });
}

// The byte arrays referenced by the JSON of the call or result that is about to be passed to .NET, in the order
// of their ids. They are passed to .NET together with that call or result.
let byteArraysToDotNet: Uint8Array[] | null = null;

export interface ByteArraysToDotNet {
  // The byte arrays concatenated, or the only byte array.
  data: Uint8Array | null;
  lengths: number[] | null;
}

const noByteArraysToDotNet: ByteArraysToDotNet = { data: null, lengths: null };

export function takeByteArraysToDotNet(): ByteArraysToDotNet {
  const byteArrays = byteArraysToDotNet;
  byteArraysToDotNet = null;
  if (!byteArrays) {
    return noByteArraysToDotNet;
  }

  if (byteArrays.length === 1) {
    return { data: byteArrays[0], lengths: [byteArrays[0].length] };
  }

  const lengths = byteArrays.map(byteArray => byteArray.length);
  const data = new Uint8Array(lengths.reduce((total, length) => total + length, 0));
  let offset = 0;
  for (const byteArray of byteArrays) {
    data.set(byteArray, offset);
    offset += byteArray.length;
  }
  return { data, lengths };
}

function assertNotRenderingSharedMemoryBatch(): void {
  if (deferredRenderEvents) {
    throw new Error('Cannot call .NET or start another shared-memory render while a shared-memory batch is being applied.');
  }
}
