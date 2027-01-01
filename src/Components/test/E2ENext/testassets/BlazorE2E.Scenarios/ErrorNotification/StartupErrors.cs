// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Web;
using Microsoft.AspNetCore.Components;

namespace BlazorE2E.Scenarios.ErrorNotification;

/// <summary>
/// Makes a WebAssembly app fail while it starts, like an app whose startup code throws, when the page that starts it
/// has <c>?startup-error=sync</c> or <c>?startup-error=async</c>. The WebAssembly hosts call it before they run the
/// app.
/// </summary>
public static class StartupErrors
{
    public const string QueryParameter = "startup-error";

    public const string SyncExceptionMessage = "This is a synchronous startup exception";

    public const string AsyncExceptionMessage = "This is an asynchronous startup exception";

    public static async Task ThrowIfRequestedAsync(NavigationManager navigationManager)
    {
        var error = HttpUtility.ParseQueryString(new Uri(navigationManager.Uri).Query)[QueryParameter];
        if (error is null)
        {
            return;
        }

        // Before the first await, so the app's Main fails before it yields.
        if (error == "sync")
        {
            throw new InvalidTimeZoneException(SyncExceptionMessage);
        }

        await Task.Yield();

        if (error == "async")
        {
            throw new InvalidTimeZoneException(AsyncExceptionMessage);
        }
    }
}
