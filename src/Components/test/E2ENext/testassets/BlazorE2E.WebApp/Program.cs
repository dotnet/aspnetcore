// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata;
using System.Text.Encodings.Web;
using BlazorE2E.Scenarios;
using BlazorE2E.Scenarios.Auth;
using BlazorE2E.Scenarios.AutoPause;
using BlazorE2E.Scenarios.Circuits;
using BlazorE2E.Scenarios.GlobalInteractivity;
using BlazorE2E.Scenarios.Globalization;
using BlazorE2E.Scenarios.MixedRenderModes;
using BlazorE2E.Scenarios.Redirections;
using BlazorE2E.Scenarios.RouterTest;
using BlazorE2E.Scenarios.StatePersistence;
using BlazorE2E.Scenarios.Streaming;
using BlazorE2E.Shared;
using BlazorE2E.WebApp;
using BlazorE2E.WebApp.AutoPause;
using BlazorE2E.WebApp.Circuits;
using BlazorE2E.WebApp.Components;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);

// The E2E tests choose how this app renders for each test run.
var renderMode = AppRenderMode.FromConfiguration(builder.Configuration);
builder.Services.AddSingleton(renderMode);

builder.Services.AddSingleton(new ExternalNavigationTarget(
    builder.Configuration[ExternalNavigationTarget.ConfigurationKey] is { } externalNavigationTargetUri ? new Uri(externalNavigationTargetUri) : null));

// Tests choose the culture of the app's .NET code. Each culture runs in its own app process.
if (builder.Configuration[GlobalizationBindCases.CultureConfigurationKey] is { Length: > 0 } culture)
{
    CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo(culture);
}

if (builder.Configuration[ScenarioUICulture.ConfigurationKey] is { Length: > 0 } uiCulture)
{
    CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
}

builder.Services.AddScenarioServices();

// PrerenderingTest's lazy loading on the server, with [AppConfiguration("Scenarios:LazyLoading", "true")].
LazyRouteAssemblies.AddOnServer(builder.Services, builder.Configuration);

// The SSR form scenarios read the request through it.
builder.Services.AddHttpContextAccessor();

// The session and TempData pages read and write the session. Tests choose the TempData provider with a service override.
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
});

// Tests replace it to control the streaming scenarios.
builder.Services.AddScoped<IStreamingControl, StreamingControl>();
builder.Services.AddScoped<IStatePersistenceStreamingControl, StatePersistenceStreamingControl>();

// Tests replace it to keep the auto-pause scenarios' work in flight.
builder.Services.AddScoped<IAutoPauseWorkControl, AutoPauseWorkControl>();

