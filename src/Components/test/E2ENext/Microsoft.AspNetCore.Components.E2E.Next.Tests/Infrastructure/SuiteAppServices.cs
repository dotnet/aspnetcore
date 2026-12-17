// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

// The suite's infrastructure in the apps that the tests start: the server log that tests read (see ServerLog), with the
// unobserved task exceptions; the garbage collection that a test runs in a dedicated app before it checks the log; and
// test sign-in (see TestSignInExtensions). BlazorPageTest adds it to every app that a test starts as a service override,
// which the app applies after Components.Testing's own infrastructure.
internal static class SuiteAppServices
{
    // The test that an app instance is dedicated to (AppStartOptions.Dedicated), which BlazorPageTest passes to it.
    public const string DedicatedTestSessionVariable = "E2E_DEDICATED_TEST_SESSION";

    public static void Add(IServiceCollection services)
    {
        // Only web hosts have requests to attribute and endpoints to serve.
        if (services.Any(descriptor => descriptor.ServiceType == typeof(IWebHostEnvironment)))
        {
            // An app instance that is dedicated to a test attributes everything it logs to that test.
            services.AddSingleton(_ => new ServerLogRecorder(Environment.GetEnvironmentVariable(DedicatedTestSessionVariable)));
            services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, ServerLogProvider>());
            services.AddHostedService<UnobservedTaskExceptionLogger>();

            // After Components.Testing's startup filter, whose middleware identifies the test of each request.
            services.AddTransient<IStartupFilter, SuiteStartupFilter>();
        }

        // Tests can sign browser contexts in as users of apps that use authentication.
        if (TestSignIn.IsUsedBy(services))
        {
            TestSignIn.AddTo(services);
        }
    }
}

// The suite's middleware in the apps:
//   1. The test of each request, which Components.Testing identified, for the server log (ServerLogRecorder)
//   2. GET /_test/log: the entries that ServerLogRecorder recorded
//   3. POST /_test/gc: collects garbage and runs the finalizers (see AppInstanceExtensions.CollectGarbageAsync)
internal sealed class SuiteStartupFilter : IStartupFilter
{
    public const string GarbageCollectionPath = "/_test/gc";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                var serverLog = context.RequestServices.GetRequiredService<ServerLogRecorder>();
                if (context.RequestServices.GetRequiredService<TestSessionContext>().Id is { } session)
                {
                    serverLog.SetRequestSession(context.TraceIdentifier, session);
                }

                if (context.Request.Path.Equals(ServerLogRecorder.EndpointPath, StringComparison.OrdinalIgnoreCase)
                    && HttpMethods.IsGet(context.Request.Method))
                {
                    await serverLog.HandleReadAsync(context);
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

                await nextMiddleware();
            });

            next(app);
        };
}
