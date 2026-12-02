// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components.Rendering;

namespace Microsoft.AspNetCore.Components.Routing;

internal sealed class SupplyParameterFromQueryValueProvider(NavigationManager navigationManager) : ICascadingValueSupplier, IDisposable
{
    private QueryParameterValueSupplier? _queryParameterValueSupplier;
    private QueryParameterValueSupplier? _renderedQueryParameterValueSupplier;
    private ReadOnlyMemory<char> _renderedQuery;

    private HashSet<ComponentState>? _subscribers;
    private Dictionary<ComponentState, ReadOnlyMemory<char>>? _pendingSubscribers;
    private Dictionary<Router, string>? _routerLocations;

    private string? _lastUri;
    private string? _lastPublishedUri;
    private bool _isSubscribedToLocationChanges;
    private bool _queryChanged;
    private bool _hasPendingLocationChange;
    private bool _isProcessingLocationChange;

    public bool IsFixed => false;

    public bool CanSupplyValue(in CascadingParameterInfo parameterInfo)
        => parameterInfo.Attribute is SupplyParameterFromQueryAttribute;

    public object? GetCurrentValue(object? key, in CascadingParameterInfo parameterInfo)
    {
        TryUpdateUri();

        var supplier = _queryParameterValueSupplier;
        var query = QueryParameterValueSupplier.GetQueryString(_lastUri);
        if (key is ComponentState subscriber)
        {
            // While the router awaits navigation, ordinary parameter updates still belong to its rendered route.
            for (var ancestor = subscriber.LogicalParentComponentState; ancestor is not null; ancestor = ancestor.LogicalParentComponentState)
            {
                if (ancestor.Component is Router { RenderedQueryLocation: { } location })
                {
                    if (location != _lastUri)
                    {
                        query = QueryParameterValueSupplier.GetQueryString(location);
                        supplier = GetRenderedQuerySupplier(query);
                    }

                    break;
                }
            }

            if (_pendingSubscribers?.ContainsKey(subscriber) == true)
            {
                _pendingSubscribers[subscriber] = query;
            }
        }

        var attribute = (SupplyParameterFromQueryAttribute)parameterInfo.Attribute; // Must be a valid cast because we check in CanSupplyValue
        var queryParameterName = attribute.Name ?? parameterInfo.PropertyName;
        return supplier.GetQueryParameterValue(parameterInfo.PropertyType, queryParameterName);
    }

    private QueryParameterValueSupplier GetRenderedQuerySupplier(ReadOnlyMemory<char> query)
    {
        _renderedQueryParameterValueSupplier ??= new();
        if (!_renderedQuery.Span.SequenceEqual(query.Span))
        {
            _renderedQueryParameterValueSupplier.ReadParametersFromQuery(query);
            _renderedQuery = query;
        }

        return _renderedQueryParameterValueSupplier;
    }

    public void Subscribe(ComponentState subscriber, in CascadingParameterInfo parameterInfo)
    {
        if (_pendingSubscribers?.Count > 0 ||
            ((TryUpdateUri() || _lastPublishedUri != navigationManager.Uri) && _isSubscribedToLocationChanges) ||
            _isProcessingLocationChange)
        {
            // New subscribers read the current query when they receive their initial parameters.
            _pendingSubscribers ??= new();
            _pendingSubscribers.TryAdd(subscriber, default);
            return;
        }

        _subscribers ??= new();
        _subscribers.Add(subscriber);
        SubscribeToLocationChanges();
    }

    public void Unsubscribe(ComponentState subscriber, in CascadingParameterInfo parameterInfo)
    {
        // ICascadingValueSupplier is internal, and Subscribe should always precede Unsubscribe.
        Debug.Assert(_subscribers is not null);
        _subscribers.Remove(subscriber);
        _pendingSubscribers?.Remove(subscriber);

        if (_subscribers.Count == 0 && _pendingSubscribers is null or { Count: 0 })
        {
            UnsubscribeFromLocationChanges();
        }
    }

