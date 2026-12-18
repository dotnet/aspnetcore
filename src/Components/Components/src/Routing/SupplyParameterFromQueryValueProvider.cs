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

    private Dictionary<ComponentState, ReadOnlyMemory<char>>? _subscribers;
    private Dictionary<Router, string?>? _routerLocations;

    private string? _lastUri;
    private bool _isSubscribedToLocationChanges;
    private bool _publicationRequested;
    private bool _isProcessingLocationChange;
    private (ComponentState Subscriber, string Location)? _activeNotification;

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
            var location = _activeNotification is { } notification && notification.Subscriber == subscriber
                ? notification.Location
                : GetRenderedQueryLocation(subscriber);

            if (location is not null && location != _lastUri)
            {
                query = QueryParameterValueSupplier.GetQueryString(location);
                supplier = GetRenderedQuerySupplier(query);
            }

            if (_subscribers?.ContainsKey(subscriber) == true)
            {
                _subscribers[subscriber] = query;
            }
        }

        var attribute = (SupplyParameterFromQueryAttribute)parameterInfo.Attribute; // Must be a valid cast because we check in CanSupplyValue
        var queryParameterName = attribute.Name ?? parameterInfo.PropertyName;
        return supplier.GetQueryParameterValue(parameterInfo.PropertyType, queryParameterName);
    }

    private string? GetRenderedQueryLocation(ComponentState subscriber)
    {
        if (_routerLocations is not { Count: > 0 })
        {
            return null;
        }

        var routeRender = subscriber.Renderer.GetRouteQueryRender(subscriber.ComponentId);
        for (var ancestor = subscriber.LogicalParentComponentState; ancestor is not null; ancestor = ancestor.LogicalParentComponentState)
        {
            if (ancestor.Component is Router router)
            {
                var pendingRender = TakePendingRouteRender(router, ref routeRender);
                if (_routerLocations.TryGetValue(router, out var location))
                {
                    if (pendingRender is not null)
                    {
                        location = pendingRender.Location;
                    }

                    if (location is not null)
                    {
                        return location;
                    }
                }
            }
        }

        return null;
    }

    // Only a diff that supplies parameters to this branch can give it a pending route's query.
    private static RouteQueryRender? TakePendingRouteRender(Router router, ref RouteQueryRender? routeRender)
    {
        if (routeRender?.Router != router)
        {
            return null;
        }

        var current = routeRender;
        routeRender = current.Parent;
        return current;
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
        _subscribers ??= new();
        _subscribers.TryAdd(subscriber, default);
        SubscribeToLocationChanges();
    }

    public void Unsubscribe(ComponentState subscriber, in CascadingParameterInfo parameterInfo)
    {
        // ICascadingValueSupplier is internal, and Subscribe should always precede Unsubscribe.
        Debug.Assert(_subscribers is not null);
        _subscribers.Remove(subscriber);

        if (_subscribers.Count == 0)
        {
            UnsubscribeFromLocationChanges();
        }
    }

    [MemberNotNull(nameof(_queryParameterValueSupplier))]
    private void TryUpdateUri()
    {
        _queryParameterValueSupplier ??= new();

        // NavigationManager triggers Router.OnLocationChanged which calls GetCurrentValue before this class's OnLocationHandler
        // gets a chance to run, so we have to compare strings rather than rely on OnLocationChanged always running before Uri updates.
        if (navigationManager.Uri == _lastUri)
        {
            return;
        }

        var query = QueryParameterValueSupplier.GetQueryString(navigationManager.Uri);

        if (!query.Span.SequenceEqual(QueryParameterValueSupplier.GetQueryString(_lastUri).Span))
        {
            _queryParameterValueSupplier.ReadParametersFromQuery(query);
        }

        _lastUri = navigationManager.Uri;
    }

    private void SubscribeToLocationChanges()
    {
        if (_isSubscribedToLocationChanges)
        {
            return;
        }

        _isSubscribedToLocationChanges = true;
        navigationManager.LocationChanged += OnLocationChanged;
    }

    private void UnsubscribeFromLocationChanges()
    {
        if (!_isSubscribedToLocationChanges)
        {
            return;
        }

        _isSubscribedToLocationChanges = false;
        navigationManager.LocationChanged -= OnLocationChanged;
    }

    private void OnLocationChanged(object? sender, LocationChangedEventArgs args)
        => PublishQueryUpdates();

    internal void RegisterRouter(Router router)
        => (_routerLocations ??= new(ReferenceEqualityComparer.Instance)).Add(router, null);

    internal void UnregisterRouter(Router router)
        => _routerLocations?.Remove(router);

    internal bool TryCommitRouterLocation(Router router, string? location)
    {
        if (_routerLocations?.ContainsKey(router) == true)
        {
            _routerLocations[router] = location;
            return true;
        }

        return false;
    }

    private bool IsInOutgoingRoute(ComponentState subscriber, string location)
    {
        if (_routerLocations is { Count: > 0 })
        {
            var routeRender = subscriber.Renderer.GetRouteQueryRender(subscriber.ComponentId);
            for (var ancestor = subscriber.LogicalParentComponentState; ancestor is not null; ancestor = ancestor.LogicalParentComponentState)
            {
                if (ancestor.Component is Router router)
                {
                    var pendingRender = TakePendingRouteRender(router, ref routeRender);
                    if (_routerLocations.TryGetValue(router, out var renderedLocation) &&
                        (renderedLocation is not null && renderedLocation != location ||
                         pendingRender?.Location is { } pendingLocation && pendingLocation != location))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    internal void PublishQueryUpdates(Action? processPendingRenders = null)
    {
        _publicationRequested = true;
        if (_isProcessingLocationChange)
        {
            return;
        }

        _isProcessingLocationChange = true;
        try
        {
            while (_publicationRequested)
            {
                _publicationRequested = false;
                if (_subscribers is not { Count: > 0 })
                {
                    continue;
                }

                var location = navigationManager.Uri;
                var query = QueryParameterValueSupplier.GetQueryString(location);
                List<ComponentState>? subscribersToNotify = null;
                foreach (var (subscriber, deliveredQuery) in _subscribers)
                {
                    if (!deliveredQuery.Span.SequenceEqual(query.Span) && !IsInOutgoingRoute(subscriber, location))
                    {
                        (subscribersToNotify ??= new()).Add(subscriber);
                    }
                }

                if (subscribersToNotify is null)
                {
                    continue;
                }

                if (processPendingRenders is not null)
                {
                    // Subscription slots can be reused after disposal. Notify parents before children.
                    subscribersToNotify.Sort(static (left, right) => left.ComponentId.CompareTo(right.ComponentId));
                }

                // Parameter delivery can add or remove subscriptions, or initiate another navigation.
                foreach (var subscriber in subscribersToNotify)
                {
                    if (navigationManager.Uri != location)
                    {
                        break;
                    }

                    if (_subscribers.TryGetValue(subscriber, out var deliveredQuery) &&
                        !deliveredQuery.Span.SequenceEqual(query.Span) &&
                        !IsInOutgoingRoute(subscriber, location))
                    {
                        // A setter can navigate before the next cascading value is read. Finish delivering this query
                        // before the next publication pass handles the new location.
                        _activeNotification = (subscriber, location);
                        try
                        {
                            subscriber.NotifyCascadingValueChanged(ParameterViewLifetime.Unbound);
                        }
                        finally
                        {
                            _activeNotification = null;
                        }

                        processPendingRenders?.Invoke();
                    }
                }
            }
        }
        finally
        {
            _isProcessingLocationChange = false;
        }
    }

    public void Dispose() => UnsubscribeFromLocationChanges();
}
