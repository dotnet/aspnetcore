// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { Blazor } from './GlobalExports';
import { shouldAutoStart } from './BootCommon';
import { CircuitStartOptions, resolveOptions } from './Platform/Circuits/CircuitStartOptions';
import { setCircuitOptions, startServer } from './Boot.Server.Common';
import { ServerComponentDescriptor, discoverComponents } from './Services/ComponentDescriptorDiscovery';
import * as DotNet from './JSInterop/Microsoft.JSInterop';
import { InitialRootComponentsList } from './Services/InitialRootComponentsList';
import { JSEventRegistry } from './Services/JSEventRegistry';
import { addPendingWorkSource, attachReadiness, notifyReadinessChanged, PendingWork } from './Services/Readiness';
import { isInteractiveRootComponentElement, isRenderedInteractively } from './Rendering/BrowserRenderer';
import { LogicalElement } from './Rendering/LogicalElements';

type BlazorServerStartOptions = Partial<CircuitStartOptions> & { circuit?: Partial<CircuitStartOptions> };

let started = false;
let serverComponents: ServerComponentDescriptor[] = [];

function boot(userOptions?: BlazorServerStartOptions): Promise<void> {
  if (started) {
    throw new Error('Blazor has already started.');
  }
  started = true;

  // Accept the `circuit` property from the blazor.web.js options format
  const normalizedOptions = userOptions?.circuit ?? userOptions;
  const configuredOptions = resolveOptions(normalizedOptions);
  setCircuitOptions(Promise.resolve(configuredOptions || {}));

  serverComponents = discoverComponents(document, 'server') as ServerComponentDescriptor[];
  notifyReadinessChanged();
  const components = new InitialRootComponentsList(serverComponents);
  return startServer(components, JSEventRegistry.create(Blazor));
}

// The components that the circuit hasn't attached yet. Once attached, the renderer reports them until it has rendered them.
function getPendingStartupWork(): PendingWork[] {
  if (!started) {
    return [{ kind: 'start', description: 'Blazor hasn\'t started.' }];
  }

  return serverComponents
    .filter(descriptor => document.contains(descriptor.start) && !isInteractiveRootComponentElement(descriptor.start as unknown as LogicalElement))
    .map((): PendingWork => ({ kind: 'component', description: 'Server component is waiting for the Server renderer to add it.' }));
}

addPendingWorkSource(getPendingStartupWork);
attachReadiness(Blazor, isRenderedInteractively);
Blazor.start = boot;
window['DotNet'] = DotNet;

if (shouldAutoStart()) {
  boot();
}
