// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Endpoints;

/// <summary>
/// Options for the service worker support configured by
/// <see cref="Microsoft.AspNetCore.Builder.RazorComponentsEndpointConventionBuilderExtensions.WithServiceWorker(Microsoft.AspNetCore.Builder.RazorComponentsEndpointConventionBuilder, System.Action{ServiceWorkerOptions})"/>.
/// </summary>
public sealed class ServiceWorkerOptions
{
    /// <summary>
    /// Gets or sets a value that determines whether the service worker can cache the application for offline use.
    /// The value is included in the script that describes the application's assets to the service worker, so changing it
    /// makes the browser install an updated service worker.
    /// Defaults to <see langword="true"/>, except in the Development environment, where it defaults to
    /// <see langword="false"/> so that changes are visible immediately.
    /// </summary>
    public bool EnableOfflineSupport { get; set; } = true;
}
