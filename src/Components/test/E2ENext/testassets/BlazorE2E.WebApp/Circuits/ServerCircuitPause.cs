// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios.Circuits;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace BlazorE2E.WebApp.Circuits;

/// <summary>
/// Pauses the circuit of its scope from the server, for the server pause scenario.
/// </summary>
internal sealed class ServerCircuitPause : CircuitHandler, IServerCircuitPause
{
    private Circuit? _circuit;

    public override Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        _circuit = circuit;
        return Task.CompletedTask;
    }

    public override Task OnConnectionDownAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        _circuit = null;
        return Task.CompletedTask;
    }

    public Task<bool> RequestPauseAsync() => _circuit is { } circuit ? circuit.RequestCircuitPauseAsync() : Task.FromResult(false);
}
