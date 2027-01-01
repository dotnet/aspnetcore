// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace BlazorE2E.ClassicHost.Client;

/// <summary>
/// A scoped service that persists its state in the page when the server prerenders it, and restores it in the
/// interactive app. The page changes the state while it renders, to show which value the page persists.
/// </summary>
public sealed class PreserveStateService : IDisposable
{
    private readonly PersistentComponentState _componentApplicationState;
    private readonly PersistingComponentStateSubscription _persistingSubscription;
    private ServiceState _state = new();

    public PreserveStateService(PersistentComponentState componentApplicationState)
    {
        _componentApplicationState = componentApplicationState;
        _persistingSubscription = _componentApplicationState.RegisterOnPersisting(PersistState, RenderMode.InteractiveAuto);
        _state = _componentApplicationState.TryTakeFromJson<ServiceState>("Service", out var state) && state is not null
            ? state
            : new ServiceState { TheState = Guid.NewGuid() };
    }

    public Guid Guid => _state.TheState;

    public void NewState() => _state = new ServiceState { TheState = Guid.NewGuid() };

    public void Dispose() => _persistingSubscription.Dispose();

    private Task PersistState()
    {
        _componentApplicationState.PersistAsJson("Service", _state);
        return Task.CompletedTask;
    }

    private sealed class ServiceState
    {
        public Guid TheState { get; set; }
    }
}
