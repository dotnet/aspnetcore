// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

/// <summary>
/// Controls the connection of a page's Blazor circuit.
/// </summary>
public static class BlazorCircuitExtensions
{
    /// <summary>
    /// Closes the connection of the page's circuit, and waits until Blazor tries to reconnect, which the test holds until
    /// it calls <see cref="CircuitDisconnection.ReconnectAsync(TimeSpan?)"/>.
    /// </summary>
    /// <param name="page">A page with an active circuit, which renders Server components interactively.</param>
    /// <param name="timeout">How long to wait for Blazor to try to reconnect. The default is 30 seconds.</param>
    /// <returns>The disconnection.</returns>
    /// <exception cref="TimeoutException">Blazor didn't try to reconnect in time.</exception>
    /// <exception cref="InvalidOperationException">The page hasn't started a circuit.</exception>
    public static Task<CircuitDisconnection> DisconnectCircuitAsync(this IPage page, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(page);

        return CircuitDisconnection.CreateAsync(page, timeout);
    }
}