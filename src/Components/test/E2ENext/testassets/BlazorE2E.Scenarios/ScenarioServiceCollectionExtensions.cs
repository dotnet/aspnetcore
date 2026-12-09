// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios.PropertyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace BlazorE2E.Scenarios;

/// <summary>
/// Registers the services that the scenarios need in every host: the Blazor Web App (on the server and in
/// WebAssembly), the standalone WebAssembly app, and the WebView app.
/// </summary>
public static class ScenarioServiceCollectionExtensions
{
    public static IServiceCollection AddScenarioServices(this IServiceCollection services)
    {
        TestKeyedService.Register(services);
        return services;
    }
}
