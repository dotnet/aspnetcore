// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net.Http;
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

// Another app that this one calls, as a front end calls its backend, for tests of the test session on outgoing calls.
builder.Services.AddHttpClient("backend", client => client.BaseAddress = new Uri(builder.Configuration["Backend:Url"] ?? "http://localhost/"));

// The same backend by a service discovery name, as the Aspire templates call their API. Service discovery resolves
// "backend" from the services:backend:http:0 configuration value.
builder.Services.AddServiceDiscovery();
builder.Services.AddHttpClient("backend-by-name", client => client.BaseAddress = new Uri("http://backend/"))
    .AddServiceDiscovery();

// An API's CORS policy that allows only its own request headers, for tests of calls from the browser to another origin.
builder.Services.AddCors(options => options.AddPolicy("api", policy => policy
    .SetIsOriginAllowed(origin => new Uri(origin).IsLoopback)
    .WithHeaders("Content-Type")));

var app = builder.Build();

app.UseAntiforgery();
app.UseCors();

// Reports an AppContext switch as the app process sees it, for tests of ServerStartOptions.AppContextSwitches.
app.MapGet("/_test/appcontext-switch/{name}", (string name)
    => AppContext.TryGetSwitch(name, out var isEnabled) ? (isEnabled ? "true" : "false") : "unset");

// Reports a configuration value as the app sees it, for tests of the options that tests start the app with.
app.MapGet("/_test/configuration/{key}", (string key, IConfiguration configuration) => configuration[key] ?? "unset");

// Reports the test session of the request as the app's test infrastructure reads it from the request header, for tests
// of the test session on calls from another app.
app.MapGet("/_test/session", (HttpRequest request) => request.Headers["X-Test-Session"].ToString() is { Length: > 0 } session ? session : "none");

// Reports the test session that the backend sees, from a request of this app.
app.MapGet("/call-backend", (IHttpClientFactory httpClients) => httpClients.CreateClient("backend").GetStringAsync("_test/session"));

// The same, by the backend's service discovery name.
app.MapGet("/call-backend-by-name", (IHttpClientFactory httpClients) => httpClients.CreateClient("backend-by-name").GetStringAsync("_test/session"));

// An API endpoint with the CORS policy above.
app.MapGet("/api/ping", () => "pong").RequireCors("api");

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(TestApp.Client._Imports).Assembly);

app.Run();
