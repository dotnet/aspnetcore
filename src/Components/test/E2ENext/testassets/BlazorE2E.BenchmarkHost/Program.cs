// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace BlazorE2E.BenchmarkHost;

/// <summary>
/// Serves the WebAssembly benchmark app (Wasm.Performance.TestApp) as static files, like BlazorE2E.StandaloneHost serves
/// the standalone app. Its index.html runs the benchmarks on the app, in a frame.
/// </summary>
public class Program
{
    public static void Main(string[] args)
    {
        var app = WebApplication.CreateBuilder(args).Build();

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