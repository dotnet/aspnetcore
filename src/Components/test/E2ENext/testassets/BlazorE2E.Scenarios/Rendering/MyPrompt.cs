// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.JSInterop;

namespace BlazorE2E.Scenarios.Rendering;

/// <summary>
/// A browser API that the package provides to .NET code through JS interop.
/// </summary>
public static class MyPrompt
{
    public static async ValueTask<string> Show(IJSRuntime jsRuntime, string message)
    {
        await using var module = await jsRuntime.InvokeAsync<IJSObjectReference>(
            "import", "./_content/BlazorE2E.Scenarios/rendering/prompt.js");
        return await module.InvokeAsync<string>("showPrompt", message);
    }
}
