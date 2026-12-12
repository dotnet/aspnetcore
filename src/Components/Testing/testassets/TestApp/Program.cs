// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net.Http;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Identity;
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

// Tests set circuit options with [AppConfiguration("CircuitOptions:...")].
builder.Services.Configure<CircuitOptions>(builder.Configuration.GetSection("CircuitOptions"));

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

// ASP.NET Core Identity with the Identity cookie, and an in-memory user store, for tests of the test sign-in.
builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.AddIdentityCore<TestAppUser>().AddUserStore<InMemoryUserStore>().AddSignInManager();
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
#pragma warning disable ASPDEPR011 // UseWebAssemblyDebugging is obsolete
    app.UseWebAssemblyDebugging();
#pragma warning restore ASPDEPR011
}

app.UseAntiforgery();
app.UseCors();

app.MapStaticAssets();

// Reports an AppContext switch as the app process sees it, for tests of AppStartOptions.AppContextSwitches.
app.MapGet("/_test/appcontext-switch/{name}", (string name)
    => AppContext.TryGetSwitch(name, out var isEnabled) ? (isEnabled ? "true" : "false") : "unset");

// Reports the host of the request as the app sees it, for tests of the proxy.
app.MapGet("/_test/request-host", (HttpRequest request) => request.Host.Value);

// Reports a configuration value as the app sees it, for tests of the options that tests declare for their app.
app.MapGet("/_test/configuration/{key}", (string key, IConfiguration configuration) => configuration[key] ?? "unset");

// Logs a message on request, for tests of the server log. The server log doesn't record the requests under /_test/.
app.MapGet("/logging/{level}", (LogLevel level, string message, ILogger<App> logger) =>
{
    logger.Log(level, "Logged on request: {Message}", message);
    return "Logged";
});

// Leaves a faulted task that nothing observes, for tests of unobserved task exceptions. WhenAny doesn't observe the
// exception, so the runtime reports it when it finalizes the task.
app.MapGet("/leak-faulted-task", async (string message) =>
{
    await Task.WhenAny(FailAsync(message));
    return "Leaked";

    static async Task FailAsync(string message)
    {
        await Task.Yield();
        throw new InvalidOperationException(message);
    }
});

// Makes the backend log a message, from a request of this app.
app.MapGet("/call-backend", (string message, IHttpClientFactory httpClients)
    => httpClients.CreateClient("backend").GetStringAsync($"logging/Information?message={Uri.EscapeDataString(message)}"));

// The same, by the backend's service discovery name.
app.MapGet("/call-backend-by-name", (string message, IHttpClientFactory httpClients)
    => httpClients.CreateClient("backend-by-name").GetStringAsync($"logging/Information?message={Uri.EscapeDataString(message)}"));

// A file that the browser downloads, for tests of links that don't load a page.
app.MapGet("/download", () => Results.File("Downloaded"u8.ToArray(), "text/plain", "downloaded.txt"));

// An API endpoint with the CORS policy above.
app.MapGet("/api/ping", () => "pong").RequireCors("api");

// The user of the request, for tests of the test sign-in: its name, ID and authentication type, and whether it has a role.
app.MapGet("/auth/user", (ClaimsPrincipal user, string? role) => user.Identity?.IsAuthenticated == true
    ? $"{user.Identity.Name} {user.FindFirstValue(ClaimTypes.NameIdentifier)} {user.Identity.AuthenticationType}" +
        (role is null ? "" : $" {role}:{user.IsInRole(role)}")
    : "anonymous");

// An endpoint that needs a signed-in user. Anonymous requests get the Identity cookie's redirect to its login page.
app.MapGet("/auth/protected", () => "protected").RequireAuthorization();

// Signs the browser in with the app's own Identity cookie, as its login page would.
app.MapGet("/auth/sign-in-with-identity", async (string user, SignInManager<TestAppUser> signInManager) =>
{
    await signInManager.SignInAsync((await signInManager.UserManager.FindByNameAsync(user))!, isPersistent: false);
    return "signed in";
});

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(TestApp.Client._Imports).Assembly);

app.Run();
