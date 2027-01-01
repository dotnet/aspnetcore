// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios.Circuits;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace BlazorE2E.WebApp.Circuits;

/// <summary>
/// Records whether code runs in a circuit's inbound activity, for the circuit context scenario.
/// </summary>
internal sealed class CircuitContextProbe : CircuitHandler, ICircuitContextProbe
{
    private readonly AsyncLocal<bool> _hasCircuitContext = new();

    public bool HasCircuitContext => _hasCircuitContext.Value;

    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(
        Func<CircuitInboundActivityContext, Task> next)
        => async context =>
        {
            _hasCircuitContext.Value = true;
            await next(context);
            _hasCircuitContext.Value = false;
        };
}
