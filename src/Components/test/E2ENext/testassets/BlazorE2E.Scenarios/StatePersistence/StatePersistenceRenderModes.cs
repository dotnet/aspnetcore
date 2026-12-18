// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace BlazorE2E.Scenarios.StatePersistence;

internal static class StatePersistenceRenderModes
{
    // The render-mode query parameter of the state persistence pages.
    public static IComponentRenderMode? FromQuery(string? renderMode) => renderMode switch
    {
        null or "" => null,
        "server" => RenderMode.InteractiveServer,
        "wasm" => RenderMode.InteractiveWebAssembly,
        "auto" => RenderMode.InteractiveAuto,
        _ => throw new ArgumentException($"Invalid render mode: {renderMode}", nameof(renderMode)),
    };
}
