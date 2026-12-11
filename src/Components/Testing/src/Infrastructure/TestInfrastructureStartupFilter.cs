// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

// IStartupFilter that injects E2E test middleware into the app pipeline.
// Registered by TestReadinessHostingStartup so it runs in every E2E app process.
//
// Adds these behaviors early in the pipeline:
//   1. Test session: the test that sent the request, from its X-Test-Session header or e2e-test-session cookie, for the
//      server log (ServerLogRecorder) and for TestSessionContext, also in the circuits that the request carries
//   2. Lock endpoints: POST /_test/lock/release?key=... releases a lock; GET /_test/lock/reached?key=...&timeoutMs=...
//      reports when the app's code reaches it (see ServerLock)
//   3. Server log endpoint: GET /_test/log → the entries that ServerLogRecorder recorded
//   4. Garbage collection endpoint: POST /_test/gc → collects garbage and runs the finalizers (see AppInstance.CollectGarbageAsync)
//   5. Outside Development, the hot reload settings that the framework serves only in Development, because the build
//      output's static web assets, which TestReadinessHostingStartup serves in every environment, include the debug
//      build's hot reload script, which requests them
internal class TestInfrastructureStartupFilter : IStartupFilter
{
    public const string GarbageCollectionPath = "/_test/gc";
    public const string HotReloadSettingsPath = "/_framework/dotnet-browser-tools/hot-reload-settings.json";
    public const string LockReleasePath = "/_test/lock/release";
    public const string LockReachedPath = "/_test/lock/reached";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            var isDevelopment = app.ApplicationServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment();
            app.Use(async (context, nextMiddleware) =>
            {
                var testSessionId = GetTestSession(context);
                TestSessionContext.CurrentSession = testSessionId;

                var serverLog = context.RequestServices.GetRequiredService<ServerLogRecorder>();
                if (testSessionId is not null)
                {
                    serverLog.SetRequestSession(context.TraceIdentifier, testSessionId);
                }

                if (context.Request.Path.Equals(ServerLogRecorder.EndpointPath, StringComparison.OrdinalIgnoreCase)
                    && HttpMethods.IsGet(context.Request.Method))
                {
                    await serverLog.HandleReadAsync(context).ConfigureAwait(false);
                    return;
                }

                if (context.Request.Path.Equals(GarbageCollectionPath, StringComparison.OrdinalIgnoreCase)
                    && HttpMethods.IsPost(context.Request.Method))
                {
                    // The second round collects what the finalizers of the first one released.
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    context.Response.StatusCode = StatusCodes.Status204NoContent;
                    return;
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

                if (context.Request.Path.Equals(LockReleasePath, StringComparison.OrdinalIgnoreCase)
                    && HttpMethods.IsPost(context.Request.Method))
                {
                    if (GetLockKey(context) is { } releasedKey)
                    {
                        context.RequestServices.GetRequiredService<TestLockProvider>().Release(releasedKey);
                    }

                    return;
                }

                if (context.Request.Path.Equals(LockReachedPath, StringComparison.OrdinalIgnoreCase)
                    && HttpMethods.IsGet(context.Request.Method))
                {
                    if (GetLockKey(context) is { } reachedKey)
                    {
                        var timeout = TimeSpan.FromMilliseconds(long.TryParse(context.Request.Query["timeoutMs"], out var timeoutMs) ? timeoutMs : 30_000);
                        var reached = context.RequestServices.GetRequiredService<TestLockProvider>().WaitUntilReachedAsync(reachedKey);
                        try
                        {
                            await reached.WaitAsync(timeout, context.RequestAborted).ConfigureAwait(false);
                        }
                        catch (TimeoutException)
                        {
                            context.Response.StatusCode = StatusCodes.Status408RequestTimeout;
                        }
                    }

                    return;
                }

                await nextMiddleware().ConfigureAwait(false);
            });

            next(app);
        };
    }

    private static string? GetLockKey(HttpContext context)
    {
        var key = context.Request.Query["key"].ToString();
        if (string.IsNullOrEmpty(key))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return null;
        }

        return key;
    }

    // The test that sent the request: from the header that browser contexts send, or from the cookie for requests that
    // the browser sends without the contexts' extra HTTP headers, such as beacons.
    private static string? GetTestSession(HttpContext context)
        => context.Request.Headers.TryGetValue(ServerLogRecorder.SessionHeader, out var header) && header.ToString() is { Length: > 0 } fromHeader
            ? fromHeader
            : context.Request.Cookies.TryGetValue(ServerLogRecorder.SessionCookie, out var fromCookie) && fromCookie.Length > 0
                ? fromCookie
                : null;
}
