// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using RouteData = Microsoft.AspNetCore.Components.RouteData;

namespace BlazorE2E.NotFoundApp.Components;

/// <summary>
/// A router of the app's own, for static rendering: it renders the page that endpoint routing matched. Like most
/// custom routers, it has no <c>NotFoundPage</c>, so it renders nothing for "not found".
/// </summary>
public sealed class CustomRouter : IComponent
{
    private RenderHandle renderHandle;

    [Inject] private IRoutingStateProvider RoutingStateProvider { get; set; } = default!;

    [Parameter, EditorRequired] public RenderFragment<RouteData> Found { get; set; } = default!;

    public void Attach(RenderHandle renderHandle) => this.renderHandle = renderHandle;

    public Task SetParametersAsync(ParameterView parameters)
    {
        parameters.SetParameterProperties(this);
        if (RoutingStateProvider.RouteData is { } routeData)
        {
            renderHandle.Render(Found(routeData));
        }

        return Task.CompletedTask;
    }
}