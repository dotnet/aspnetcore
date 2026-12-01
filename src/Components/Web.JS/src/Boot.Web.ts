// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { startWeb } from './Boot.Web.Common';
import { exposeBlazorGlobals, shouldAutoStart } from './BootCommon';
import { Blazor } from './GlobalExports';
import { WebStartOptions } from './Platform/WebStartOptions';
import * as server from './Services/ServerRenderMode';
import * as webAssembly from './Boot.WebAssembly.Common';

function boot(options?: Partial<WebStartOptions>): Promise<void> {
  return startWeb({ server: { module: server }, webAssembly: { module: webAssembly } }, options);
}

Blazor.start = boot;
exposeBlazorGlobals();

if (shouldAutoStart()) {
  boot();
}
