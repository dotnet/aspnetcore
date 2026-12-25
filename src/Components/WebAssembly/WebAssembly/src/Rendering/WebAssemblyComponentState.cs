// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Rendering;

namespace Microsoft.AspNetCore.Components.WebAssembly.Rendering;

/// <summary>
/// Specialized ComponentState for WebAssembly rendering that supports ComponentMarkerKey for state persistence.
/// </summary>
internal sealed class WebAssemblyComponentState : ComponentState
{
    private readonly WebAssemblyRenderer _renderer;
    private TaskCompletionSource? _disposalStarted;
    private bool _disposed;

    public WebAssemblyComponentState(
        WebAssemblyRenderer renderer,
        int componentId,
        IComponent component,
        ComponentState? parentComponentState)
        : base(renderer, componentId, component, parentComponentState)
    {
        _renderer = renderer;
    }

    internal Task DisposalStarted
        => _disposed ? Task.CompletedTask : (_disposalStarted ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

    public override ValueTask DisposeAsync()
    {
        _disposed = true;
        _disposalStarted?.TrySetResult();
        return base.DisposeAsync();
    }

    protected override object? GetComponentKey()
    {
        var markerKey = _renderer.GetMarkerKey(this);

        // If we have a ComponentMarkerKey, return it for state persistence consistency
        if (markerKey != default)
        {
            return markerKey.Serialized();
        }

        // Fall back to the default implementation
        return base.GetComponentKey();
    }
}
