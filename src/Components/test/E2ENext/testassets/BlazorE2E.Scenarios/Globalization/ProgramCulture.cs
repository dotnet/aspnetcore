// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Web;
using Microsoft.AspNetCore.Components;

namespace BlazorE2E.Scenarios.Globalization;

/// <summary>
/// Changes the culture in the WebAssembly app's <c>Program</c>, like an app that sets its culture there, when the page
/// that starts it has <c>?dotnet-culture=&lt;name&gt;</c>. The app has only the ICU data of the culture that it started
/// with, so the host fails it when it runs. The standalone app calls it before it runs.
/// </summary>
public static class ProgramCulture
{
    public const string QueryParameter = "dotnet-culture";

    public static void ApplyIfRequested(NavigationManager navigationManager)
    {
        if (HttpUtility.ParseQueryString(new Uri(navigationManager.Uri).Query)[QueryParameter] is { Length: > 0 } name)
        {
            var culture = new CultureInfo(name);
            CultureInfo.DefaultThreadCurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
        }
    }
}
