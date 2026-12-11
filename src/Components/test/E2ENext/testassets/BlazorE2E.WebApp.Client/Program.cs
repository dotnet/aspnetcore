// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios;
using BlazorE2E.Scenarios.ErrorNotification;
using BlazorE2E.Scenarios.Globalization;
using BlazorE2E.Scenarios.MixedRenderModes;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.Services.AddScenarioServices();
builder.RootComponents.RegisterScenarioJSComponents();

// The mixed render mode scenarios restore the state that the server persisted for these services.
builder.Services.AddSingleton<InteractiveServerService>();
builder.Services.AddSingleton<InteractiveWebAssemblyService>();
builder.Services.AddSingleton<InteractiveAutoService>();

var host = builder.Build();
ScenarioUICulture.ApplyInWebAssembly(host.Services);
await StartupErrors.ThrowIfRequestedAsync(host.Services.GetRequiredService<NavigationManager>());
await host.RunAsync();
