// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { Blazor } from './GlobalExports';
import * as DotNet from './JSInterop/Microsoft.JSInterop';

export function exposeBlazorGlobals(): void {
  window['Blazor'] = Blazor;
  window['DotNet'] = DotNet;
}

// Tells you if the script was added without <script src="..." autostart="false"></script>
export function shouldAutoStart(): boolean {
  return !!(document &&
    document.currentScript &&
    document.currentScript.getAttribute('autostart') !== 'false');
}
