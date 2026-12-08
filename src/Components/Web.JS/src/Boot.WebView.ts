// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import * as DotNet from './JSInterop/Microsoft.JSInterop';
import { Blazor } from './GlobalExports';
import { shouldAutoStart } from './BootCommon';
import { internalFunctions as navigationManagerFunctions } from './Services/NavigationManager';
import { startIpcReceiver } from './Platform/WebView/WebViewIpcReceiver';
import { sendAttachPage, sendBeginInvokeDotNetFromJS, sendEndInvokeJSFromDotNet, sendByteArray, sendLocationChanged, sendLocationChanging } from './Platform/WebView/WebViewIpcSender';
import { fetchAndInvokeInitializers } from './JSInitializers/JSInitializers.WebView';
import { receiveDotNetDataStream } from './StreamingInterop';
import { WebRendererId } from './Rendering/WebRendererId';
import { addPendingWorkSource, attachReadiness, notifyReadinessChanged, PendingWork } from './Services/Readiness';
import { isRenderedInteractively } from './Rendering/BrowserRenderer';

let started = false;
let hasAttachedInitialRootComponents = false;

export let dispatcher: DotNet.ICallDispatcher;

async function boot(): Promise<void> {
  if (started) {
    throw new Error('Blazor has already started.');
  }
  started = true;
  notifyReadinessChanged();

  dispatcher = DotNet.attachDispatcher({
    beginInvokeDotNetFromJS: sendBeginInvokeDotNetFromJS,
    endInvokeJSFromDotNet: sendEndInvokeJSFromDotNet,
    sendByteArray: sendByteArray,
  });

  const jsInitializer = await fetchAndInvokeInitializers();

  startIpcReceiver();

  Blazor._internal.receiveWebViewDotNetDataStream = receiveWebViewDotNetDataStream;

  navigationManagerFunctions.enableNavigationInterception(WebRendererId.WebView);
  navigationManagerFunctions.listenForNavigationEvents(WebRendererId.WebView, sendLocationChanged, sendLocationChanging);

  sendAttachPage(navigationManagerFunctions.getBaseURI(), navigationManagerFunctions.getLocationHref());
  await jsInitializer.invokeAfterStartedCallbacks(Blazor);
}

function receiveWebViewDotNetDataStream(streamId: number, data: any, bytesRead: number, errorMessage: string): void {
  receiveDotNetDataStream(dispatcher, streamId, data, bytesRead, errorMessage);
}

// .NET attaches the root components when the page attaches, so only it knows when it has attached all of them.
export function endAttachPage(): void {
  hasAttachedInitialRootComponents = true;
  notifyReadinessChanged();
}

// Once .NET has attached the root components, the renderer reports them until it has rendered them.
function getPendingStartupWork(): PendingWork[] {
  if (!started) {
    return [{ kind: 'start', description: 'Blazor hasn\'t started.' }];
  }

  if (!hasAttachedInitialRootComponents) {
    return [{ kind: 'start', description: 'The app is attaching the page.' }];
  }

  return [];
}

addPendingWorkSource(getPendingStartupWork);
attachReadiness(Blazor, isRenderedInteractively);
Blazor.start = boot;
window['DotNet'] = DotNet;

if (shouldAutoStart()) {
  boot();
}
