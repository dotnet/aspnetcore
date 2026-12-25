// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using Microsoft.AspNetCore.Components.Routing;

namespace Microsoft.AspNetCore.Components.Rendering;

[DebuggerDisplay($"{{{nameof(GetDebuggerDisplay)}(),nq}}")]
internal readonly struct RenderQueueEntry
{
    public readonly ComponentState ComponentState;
    public readonly RenderFragment RenderFragment;
    internal readonly RouteQueryRender? RouteQueryRender;

    public RenderQueueEntry(ComponentState componentState, RenderFragment renderFragment)
        : this(componentState, renderFragment, routeQueryRender: null)
    {
    }

    internal RenderQueueEntry(ComponentState componentState, RenderFragment renderFragment, RouteQueryRender? routeQueryRender)
    {
        ComponentState = componentState;
        RenderFragment = renderFragment ?? throw new ArgumentNullException(nameof(renderFragment));
        RouteQueryRender = routeQueryRender;
    }

    private string GetDebuggerDisplay()
    {
        return $"ComponentId = {ComponentState.ComponentId}, Type = {ComponentState.Component.GetType().Name}";
    }
}
