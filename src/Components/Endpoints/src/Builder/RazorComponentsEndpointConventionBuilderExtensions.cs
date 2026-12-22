// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Microsoft.AspNetCore.Builder;

/// <summary>
/// Configures which assemblies are part of the given Razor Component Application.
/// </summary>
public static class RazorComponentsEndpointConventionBuilderExtensions
{
    /// <summary>
    /// Adds the given additional assemblies to the component application.
    /// </summary>
    /// <param name="builder">The <see cref="RazorComponentsEndpointConventionBuilder"/>.</param>"/>
    /// <param name="assemblies">The <see cref="Assembly"/> instances to add.</param>
    /// <returns>The <see cref="RazorComponentsEndpointConventionBuilder"/>.</returns>
    /// <remarks>
    /// The provided assemblies will be scanned for pages that will be mapped as endpoints.
    /// </remarks>
    public static RazorComponentsEndpointConventionBuilder AddAdditionalAssemblies(
        this RazorComponentsEndpointConventionBuilder builder,
        params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(assemblies);

        foreach (var assembly in assemblies)
        {
            builder.ComponentApplicationBuilderActions.Add(b => b.AddAssembly(assembly));
        }
        return builder;
    }

    /// <summary>
    /// Sets a <see cref="ResourceAssetCollection"/> and <see cref="ImportMapDefinition"/> metadata
    /// for the component application.
    /// </summary>
    /// <param name="builder">The <see cref="RazorComponentsEndpointConventionBuilder"/>.</param>
    /// <param name="manifestPath">The manifest associated with the assets.</param>
    /// <returns>The <see cref="RazorComponentsEndpointConventionBuilder"/>.</returns>
    /// <remarks>
    /// The <paramref name="manifestPath"/> must match the path of the manifes file provided to
    /// the <see cref="StaticAssetsEndpointRouteBuilderExtensions.MapStaticAssets(Routing.IEndpointRouteBuilder, string?)"/>
    /// call.
    /// </remarks>
    public static RazorComponentsEndpointConventionBuilder WithStaticAssets(
        this RazorComponentsEndpointConventionBuilder builder,
        string? manifestPath = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ManifestPath = manifestPath;
        if (!builder.ResourceCollectionConventionRegistered)
        {
            builder.ResourceCollectionConventionRegistered = true;
            var convention = new ResourceCollectionConvention(new ResourceCollectionResolver(builder.EndpointRouteBuilder));
            builder.BeforeCreateEndpoints += convention.OnBeforeCreateEndpoints;
            builder.Add(convention.ApplyConvention);
        }

        return builder;
    }

    /// <summary>
    /// Configures a <see cref="BrowserOptions"/> that will be emitted as a DOM comment
    /// to the browser for all Razor component endpoints.
    /// </summary>
    /// <param name="builder">The <see cref="RazorComponentsEndpointConventionBuilder"/>.</param>
    /// <param name="configureOptions">An action to configure the <see cref="BrowserOptions"/>.</param>
    /// <returns>The <see cref="RazorComponentsEndpointConventionBuilder"/>.</returns>
    public static RazorComponentsEndpointConventionBuilder WithBrowserOptions(
        this RazorComponentsEndpointConventionBuilder builder,
        Action<BrowserOptions> configureOptions)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configureOptions);

        var options = new BrowserOptions();
        configureOptions(options);

        builder.Add(endpointBuilder =>
        {
            endpointBuilder.Metadata.Add(options);
        });

        return builder;
    }

    /// <summary>
    /// Adds the endpoints that a service worker uses to make the component application work offline.
    /// Use it for applications whose routes are interactive with the WebAssembly or Auto render mode.
    /// </summary>
    /// <param name="builder">The <see cref="RazorComponentsEndpointConventionBuilder"/>.</param>
    /// <param name="configureOptions">An optional action to configure the <see cref="ServiceWorkerOptions"/>.</param>
    /// <returns>The <see cref="RazorComponentsEndpointConventionBuilder"/>.</returns>
    /// <remarks>
    /// <para>
    /// Maps a script at <c>service-worker-assets.js</c> that lists the static assets the application serves, including the
    /// fingerprinted URL and integrity hash of each asset. A service worker imports the script with <c>importScripts</c> to
    /// cache the assets. The script changes whenever the assets or the application change, which makes the browser install
    /// an updated service worker.
    /// </para>
    /// <para>
    /// Also maps an app shell document at <c>_framework/app-shell</c>. It renders the root component without prerendering
    /// interactive components, so a service worker can serve it for any URL while offline and the interactive router renders
    /// the requested page in the browser. The script lists the routes of pages excluded from interactive routing, which
    /// can't be served by the app shell.
    /// </para>
    /// <para>
    /// The application must run in the browser when the server can't be reached. If the WebAssembly render mode isn't
    /// configured with <c>AddInteractiveWebAssemblyRenderMode</c>, an <see cref="InvalidOperationException"/> is thrown when
    /// the endpoints are created. If the app shell doesn't render any component with the WebAssembly or Auto render mode,
    /// for example because the application uses per-page interactivity, a warning is logged the first time it's requested.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// app.MapRazorComponents&lt;App&gt;()
    ///     .AddInteractiveWebAssemblyRenderMode()
    ///     .AddAdditionalAssemblies(typeof(Client._Imports).Assembly)
    ///     .WithServiceWorker();
    /// </code>
    /// </example>
    public static RazorComponentsEndpointConventionBuilder WithServiceWorker(
        this RazorComponentsEndpointConventionBuilder builder,
        Action<ServiceWorkerOptions>? configureOptions = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var environment = builder.EndpointRouteBuilder.ServiceProvider.GetService<IHostEnvironment>();
        var options = new ServiceWorkerOptions
        {
            EnableOfflineSupport = environment is null || !environment.IsDevelopment(),
        };
        configureOptions?.Invoke(options);
        builder.ServiceWorker = options;

        return builder;
    }
}
