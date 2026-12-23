// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using TestApp.Components;
using TestApp.Services;

if (Environment.GetEnvironmentVariable("E2E_FAIL_ON_STARTUP") is "1")
{
    Console.WriteLine("Intentional startup failure stdout");
    Console.Error.WriteLine("Intentional startup failure stderr");
    throw new InvalidOperationException("Intentional startup failure");
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddInteractiveWebAssemblyComponents();
builder.Services.AddSingleton<IWeatherService, DefaultWeatherService>();

var app = builder.Build();

app.UseAntiforgery();

// Reports an AppContext switch as the app process sees it, for tests of ServerStartOptions.AppContextSwitches.
app.MapGet("/_test/appcontext-switch/{name}", (string name)
    => AppContext.TryGetSwitch(name, out var isEnabled) ? (isEnabled ? "true" : "false") : "unset");

// Reports a configuration value as the app sees it, for tests of the options that tests start the app with.
app.MapGet("/_test/configuration/{key}", (string key, IConfiguration configuration) => configuration[key] ?? "unset");

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(TestApp.Client._Imports).Assembly);

app.Run();