// The auth scenarios. Tests sign in with the test infrastructure (Context.SignInAsync), which takes over authentication
// from the app's scheme for signed-in browser contexts; the authentication state scenarios use the app's own fake sign-in.
builder.Services.AddAuthentication(FakeAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, FakeAuthenticationHandler>(FakeAuthenticationHandler.SchemeName, configureOptions: null);
builder.Services.AddAuthorization();
builder.Services.AddAuthScenarioServices();

var razorComponents = builder.Services.AddRazorComponents();

// Tests set the form mapping limits with [AppConfiguration("RazorComponents:...")].
builder.Services.Configure<RazorComponentsServiceOptions>(builder.Configuration.GetSection("RazorComponents"));

if (renderMode.UsesServer)
{
    razorComponents.AddInteractiveServerComponents(options =>
    {
        // Only one of a page's runtimes can enable the components that JavaScript adds: Blazor throws when a second one
        // tries. With Auto, the mixed render mode scenarios start both runtimes in a page, so only WebAssembly registers
        // them, unless a test asks for them on the server too.
        if (renderMode.Kind is AppRenderModeKind.Server ||
            builder.Configuration.GetValue<bool>(ScenarioJSComponentConfigurationExtensions.RegisterOnServerConfigurationKey))
        {
            options.RootComponents.RegisterScenarioJSComponents();
        }
    });

    // Each test leaves its circuit disconnected when its browser context closes, and an app instance serves many tests.
    // With Blazor's default limit of 100 disconnected circuits, the server would evict a test's circuit as soon as it
    // disconnects, so Blazor couldn't reconnect it. Tests that test the limit set their own.
    builder.Services.Configure<CircuitOptions>(options => options.DisconnectedCircuitMaxRetained = 10_000);

    // Tests set circuit options with [AppConfiguration("CircuitOptions:...")].
    builder.Services.Configure<CircuitOptions>(builder.Configuration.GetSection("CircuitOptions"));

    // The circuit scenarios observe and pause circuits through these.
    var circuitContextProbe = new CircuitContextProbe();
    builder.Services.AddSingleton<ICircuitContextProbe>(circuitContextProbe);
    builder.Services.AddSingleton<CircuitHandler>(circuitContextProbe);
    builder.Services.AddScoped<ServerCircuitPause>();
    builder.Services.AddScoped<IServerCircuitPause>(services => services.GetRequiredService<ServerCircuitPause>());
    builder.Services.AddScoped<CircuitHandler>(services => services.GetRequiredService<ServerCircuitPause>());
}

if (renderMode.UsesWebAssembly)
{
    razorComponents.AddInteractiveWebAssemblyComponents();

    // WebAssembly components get the user of the request that rendered the page. The auth scenarios check claims other
    // than the name and roles, so the app passes all of them, unless a test asks for the default with
    // [AppConfiguration("Auth:SerializeAllClaims", "false")].
    razorComponents.AddAuthenticationStateSerialization(
        options => options.SerializeAllClaims = builder.Configuration.GetValue("Auth:SerializeAllClaims", defaultValue: true));
}

if (renderMode.UsesServer && renderMode.UsesWebAssembly)
{
    // The mixed render mode scenarios need both Server and WebAssembly.
    razorComponents
        .RegisterPersistentService<InteractiveServerService>(RenderMode.InteractiveServer)
        .RegisterPersistentService<InteractiveAutoService>(RenderMode.InteractiveAuto)
        .RegisterPersistentService<InteractiveWebAssemblyService>(RenderMode.InteractiveWebAssembly);
    builder.Services.AddScoped<InteractiveServerService>();
    builder.Services.AddScoped<InteractiveWebAssemblyService>();
    builder.Services.AddScoped<InteractiveAutoService>();
}

// The browser configuration tests choose the options that the streaming interactivity page adds.
builder.Services.AddSingleton<IStreamingInteractivityBrowserOptions, BrowserOptionsScenarios.StreamingInteractivity>();

var app = builder.Build();

// Like the Blazor Web App template: outside Development, an unhandled exception renders the error page. Tests run the app
// in Production with [AppEnvironment] to check it.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error", createScopeForErrors: true);
}

// Like the Blazor Web App template: requests that no endpoint handles render the router's NotFoundPage.
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseSession();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapAppOptionsEndpoints();

app.MapGet(StreamingInteractivityPage.UpdateStatePath, (string stream, string state) => StreamingInteractivityPage.UpdateStreamingState(stream, state));
app.MapGet(StreamingInteractivityPage.EndResponsePath, (string stream) => StreamingInteractivityPage.EndStreamingResponse(stream));

// Redirection scenarios: endpoints outside Blazor that redirect, and the page that external redirections reach when
// this app is the other origin.
app.MapGet("redirect/nonblazor/get", PerformRedirection);
app.MapPost("redirect/nonblazor/post", PerformRedirection);
app.MapGet("external-navigation-target", () => Results.Content(
    """
    <!DOCTYPE html>
    <html>
    <body>
        <h1 id="external-navigation-target">External navigation target</h1>
    </body>
    </html>
    """,
    "text/html"));

// A file download, which the browser handles without leaving the page.
app.MapGet("download", () => Results.File("The quick brown fox jumped over the lazy dog."u8.ToArray(), "text/plain", "test.txt"));

// GlobalInteractivityTest: an endpoint outside Blazor that an enhanced navigation during WebAssembly startup follows.
app.MapGet(WebAssemblyStartupPage.RedirectPath, (HttpContext context)
    => context.Response.Redirect($"{context.Request.PathBase}/globally-interactive/startup/Counter"));

// AutoPauseDeferralTests: a download, an upload, and the waits of JavaScript outside the circuit.
app.MapAutoPauseWorkEndpoints();

// HotReloadTest: applies a Hot Reload update the way the runtime's Hot Reload agent does, which calls UpdateApplication on
// the types that an assembly names with [MetadataUpdateHandler]. The Components handler renders the components again.
app.MapPost("hot-reload/apply-update", () =>
{
    foreach (var attribute in typeof(Microsoft.AspNetCore.Components.ComponentBase).Assembly.GetCustomAttributes<MetadataUpdateHandlerAttribute>())
    {
        attribute.HandlerType
            .GetMethod("UpdateApplication", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, [typeof(Type[])])
            ?.Invoke(null, [null]);
    }
});

