// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

// IStartupFilter that injects E2E test middleware into the app pipeline.
// Registered by TestReadinessHostingStartup so it runs in every E2E app process.
//
// Adds these behaviors early in the pipeline:
//   1. Cookie middleware: reads "test-session-id" cookie → TestSessionContext.Id
//   2. Server log attribution: maps a request with an X-Test-Session header to that test (see ServerLogRecorder)
//   3. Lock release endpoint: POST /_test/lock/release?key=... → completes the TCS
//   4. Server log endpoint: GET /_test/log → the entries that ServerLogRecorder recorded
//   5. Garbage collection endpoint: POST /_test/gc → collects garbage and runs the finalizers (see ServerInstance.CollectGarbageAsync)
internal class TestInfrastructureStartupFilter : IStartupFilter
{
    public const string GarbageCollectionPath = "/_test/gc";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                // Populate TestSessionContext from cookie (every request)
                if (context.Request.Cookies.TryGetValue("test-session-id", out var sessionId))
                {
                    var sessionContext = context.RequestServices
                        .GetRequiredService<TestSessionContext>();
                    sessionContext.Id = sessionId;
                }

                var serverLog = context.RequestServices.GetRequiredService<ServerLogRecorder>();
                if (GetTestSession(context) is { } testSessionId)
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

    // The test that sent the request: from the header that browser contexts send, or from the cookie for requests that
    // the browser sends without the contexts' extra HTTP headers, such as beacons.
    private static string? GetTestSession(HttpContext context)
        => context.Request.Headers.TryGetValue(ServerLogRecorder.SessionHeader, out var header) && header.ToString() is { Length: > 0 } fromHeader
            ? fromHeader
            : context.Request.Cookies.TryGetValue(ServerLogRecorder.SessionCookie, out var fromCookie) && fromCookie.Length > 0
                ? fromCookie
                : null;
}
