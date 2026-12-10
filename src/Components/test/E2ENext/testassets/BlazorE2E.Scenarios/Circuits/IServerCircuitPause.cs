// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace BlazorE2E.Scenarios.Circuits;

/// <summary>
/// Asks the server to pause the current circuit (see <c>Circuit.RequestCircuitPauseAsync</c>). The Blazor Web App
/// registers it when it runs Server components.
/// </summary>
public interface IServerCircuitPause
{
    Task<bool> RequestPauseAsync();
}
