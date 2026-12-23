// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using SlimBuilderTestApp;
using TestApp.Services;

namespace TestApp.E2E.Tests.ServiceOverrides;

// Static method service overrides (WAF-like pattern).
// Registered via options.ConfigureServices<TestOverrides>(nameof(TestOverrides.XxxMethod)), or options.ConfigureServices(TestOverrides.XxxMethod)
class TestOverrides
{
    // The response header that AddResponseHeader adds to every response.
    public const string ResponseHeader = "X-Test-Override";

    // Replaces IWeatherService with a deterministic fake for service override tests
    public static void FakeWeather(IServiceCollection services)
    {
        services.AddSingleton<IWeatherService, FakeWeatherService>();
    }

    // Adds a response header to every response, which shows that the app applied the override.
    public static void AddResponseHeader(IServiceCollection services)
    {
        services.AddTransient<IStartupFilter, ResponseHeaderStartupFilter>();
    }

    // Replaces IWeatherService with a test-controlled lockable version for async state tests
    public static void LockableWeather(IServiceCollection services)
    {
        services.AddScoped<IWeatherService, LockableWeatherService>();
    }

    // Add greetings to SlimBuilderTestApp, whose page shows them in the order of registration
    public static void AddFirstGreeting(IServiceCollection services)
    {
        services.AddSingleton(new Greeting("first"));
    }

    public static void AddSecondGreeting(IServiceCollection services)
    {
        services.AddSingleton(new Greeting("second"));
    }

    private sealed class ResponseHeaderStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Response.Headers[ResponseHeader] = "applied";
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
