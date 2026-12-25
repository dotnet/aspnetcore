// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.WebAssembly.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace BlazorE2E.Scenarios.RouterTest;

/// <summary>
/// The lazy loading of the Selenium suite's <c>TestRouterWithLazyAssembly</c>, for the app's router (<c>Routes</c>): its
/// <c>OnNavigateAsync</c> loads the assemblies of some pages before the router renders them, and the router then searches
/// them for pages. It applies only to the tests that ask for it, so the router of the other tests has no
/// <c>OnNavigateAsync</c>.
/// </summary>
public sealed class LazyRouteAssemblies
{
    /// <summary>The Blazor Web App's configuration key that enables lazy loading on the server.</summary>
    public const string ConfigurationKey = "Scenarios:LazyLoading";

    private readonly LazyAssemblyLoader _loader;
    private readonly ILogger<LazyRouteAssemblies> _logger;

    private LazyRouteAssemblies(LazyAssemblyLoader loader, ILogger<LazyRouteAssemblies> logger, bool isEnabled)
    {
        _loader = loader;
        _logger = logger;
        IsEnabled = isEnabled;
    }

    public bool IsEnabled { get; }

    /// <summary>
    /// Registers it in a WebAssembly app, whose assemblies are marked with <c>BlazorWebAssemblyLazyLoad</c>. It's enabled
    /// when the test asks for lazy loading with the <c>scenarios.lazyLoading</c> option of <c>Blazor.start</c>.
    /// </summary>
    public static void AddInWebAssembly(IServiceCollection services)
        => services.AddScoped(provider => new LazyRouteAssemblies(
            provider.GetRequiredService<LazyAssemblyLoader>(),
            provider.GetRequiredService<ILogger<LazyRouteAssemblies>>(),
            ((IJSInProcessRuntime)provider.GetRequiredService<IJSRuntime>()).Invoke<bool>("isScenarioLazyLoadingRequested")));

    /// <summary>
    /// Registers it on the server when the app's configuration enables it (<see cref="ConfigurationKey"/>). The server
    /// has every assembly already, so the loader finds them there.
    /// </summary>
    public static void AddOnServer(IServiceCollection services, IConfiguration configuration)
    {
        if (configuration.GetValue<bool>(ConfigurationKey))
        {
            services.AddScoped<LazyAssemblyLoader>();
            services.AddScoped(provider => new LazyRouteAssemblies(
                provider.GetRequiredService<LazyAssemblyLoader>(),
                provider.GetRequiredService<ILogger<LazyRouteAssemblies>>(),
                isEnabled: true));
        }
    }

    public async Task<IEnumerable<Assembly>> LoadAsync(NavigationContext context)
    {
        string[] names = context.Path switch
        {
            "router-test/WithLazyAssembly" => ["Newtonsoft.Json.wasm"],
            "router-test/WithLazyLoadedRoutes" => ["BlazorE2E.LazyLibrary.wasm"],
            // An assembly that the app doesn't mark as lazy, so the loader fails.
            "router-test/Other" => ["DoesNotExist.wasm"],
            _ => [],
        };

        if (names.Length == 0)
        {
            return [];
        }

        var assemblies = await _loader.LoadAssembliesAsync(names);
        _logger.LogInformation("Loaded {Assemblies} for {Path}", string.Join(", ", names), context.Path);
        return assemblies;
    }
}
