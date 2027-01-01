// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Web;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace BlazorE2E.Scenarios.GlobalInteractivity;

/// <summary>
/// Holds a Blazor Web App's WebAssembly app after .NET has started and its navigation manager has read the page's
/// location, but before the renderer runs, when the page that starts it has <c>?delay-webassembly-startup=true</c>.
/// The app waits for <c>window.webAssemblyStartup.wait()</c>, which the test defines and resolves.
/// </summary>
public static class WebAssemblyStartupDelay
{
    public const string QueryParameter = "delay-webassembly-startup";

    public static async Task WaitIfRequestedAsync(IServiceProvider services)
    {
        var navigationManager = services.GetRequiredService<NavigationManager>();
        if (HttpUtility.ParseQueryString(new Uri(navigationManager.Uri).Query)[QueryParameter] != "true")
        {
            return;
        }

        await services.GetRequiredService<IJSRuntime>().InvokeVoidAsync("webAssemblyStartup.wait");
    }
}
