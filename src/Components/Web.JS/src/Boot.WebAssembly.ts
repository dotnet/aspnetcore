// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/* eslint-disable array-element-newline */
import { Blazor } from './GlobalExports';
import { shouldAutoStart } from './BootCommon';
import { WebAssemblyStartOptions } from './Platform/WebAssemblyStartOptions';
import { haveInitialRootComponentsBeenAttached, setWebAssemblyOptions, startWebAssembly } from './Boot.WebAssembly.Common';
import { WebAssemblyComponentDescriptor, discoverComponents, discoverWebAssemblyOptions } from './Services/ComponentDescriptorDiscovery';
import * as DotNet from './JSInterop/Microsoft.JSInterop';
import { InitialRootComponentsList } from './Services/InitialRootComponentsList';
import { JSEventRegistry } from './Services/JSEventRegistry';
import { printErr } from './Platform/Mono/MonoPlatform';
import { addPendingWorkSource, attachReadiness, notifyReadinessChanged, PendingWork } from './Services/Readiness';
import { isRenderedInteractively } from './Rendering/BrowserRenderer';

type BlazorWebAssemblyStartOptions = Partial<WebAssemblyStartOptions> & { webAssembly?: Partial<WebAssemblyStartOptions> };

let started = false;

async function boot(options?: BlazorWebAssemblyStartOptions): Promise<void> {
  if (started) {
    throw new Error('Blazor has already started.');
  }
  started = true;
  notifyReadinessChanged();

  // Accept the `webAssembly` property from the blazor.web.js options format
  const normalizedOptions = options?.webAssembly ?? options ?? {};
  setWebAssemblyOptions(Promise.resolve(normalizedOptions));

  JSEventRegistry.create(Blazor);
  const webAssemblyComponents = discoverComponents(document, 'webassembly') as WebAssemblyComponentDescriptor[];
  const webAssemblyOptions = discoverWebAssemblyOptions(document);

  const components = new InitialRootComponentsList(webAssemblyComponents);
  await startWebAssembly(components, webAssemblyOptions);
}

// Once .NET has attached the root components, the renderer reports them until it has rendered them.
function getPendingStartupWork(): PendingWork[] {
  if (!started) {
    return [{ kind: 'start', description: 'Blazor hasn\'t started.' }];
  }

  if (!haveInitialRootComponentsBeenAttached()) {
    return [{ kind: 'start', description: 'The app is starting.' }];
  }

  return [];
}

addPendingWorkSource(getPendingStartupWork);
attachReadiness(Blazor, isRenderedInteractively);
Blazor.start = boot;
window['DotNet'] = DotNet;

if (shouldAutoStart()) {
  boot().catch(printErr);
}