// Enhanced navigation scenarios: responses that aren't Blazor pages.
app.Map("enhanced-nav/non-html-response", () => "Hello, this is plain text");
app.Map("enhanced-nav/give-404-with-content", async (HttpResponse response) =>
{
    response.StatusCode = StatusCodes.Status404NotFound;
    response.ContentType = "text/html";
    await response.WriteAsync("<h1>404</h1><p>Sorry, there's nothing here! This is a custom server-generated 404 message.</p>");
});
app.Map("enhanced-nav/give-404-without-content", (HttpContext context) =>
{
    // Without the status code page, which would render the router's NotFoundPage.
    if (context.Features.Get<IStatusCodePagesFeature>() is { } statusCodePages)
    {
        statusCodePages.Enabled = false;
    }

    context.Response.StatusCode = StatusCodes.Status404NotFound;
});
app.Map("enhanced-nav/list-headers", async (HttpRequest request, HttpResponse response) =>
{
    // Enhanced navigation accepts the response explicitly, because the test checks the headers of the enhanced request.
    // Otherwise, Blazor retries as a non-enhanced request.
    response.Headers["blazor-enhanced-nav"] = "allow";
    response.ContentType = "text/html";
    await response.WriteAsync("<ul id='all-headers'>");
    foreach (var header in request.Headers)
    {
        await response.WriteAsync($"<li>{HtmlEncoder.Default.Encode(header.Key + ": " + header.Value)}</li>");
    }

    await response.WriteAsync("</ul>");
});
app.Map("enhanced-nav/non-blazor-html-response", () => Results.Content(
    "<html><body><h1>This is a non-Blazor endpoint</h1><p>That's all</p></body></html>",
    "text/html"));

// An endpoint without content for its 404, which the status code page re-executes to the not-found page.
app.Map("not-found-cases/trigger-404", (HttpResponse response) => { response.StatusCode = StatusCodes.Status404NotFound; });

// An enhanced navigation to it never completes, so a form posted meanwhile replaces it. It ends when the browser aborts
// the request.
app.Map("forms/endpoint-that-never-finishes-rendering", async (HttpContext context) =>
{
    try
    {
        await Task.Delay(Timeout.Infinite, context.RequestAborted);
    }
    catch (OperationCanceledException)
    {
    }
});

// The target of a submit button's formaction, which overrides its form's action.
app.Map("test-formaction", () => "Formaction url");

// The WebSocket compression scenarios: a page with another Content-Security-Policy header, which the frame-ancestors
// policy of the Server render mode joins.
app.Use((context, next) =>
{
    if (context.Request.Query.ContainsKey("add-csp"))
    {
        context.Response.Headers.Append("Content-Security-Policy", "script-src 'self' 'unsafe-inline'");
    }

    return next(context);
});

// The target of the antiforgery scenarios' forms. The antiforgery middleware rejects posts without a valid token, in the
// form or in a header.
app.MapPost("api/antiforgery-form", (
    [FromForm] string? value,
    [FromForm(Name = "__RequestVerificationToken")] string? inFormCsrfToken,
    [FromHeader(Name = "RequestVerificationToken")] string? inHeaderCsrfToken) =>
{
    if (string.IsNullOrEmpty(inFormCsrfToken) && string.IsNullOrEmpty(inHeaderCsrfToken))
    {
        throw new InvalidOperationException("Invalid POST to api/antiforgery-form!");
    }

    return TypedResults.Text($"<p id='pass'>Hello {HtmlEncoder.Default.Encode(value ?? "")}!</p>", "text/html");
});

// Tests map another root component with [AppConfiguration("Scenarios:RootComponent", ...)], for scenarios whose root
// renders more than the router. The pages still provide the app's endpoints.
var components = app.Configuration["Scenarios:RootComponent"] switch
{
    null or "" => app.MapRazorComponents<App>(),
    "NamedForm" => app.MapRazorComponents<NamedFormApp>(),
    var rootComponent => throw new InvalidOperationException($"Unknown root component '{rootComponent}'."),
};
components.AddAdditionalAssemblies([typeof(Routes).Assembly, .. Routes.RouterAdditionalAssemblies]);

// The browser configuration tests choose the app's browser options.
if (BrowserOptionsScenarios.HasAppOptions(app.Configuration))
{
    components.WithBrowserOptions(options => BrowserOptionsScenarios.Configure(options, app.Configuration));
}
if (renderMode.UsesServer)
{
    components.AddInteractiveServerRenderMode(options => ServerEndpointScenarios.Configure(options, app.Configuration));
}

if (renderMode.UsesWebAssembly)
{
    components.AddInteractiveWebAssemblyRenderMode();
}

app.Run();

static void PerformRedirection(HttpRequest request, HttpResponse response, ExternalNavigationTarget externalNavigationTarget)
    => response.Redirect(request.Query["external"] == "true"
        ? externalNavigationTarget.Uri.AbsoluteUri
        : $"{request.PathBase}/nav/scroll-to-hash#some-content");
