// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios.Forms;
using BlazorE2E.Scenarios.PropertyInjection;
using BlazorE2E.Scenarios.RouterTest;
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

        // The validation source generator in this project intercepts this call and registers its resolver for the
        // scenarios' [ValidatableType] models, so their forms validate through Microsoft.Extensions.Validation.
        services.AddValidation();

        // Scoped, so each circuit, WebAssembly app, and web view page has its own gate.
        services.AddScoped<AsyncValidationGate>();
        services.AddTransient<ValidationComponentDI.SaladChef>();

        // The app's router (Routes) uses it, so every host needs it.
        services.AddScoped<OnNavigateScenario>();
        return services;
    }
}
