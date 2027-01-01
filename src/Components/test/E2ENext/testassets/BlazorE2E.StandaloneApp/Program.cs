// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios;
using BlazorE2E.Scenarios.Auth;
using BlazorE2E.Scenarios.Configuration;
using BlazorE2E.Scenarios.ErrorNotification;
using BlazorE2E.Scenarios.Globalization;
using BlazorE2E.Scenarios.RouterTest;
using BlazorE2E.StandaloneApp;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.Services.AddScenarioServices();
builder.RootComponents.Add<Routes>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");
builder.RootComponents.RegisterScenarioJSComponents();
builder.Logging.AddScenarioLogging(builder.Configuration);

// The auth scenarios get the user that the host signed in.
builder.Services.AddAuthScenarioServices();
builder.Services.AddScoped<AuthenticationStateProvider, HostAuthenticationStateProvider>();

LazyRouteAssemblies.AddInWebAssembly(builder.Services);

var host = builder.Build();
ScenarioUICulture.ApplyInWebAssembly(host.Services);
ProgramCulture.ApplyIfRequested(host.Services.GetRequiredService<NavigationManager>());
await StartupErrors.ThrowIfRequestedAsync(host.Services.GetRequiredService<NavigationManager>());
await host.RunAsync();
