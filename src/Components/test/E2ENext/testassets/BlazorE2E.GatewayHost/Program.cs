// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Gateway;

namespace BlazorE2E.GatewayHost;

/// <summary>
/// The Blazor gateway, compiled from this repo's sources, serving BlazorE2E.GatewayClient the way it serves a standalone
/// app. The tests configure the rest, as Aspire does: the client's configuration and the reverse proxy routes.
/// </summary>
public class Program
{
    public static void Main(string[] args)
    {
        // The client's static web assets are the host's. Its build and publish output have their endpoints manifest, as a
        // published standalone app has its own.
        var endpointsManifest = Path.Combine(AppContext.BaseDirectory, "BlazorE2E.GatewayHost.staticwebassets.endpoints.json");

        BlazorGateway.BuildWebHost(
        [
            .. args,
            "--ClientApps:app:EndpointsManifest", endpointsManifest,
            // The path that the template's JS initializer reads the client's configuration from.
            "--ClientApps:app:ConfigEndpointPath", "/_blazor/_configuration",
        ]).Run();
    }
}
