// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.ClassicHost.Client;

namespace BlazorE2E.ClassicHost;

public class Startup
{
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddRazorPages();
        services.AddServerSideBlazor();
        services.AddScoped<PreserveStateService>();
    }

    public void Configure(IApplicationBuilder app, IWebHostEnvironment environment, IConfiguration configuration, ILoggerFactory loggerFactory)
    {
        // BootResourceCachingTest: the root app's custom-boot-resources.html marks the requests for the app's boot
        // resources (customizedbootresource), and the host logs the ones that it answers with content, rather than with
        // 304 Not Modified.
        var bootResourcesLogger = loggerFactory.CreateLogger("BlazorE2E.ClassicHost.BootResources");
        app.Use(async (context, next) =>
        {
            // Before the static files middleware rewrites it to the compressed file.
            var originalPath = context.Request.Path.Value;
            await next(context);
            if ((context.Request.Query.ContainsKey("customizedbootresource") || context.Request.Headers.ContainsKey("customizedbootresource")) &&
                context.Response.StatusCode != StatusCodes.Status304NotModified)
            {
                bootResourcesLogger.LogInformation("Sent boot resource {Path}", originalPath);
            }
        });
        // In Development, the WebAssembly runtime's browser tools ask for their Hot Reload settings. Outside dotnet
        // watch, Blazor Web Apps and the Blazor gateway answer that Hot Reload is off, so the request doesn't fail; this
        // host does the same, like BlazorE2E.StandaloneHost. UseBlazorFrameworkFiles answers the request with a 404
        // before routing runs, so the host answers it in a branch of the pipeline instead of with an endpoint.
        if (environment.IsDevelopment() && configuration["DOTNET_WATCH"] != "1")
        {
            app.Map("/_framework/dotnet-browser-tools/hot-reload-settings.json", settings => settings.Run(context =>
            {
                context.Response.ContentType = "application/json";
                context.Response.Headers.CacheControl = "no-store";
                return context.Response.WriteAsync("""{ "hotReload": false }""");
            }));
        }

        // Two WebAssembly apps: BlazorE2E.ClassicHost.Client at the root, which also has the components of the Razor
        // pages, and BlazorE2E.ClassicHost.PathBaseClient at /app.
        app.UseBlazorFrameworkFiles("/app");
        app.UseBlazorFrameworkFiles();

        // The app at the root again, in a branch for the requests under /subdir. Each fallback has a branch of its own,
        // with its own routing.
        app.Map("/subdir", subdir =>
        {
            subdir.UseBlazorFrameworkFiles();
            subdir.UseStaticFiles();
            subdir.Map("/filepath", branch =>
            {
                branch.UseRouting();
                branch.UseEndpoints(endpoints => endpoints.MapFallbackToFile("subdir.html"));
            });
            subdir.Map("/pattern", branch =>
            {
                branch.UseRouting();
                branch.UseEndpoints(endpoints => endpoints.MapFallbackToFile("test/{*path:nonfile}", "subdir.html"));
            });
        });

        app.UseStaticFiles();
        app.UseRouting();
        app.UseEndpoints(endpoints =>
        {
            endpoints.MapRazorPages();
            endpoints.MapBlazorHub();
            endpoints.MapFallbackToFile("/app/{**slug:nonfile}", "app/index.html");
            endpoints.MapFallbackToFile("index.html");
        });
    }
}
