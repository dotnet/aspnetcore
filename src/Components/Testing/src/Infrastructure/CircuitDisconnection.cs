// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

/// <summary>
/// The circuit of a page whose connection the test closed with
/// <see cref="BlazorCircuitExtensions.DisconnectCircuitAsync(IPage, TimeSpan?)"/>. Blazor tries to reconnect right away,
/// and the test holds that attempt, so the page stays disconnected until the test calls <see cref="ReconnectAsync"/>.
/// </summary>
/// <remarks>
/// While the page is disconnected, it shows Blazor's reconnection UI (see
/// <see cref="BlazorCircuitExtensions.GetReconnectionUI(IPage, string)"/>), and its Server components don't handle events.
/// Changes that need the circuit, such as adding a Server component during an enhanced navigation, wait until the page
/// reconnects. Disposing the disconnection lets the page reconnect without waiting for it.
/// </remarks>
/// <example>
/// <code>
/// await using var disconnection = await Page.DisconnectCircuitAsync();
/// await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();
///
/// await disconnection.ReconnectAsync();
/// await Page.GetByRole(AriaRole.Button, new() { Name = "Click me" }).ClickAsync();
/// </code>
/// </example>
public sealed partial class CircuitDisconnection : IAsyncDisposable
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    private readonly IPage _page;
    private readonly ResourceLock _reconnection;

    private CircuitDisconnection(IPage page, ResourceLock reconnection)
    {
        _page = page;
        _reconnection = reconnection;
    }

    internal static async Task<CircuitDisconnection> CreateAsync(IPage page, TimeSpan? timeout)
    {
        var actualTimeout = timeout ?? DefaultTimeout;
        var reconnection = await ResourceLock.CreateAsync(page, NegotiationPattern()).ConfigureAwait(false);
        try
        {
            // Blazor closes the connection as if the network dropped it, so it tries to reconnect.
            var closed = await page.EvaluateAsync<bool>("""
                async () => {
                  const closeConnection = window.Blazor?._internal?.forceCloseConnection;
                  if (typeof closeConnection !== 'function') {
                    return false;
                  }

                  await closeConnection();
                  return true;
                }
                """).ConfigureAwait(false);
            if (!closed)
            {
                throw new InvalidOperationException(
                    "The page hasn't started a circuit. Disconnect a page that renders Server components interactively.");
            }

            try
            {
                await reconnection.WaitForRequestAsync().WaitAsync(actualTimeout).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                throw new TimeoutException(
                    $"Blazor didn't try to reconnect the circuit within {actualTimeout.TotalSeconds:0.###} seconds after its " +
                    "connection closed. Check that the page has an active circuit.");
            }
        }
        catch
        {
            await reconnection.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        return new CircuitDisconnection(page, reconnection);
    }

    /// <summary>
    /// Lets the page reconnect, and waits until it's ready for interaction again (see
    /// <see cref="BlazorReadinessExtensions.WaitForBlazorReadyAsync(IPage, TimeSpan?)"/>).
    /// </summary>
    /// <param name="timeout">How long to wait for the page to be ready. The default is 30 seconds.</param>
    /// <exception cref="TimeoutException">The page isn't ready in time.</exception>
    public async Task ReconnectAsync(TimeSpan? timeout = null)
    {
        await _reconnection.ReleaseAsync().ConfigureAwait(false);
        await _page.WaitForBlazorReadyAsync(timeout).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => _reconnection.DisposeAsync();

    // The negotiation that starts a connection to Blazor's circuit endpoint.
    [GeneratedRegex("/_blazor/negotiate")]
    private static partial Regex NegotiationPattern();
}
