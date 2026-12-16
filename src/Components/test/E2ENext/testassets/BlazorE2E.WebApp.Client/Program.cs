// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security.Claims;
using System.Web;
using BlazorE2E.Scenarios;
using BlazorE2E.Scenarios.Auth;
using BlazorE2E.Scenarios.Configuration;
using BlazorE2E.Scenarios.ErrorNotification;
using BlazorE2E.Scenarios.GlobalInteractivity;
using BlazorE2E.Scenarios.Globalization;
using BlazorE2E.Scenarios.MixedRenderModes;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.Services.AddScenarioServices();
builder.RootComponents.RegisterScenarioJSComponents();
builder.Logging.AddScenarioLogging(builder.Configuration);

// The auth scenarios get the user that the server rendered the page for. The authentication state scenarios add a claim
// in WebAssembly, from the page's additionalClaim parameter.
builder.Services.AddAuthScenarioServices();
builder.Services.AddAuthenticationStateDeserialization();
builder.Services.AddOptions<AuthenticationStateDeserializationOptions>().Configure<NavigationManager>((options, navigationManager) =>
{
    var deserialize = options.DeserializationCallback;
    options.DeserializationCallback = async data =>
    {
        var state = await deserialize(data);
        var additionalClaim = HttpUtility.ParseQueryString(new Uri(navigationManager.Uri).Query)["additionalClaim"];
        if (state.User.Identity is ClaimsIdentity { IsAuthenticated: true } identity && !string.IsNullOrEmpty(additionalClaim))
        {
            identity.AddClaim(new Claim("additional-claim", additionalClaim));
        }

        return state;
    };
});

// The mixed render mode scenarios restore the state that the server persisted for these services.
builder.Services.AddSingleton<InteractiveServerService>();
builder.Services.AddSingleton<InteractiveWebAssemblyService>();
builder.Services.AddSingleton<InteractiveAutoService>();

var host = builder.Build();
ScenarioUICulture.ApplyInWebAssembly(host.Services);
await StartupErrors.ThrowIfRequestedAsync(host.Services.GetRequiredService<NavigationManager>());
await WebAssemblyStartupDelay.WaitIfRequestedAsync(host.Services);
await host.RunAsync();
