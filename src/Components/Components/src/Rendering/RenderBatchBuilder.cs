// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Routing;

namespace Microsoft.AspNetCore.Components.Rendering;

/// <summary>
/// Collects the data produced by the rendering system during the course
/// of rendering a single batch. This tracks both the final output data
/// and the intermediate states (such as the queue of components still to
/// be rendered).
/// </summary>
internal sealed class RenderBatchBuilder : IDisposable
{
    // A value that, if changed, causes expiry of all ParameterView instances issued
    // for this RenderBatchBuilder. This is to prevent invalid reads from arrays that
    // may have been returned to the shared pool.
    private int _parameterViewValidityStamp;
    private Dictionary<int, RouteQueryRender>? _routeQueryRenders;
    private Queue<(ComponentState Component, ParameterView Parameters, RouteQueryRender? Route)>? _deferredRouteParameters;
    private Dictionary<int, int>? _deferredRouteParameterCounts;
    private Dictionary<int, int>? _queuedRenderCounts;
    private Dictionary<(int ComponentId, RouteQueryRender? Route), int>? _queuedRouteRenderCounts;

    // Primary result data
    public ArrayBuilder<RenderTreeDiff> UpdatedComponentDiffs { get; } = new ArrayBuilder<RenderTreeDiff>();
    public ArrayBuilder<int> DisposedComponentIds { get; } = new ArrayBuilder<int>();
    public ArrayBuilder<ulong> DisposedEventHandlerIds { get; } = new ArrayBuilder<ulong>();
    public ArrayBuilder<NamedEventChange>? NamedEventChanges;

    // Buffers referenced by UpdatedComponentDiffs
    public ArrayBuilder<RenderTreeEdit> EditsBuffer { get; } = new ArrayBuilder<RenderTreeEdit>(64);
    public ArrayBuilder<RenderTreeFrame> ReferenceFramesBuffer { get; } = new ArrayBuilder<RenderTreeFrame>(64);

    // State of render pipeline
    private readonly Queue<RenderQueueEntry> _componentRenderQueue = new();
    public int ComponentRenderQueueCount => _componentRenderQueue.Count;
    internal bool HasDeferredRouteParameters => _deferredRouteParameters is { Count: > 0 };
    public Queue<int> ComponentDisposalQueue { get; } = new Queue<int>();

    // Scratch data structure for understanding attribute diffs.
    public Dictionary<string, int> AttributeDiffSet { get; } = new Dictionary<string, int>();

    public int ParameterViewValidityStamp => _parameterViewValidityStamp;

    internal RouteQueryRender? GetRouteQueryRender(int componentId)
        => _routeQueryRenders is not null && _routeQueryRenders.TryGetValue(componentId, out var render) ? render : null;

    internal void EnqueueRender(RenderQueueEntry entry)
    {
        _componentRenderQueue.Enqueue(entry);
        if (_queuedRenderCounts is not null)
        {
            IndexQueuedRender(entry);
        }
    }

    internal RenderQueueEntry DequeueRender()
    {
        var entry = _componentRenderQueue.Dequeue();
        if (_queuedRenderCounts is not null)
        {
            var componentId = entry.ComponentState.ComponentId;
            DecrementCount(_queuedRenderCounts, componentId);
            DecrementCount(_queuedRouteRenderCounts!, (componentId, entry.RouteQueryRender));
        }

        return entry;
    }

    internal bool TryDequeueDeferredRouteParameters(out (ComponentState Component, ParameterView Parameters, RouteQueryRender? Route) deferred)
    {
        if (_deferredRouteParameters is not null && _deferredRouteParameters.TryDequeue(out deferred))
        {
            DecrementCount(_deferredRouteParameterCounts!, deferred.Component.ComponentId);
            return true;
        }

        deferred = default;
        return false;
    }

    internal void SupplyRetainedComponentParameters(ComponentState component, ParameterView parameters, RouteQueryRender? route)
    {
        if (MustDeferRouteParameters(component, route))
        {
            // Finish already queued renders before changing the parameters they might read.
            (_deferredRouteParameters ??= new()).Enqueue((component, parameters.Clone(ParameterViewLifetime.Unbound), route));
            IncrementCount(_deferredRouteParameterCounts ??= new(), component.ComponentId);
            return;
        }

        SetRouteQueryRender(component, route);
        component.SetDirectParameters(parameters);
    }

