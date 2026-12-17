// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using Microsoft.Playwright;

namespace DojoClient.E2E.Tests.Infrastructure;

internal static class BlazorInteractivity
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    // Waits until Blazor handles the element's events, which it does once the element's component renders interactively.
    // Blazor keeps the event handlers of an element in its '_blazorEvents_<renderer>' properties. The locator finds the
    // element again on each check, because Blazor replaces the prerendered elements when the component becomes interactive.
    public static async Task WaitForInteractiveAsync(this ILocator locator)
    {
        var elapsed = Stopwatch.StartNew();
        while (!await locator.EvaluateAsync<bool>("element => Object.getOwnPropertyNames(element).some(name => name.startsWith('_blazorEvents_'))"))
        {
            if (elapsed.Elapsed > Timeout)
            {
                throw new TimeoutException($"{locator} didn't become interactive in {Timeout.TotalSeconds} seconds.");
            }

            await Task.Delay(100);
        }
    }
}
