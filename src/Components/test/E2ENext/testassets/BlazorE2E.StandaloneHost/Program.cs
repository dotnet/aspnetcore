// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security.Claims;
using BlazorE2E.Shared;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace BlazorE2E.StandaloneHost;

/// <summary>
/// Serves BlazorE2E.StandaloneApp as static files, the way a standalone Blazor WebAssembly app is deployed.
/// The host has no server-side Blazor functionality. It signs users in with a cookie, which lets the tests sign in with
/// Components.Testing, and gives the app the user (<c>api/user</c>), like an ASP.NET Core app that hosts a WebAssembly app.
/// </summary>
public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();

        var app = builder.Build();

        app.MapAppOptionsEndpoints();
        app.MapStaticAssets();
        app.MapGet("api/user", (ClaimsPrincipal user) => user.Identity?.IsAuthenticated is true
            ? user.Claims.Select(claim => new UserClaim(claim.Type, claim.Value)).ToArray()
            : []);

        // In Development, the WebAssembly runtime's browser tools ask for their Hot Reload settings. Outside dotnet
        // watch, the Blazor gateway answers that Hot Reload is off, so the request doesn't fail; this host does the same.
        if (app.Environment.IsDevelopment() && app.Configuration["DOTNET_WATCH"] != "1")
        {
            app.MapGet("_framework/dotnet-browser-tools/hot-reload-settings.json", (HttpContext context) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                return Results.Content("""{ "hotReload": false }""", "application/json");
            });
        }

        app.MapFallbackToFile("index.html");

        app.Run();
    }

    private sealed record UserClaim(string Type, string Value);
}
