// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Shared;

namespace BlazorE2E.StandaloneHost;

/// <summary>
/// Serves BlazorE2E.StandaloneApp as static files, the way a standalone Blazor WebAssembly app is deployed.
/// The host has no server-side Blazor functionality.
/// </summary>
public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        var app = builder.Build();

        app.MapAppOptionsEndpoints();
        app.MapStaticAssets();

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
}