    private bool MustDeferRouteParameters(ComponentState component, RouteQueryRender? route)
    {
        var componentId = component.ComponentId;
        if (_deferredRouteParameterCounts?.ContainsKey(componentId) == true)
        {
            return true;
        }

        if (_componentRenderQueue.Count == 0 || (route is null && GetRouteQueryRender(componentId) is null))
        {
            return false;
        }

        // Build the index only if route parameter delivery needs to inspect an existing queue.
        if (_queuedRenderCounts is null)
        {
            _queuedRenderCounts = new();
            _queuedRouteRenderCounts = new();
            foreach (var entry in _componentRenderQueue)
            {
                IndexQueuedRender(entry);
            }
        }

        return _queuedRenderCounts.TryGetValue(componentId, out var count) &&
            count > _queuedRouteRenderCounts!.GetValueOrDefault((componentId, route));
    }

    private void IndexQueuedRender(RenderQueueEntry entry)
    {
        var componentId = entry.ComponentState.ComponentId;
        IncrementCount(_queuedRenderCounts!, componentId);
        IncrementCount(_queuedRouteRenderCounts!, (componentId, entry.RouteQueryRender));
    }

    private static void IncrementCount<TKey>(Dictionary<TKey, int> counts, TKey key) where TKey : notnull
        => counts[key] = counts.GetValueOrDefault(key) + 1;

    private static void DecrementCount<TKey>(Dictionary<TKey, int> counts, TKey key) where TKey : notnull
    {
        var count = counts[key];
        if (count == 1)
        {
            counts.Remove(key);
        }
        else
        {
            counts[key] = count - 1;
        }
    }

    internal void ClearRouteQueryRenders() => _routeQueryRenders?.Clear();

    internal void SetRouteQueryRender(ComponentState child, RouteQueryRender? render)
    {
        if (render is null && _routeQueryRenders is not { Count: > 0 })
        {
            return;
        }

        // Section content follows its declaring component, not the outlet that renders it.
        if (child.LogicalParentComponentState is { } logicalParent && logicalParent != child.ParentComponentState)
        {
            render = GetRouteQueryRender(logicalParent.ComponentId);
        }

        if (render is not null)
        {
            (_routeQueryRenders ??= new())[child.ComponentId] = render;
        }
        else
        {
            _routeQueryRenders?.Remove(child.ComponentId);
        }
    }

    internal StackObjectPool<Dictionary<object, KeyedItemInfo>> KeyedItemInfoDictionaryPool { get; }
        = new StackObjectPool<Dictionary<object, KeyedItemInfo>>(maxPreservedItems: 10, () => new Dictionary<object, KeyedItemInfo>());

    public void ClearStateForCurrentBatch()
    {
        // This method is used to reset the builder back to a default state so it can
        // begin building the next batch. That means clearing all the tracked state, but
        // *not* clearing the render queue because it may already hold work for the
        // next batch. Its index can be rebuilt if the next batch needs it.

        EditsBuffer.Clear();
        ReferenceFramesBuffer.Clear();
        UpdatedComponentDiffs.Clear();
        DisposedComponentIds.Clear();
        DisposedEventHandlerIds.Clear();
        AttributeDiffSet.Clear();
        NamedEventChanges?.Clear();
        ClearRouteQueryRenders();
        _deferredRouteParameters?.Clear();
        _deferredRouteParameterCounts?.Clear();
        _queuedRenderCounts = null;
        _queuedRouteRenderCounts = null;
    }

    public RenderBatch ToBatch()
        => new RenderBatch(
            UpdatedComponentDiffs.ToRange(),
            ReferenceFramesBuffer.ToRange(),
            DisposedComponentIds.ToRange(),
            DisposedEventHandlerIds.ToRange(),
            NamedEventChanges?.ToRange());

    public void InvalidateParameterViews()
    {
        // Wrapping is fine because all that matters is whether a snapshotted value matches
        // the current one. There's no plausible case where it wraps around and happens to
        // increment all the way back to a previously-snapshotted value on the exact same
        // call that's checking the value.
        if (_parameterViewValidityStamp == int.MaxValue)
        {
            _parameterViewValidityStamp = int.MinValue;
        }
        else
        {
            _parameterViewValidityStamp++;
        }
    }

    public void AddNamedEvent(int componentId, int frameIndex, ref RenderTreeFrame frame)
    {
        NamedEventChanges ??= new();
        NamedEventChanges.Append(new NamedEventChange(NamedEventChangeType.Added, componentId, frameIndex, frame.NamedEventType, frame.NamedEventAssignedName));
    }

    public void RemoveNamedEvent(int componentId, int frameIndex, ref RenderTreeFrame frame)
    {
        NamedEventChanges ??= new();
        NamedEventChanges.Append(new NamedEventChange(NamedEventChangeType.Removed, componentId, frameIndex, frame.NamedEventType, frame.NamedEventAssignedName));
    }

    public void Dispose()
    {
        EditsBuffer.Dispose();
        ReferenceFramesBuffer.Dispose();
        UpdatedComponentDiffs.Dispose();
        DisposedComponentIds.Dispose();
        DisposedEventHandlerIds.Dispose();
        NamedEventChanges?.Dispose();
    }
}
