// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.ClassicHost.Client;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.Services.AddScoped<PreserveStateService>();

// A Razor page of the host gives the app the root components that it renders with the component tag helper. The app's
// own page (index.html), which hosts it without a server-rendered page, gives it none.
if (builder.RootComponents.Count == 0)
{
    builder.RootComponents.Add<HostedApp>("app");
}

await builder.Build().RunAsync();
