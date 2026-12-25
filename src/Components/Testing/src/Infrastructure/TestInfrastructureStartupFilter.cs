// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

// IStartupFilter that injects E2E test middleware into the app pipeline.
// Registered by TestHarness so it runs in every E2E app process.
//
// Adds these behaviors early in the pipeline:
//   1. Cookie middleware: reads "test-session-id" cookie → TestSessionContext.Id
//   2. Lock release endpoint: POST /_test/lock/release?key=... → completes the TCS
//   3. Outside Development, the hot reload settings that the framework serves only in Development, because the build
//      output's static web assets, which TestHarness serves in every environment, include the debug build's hot reload
//      script, which requests them
internal class TestInfrastructureStartupFilter : IStartupFilter
{
    public const string HotReloadSettingsPath = "/_framework/dotnet-browser-tools/hot-reload-settings.json";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            var isDevelopment = app.ApplicationServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment();
            app.Use(async (context, nextMiddleware) =>
            {
                // Populate TestSessionContext from cookie (every request)
                if (context.Request.Cookies.TryGetValue("test-session-id", out var sessionId))
                {
                    var sessionContext = context.RequestServices
                        .GetRequiredService<TestSessionContext>();
                    sessionContext.Id = sessionId;
                }

                if (!isDevelopment &&
                    context.Request.Path.Equals(HotReloadSettingsPath, StringComparison.OrdinalIgnoreCase) &&
                    HttpMethods.IsGet(context.Request.Method))
                {
                    // The framework's response in Development, without dotnet watch.
                    context.Response.ContentType = "application/json";
                    context.Response.Headers.CacheControl = "no-store";
                    await context.Response.WriteAsync("""{ "hotReload": false }""", context.RequestAborted).ConfigureAwait(false);
                    return;
                }

                // Lock release endpoint
                if (context.Request.Path.StartsWithSegments("/_test/lock/release")
                    && context.Request.Method == "POST")
                {
                    var key = context.Request.Query["key"].ToString();
                    if (string.IsNullOrEmpty(key))
                    {
                        context.Response.StatusCode = 400;
                        await context.Response.WriteAsync("Missing 'key' query parameter.").ConfigureAwait(false);
                        return;
                    }

                    var lockProvider = context.RequestServices
                        .GetRequiredService<TestLockProvider>();
                    var released = lockProvider.Release(key);

                    context.Response.StatusCode = released ? 200 : 404;
                    return;
                }

                await nextMiddleware().ConfigureAwait(false);
            });

            next(app);
        };
    }
}
