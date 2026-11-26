// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { startWeb } from './Boot.Web.Common';
import { Blazor } from './GlobalExports';
import * as DotNet from './JSInterop/Microsoft.JSInterop';
import { WebStartOptions } from './Platform/WebStartOptions';

Blazor.start = (options?: Partial<WebStartOptions>) => startWeb({
  server: { load: () => import('./Services/ServerRenderMode') },
  webAssembly: { load: () => import('./Boot.WebAssembly.Common') },
}, options);

export { Blazor, DotNet };
