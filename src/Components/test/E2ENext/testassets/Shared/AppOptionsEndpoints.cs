// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;

namespace BlazorE2E.Shared;

// Shared by the host apps. Reports the app options that the host process sees, so that tests can check that the
// options they declare reach the app.
internal static class AppOptionsEndpoints
{
    public static void MapAppOptionsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/_e2e/app-options/appcontext-switch/{name}", (string name)
            => AppContext.TryGetSwitch(name, out var isEnabled) ? (isEnabled ? "true" : "false") : "unset");

        endpoints.MapGet("/_e2e/app-options/configuration/{key}", (string key, IConfiguration configuration)
            => configuration[key] ?? "unset");
    }
}
