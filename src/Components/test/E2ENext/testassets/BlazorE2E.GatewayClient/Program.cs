// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.GatewayClient;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.AddBlazorClientServiceDefaults();

// Service discovery resolves the API's address from the services__weatherapi__http__0 environment variable, which the
// app gets from the gateway's configuration endpoint.
builder.Services.AddHttpClient("weatherapi", client => client.BaseAddress = new Uri("http://weatherapi"));

await builder.Build().RunAsync();