    [MemberNotNull(nameof(_queryParameterValueSupplier))]
    private bool TryUpdateUri()
    {
        _queryParameterValueSupplier ??= new();

        // NavigationManager triggers Router.OnLocationChanged which calls GetCurrentValue before this class's OnLocationHandler
        // gets a chance to run, so we have to compare strings rather than rely on OnLocationChanged always running before Uri updates.
        if (navigationManager.Uri == _lastUri)
        {
            return false;
        }

        var query = QueryParameterValueSupplier.GetQueryString(navigationManager.Uri);

        if (!query.Span.SequenceEqual(QueryParameterValueSupplier.GetQueryString(_lastUri).Span))
        {
            _queryChanged = true;
            _queryParameterValueSupplier.ReadParametersFromQuery(query);
        }

        _lastUri = navigationManager.Uri;
        return true;
    }

    private void SubscribeToLocationChanges()
    {
        if (_isSubscribedToLocationChanges)
        {
            return;
        }

        _isSubscribedToLocationChanges = true;
        _lastPublishedUri = navigationManager.Uri;
        navigationManager.LocationChanged += OnLocationChanged;
    }

    private void UnsubscribeFromLocationChanges()
    {
        if (!_isSubscribedToLocationChanges)
        {
            return;
        }

        _isSubscribedToLocationChanges = false;
        _hasPendingLocationChange = false;
        navigationManager.LocationChanged -= OnLocationChanged;
    }

    private void OnLocationChanged(object? sender, LocationChangedEventArgs args)
    {
        _hasPendingLocationChange = true;
        PublishQueryUpdates();
    }

    internal void RegisterRouter(Router router)
        => (_routerLocations ??= new(ReferenceEqualityComparer.Instance)).Add(router, navigationManager.Uri);

    internal bool UnregisterRouter(Router router)
        => _routerLocations?.Remove(router) == true && CanPublishQueryUpdates(navigationManager.Uri);

    internal void OnRouterRendered(Router router, string location)
    {
        if (_routerLocations?.ContainsKey(router) == true)
        {
            _routerLocations[router] = location;
            PublishQueryUpdates();
        }
    }

    private bool CanPublishQueryUpdates(string location)
    {
        if (!_hasPendingLocationChange)
        {
            return false;
        }

        if (_routerLocations is not null)
        {
            // Until the route tree is updated, the current subscribers can still include the outgoing page.
            foreach (var renderedLocation in _routerLocations.Values)
            {
                if (renderedLocation != location)
                {
                    return false;
                }
            }
        }

        return true;
    }

    internal void PublishQueryUpdates()
    {
        if (_isProcessingLocationChange)
        {
            return;
        }

        _isProcessingLocationChange = true;
        try
        {
            var location = navigationManager.Uri;
            while (CanPublishQueryUpdates(location))
            {
                Debug.Assert(_subscribers is not null);

                _hasPendingLocationChange = false;
                _lastPublishedUri = location;
                TryUpdateUri();

                if (_queryChanged)
                {
                    _queryChanged = false;
                    foreach (var subscriber in _subscribers)
                    {
                        if (navigationManager.Uri != location)
                        {
                            _queryChanged = true;
                            break;
                        }

                        subscriber.NotifyCascadingValueChanged(ParameterViewLifetime.Unbound);
                    }
                }

                PromotePendingSubscribers(location);

                location = navigationManager.Uri;
            }
        }
        finally
        {
            _isProcessingLocationChange = false;
        }
    }

    private void PromotePendingSubscribers(string location)
    {
        var currentQuery = QueryParameterValueSupplier.GetQueryString(location);
        while (_pendingSubscribers is { Count: > 0 } && navigationManager.Uri == location)
        {
            List<ComponentState>? staleSubscribers = null;
            foreach (var (subscriber, deliveredQuery) in _pendingSubscribers)
            {
                if (_subscribers!.Add(subscriber) && !deliveredQuery.Span.SequenceEqual(currentQuery.Span))
                {
                    (staleSubscribers ??= new()).Add(subscriber);
                }
            }

            _pendingSubscribers.Clear();
            if (staleSubscribers is null)
            {
                break;
            }

            foreach (var subscriber in staleSubscribers)
            {
                if (navigationManager.Uri != location)
                {
                    _queryChanged = true;
                    return;
                }

                if (_subscribers!.Contains(subscriber))
                {
                    subscriber.NotifyCascadingValueChanged(ParameterViewLifetime.Unbound);
                }
            }
        }
    }

    public void Dispose() => UnsubscribeFromLocationChanges();
}
