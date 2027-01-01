// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace BlazorE2E.Scenarios.Globalization;

/// <summary>
/// The UI culture that a test runs the scenarios in, when it isn't their culture
/// (<see cref="GlobalizationBindCases.CultureConfigurationKey"/>). The hosts read it from the app's configuration. Blazor's
/// <c>applicationCulture</c> sets both cultures of WebAssembly's .NET code, so the WebAssembly apps read the UI culture
/// from the scenarios' JavaScript initializer, which gets it from the options of <c>Blazor.start</c>.
/// </summary>
public static class ScenarioUICulture
{
    public const string ConfigurationKey = "Globalization:UICulture";

    /// <summary>
    /// Sets the UI culture of WebAssembly's .NET code, if the test chose one. Call it before the host runs, which loads the
    /// resources of the current culture and UI culture.
    /// </summary>
    public static void ApplyInWebAssembly(IServiceProvider services)
    {
        var js = (IJSInProcessRuntime)services.GetRequiredService<IJSRuntime>();
        if (js.Invoke<string?>("getScenarioUICulture") is { Length: > 0 } uiCulture)
        {
            CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
        }
    }
}
