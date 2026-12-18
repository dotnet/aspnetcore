// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace BlazorE2E.Scenarios.MixedRenderModes;

public enum CounterRenderMode
{
    ServerPrerendered,
    ServerNonPrerendered,
    WebAssemblyPrerendered,
    WebAssemblyNonPrerendered,
    AutoPrerendered,
    AutoNonPrerendered,
}

public static class CounterRenderModeExtensions
{
    public static IComponentRenderMode ToRenderMode(this CounterRenderMode renderMode) => renderMode switch
    {
        CounterRenderMode.ServerPrerendered => RenderMode.InteractiveServer,
        CounterRenderMode.ServerNonPrerendered => new InteractiveServerRenderMode(prerender: false),
        CounterRenderMode.WebAssemblyPrerendered => RenderMode.InteractiveWebAssembly,
        CounterRenderMode.WebAssemblyNonPrerendered => new InteractiveWebAssemblyRenderMode(prerender: false),
        CounterRenderMode.AutoPrerendered => RenderMode.InteractiveAuto,
        CounterRenderMode.AutoNonPrerendered => new InteractiveAutoRenderMode(prerender: false),
        _ => throw new ArgumentOutOfRangeException(nameof(renderMode), renderMode, null),
    };
}
