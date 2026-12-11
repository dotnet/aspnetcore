// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Routing;

internal sealed class RouteQueryRender(Router router, string? location, SupplyParameterFromQueryValueProvider provider)
{
    public Router Router { get; } = router;
    public string? Location { get; } = location;
    public RouteQueryRender? Parent { get; set; }
    public SupplyParameterFromQueryValueProvider Provider { get; } = provider;

    public bool Commit() => Provider.TryCommitRouterLocation(Router, Location);
}
