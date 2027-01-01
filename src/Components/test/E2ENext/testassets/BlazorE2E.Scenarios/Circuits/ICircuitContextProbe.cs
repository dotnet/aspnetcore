// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace BlazorE2E.Scenarios.Circuits;

/// <summary>
/// Tells whether the code that runs now runs in the context of a circuit's inbound activity (see
/// <c>CircuitHandler.CreateInboundActivityHandler</c>). The Blazor Web App registers it when it runs Server components.
/// </summary>
public interface ICircuitContextProbe
{
    bool HasCircuitContext { get; }
}
