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

    /// <summary>
    /// Gets a locator for the reconnection UI that Blazor shows while the page's circuit is disconnected. Assert on its
    /// visibility with Playwright's assertions.
    /// </summary>
    /// <remarks>
    /// <para>
    /// If the page has an element with the reconnection dialog's ID, Blazor shows the app's own UI: it sets classes on
    /// the element, such as <c>components-reconnect-show</c>, and the app's styles decide whether it's visible. The
    /// locator finds that element. Otherwise, Blazor adds its default UI, which draws in a shadow root whose host
    /// element has no size. The locator finds the default UI's dialog, the part that users see.
    /// </para>
    /// <para>
    /// An enhanced navigation can remove the default UI from the page while Blazor reconnects, so the UI doesn't show
    /// then.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// await using var disconnection = await Page.DisconnectCircuitAsync();
    /// await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();
    ///
    /// await disconnection.ReconnectAsync();
    /// await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
    /// </code>
    /// </example>
    /// <param name="page">The page.</param>
    /// <param name="dialogId">
    /// The ID of the reconnection dialog, if the app sets one in Blazor's reconnection options. The default is Blazor's.
    /// </param>
    /// <returns>The locator.</returns>
    public static ILocator GetReconnectionUI(this IPage page, string dialogId = DefaultReconnectionDialogId)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentException.ThrowIfNullOrEmpty(dialogId);

        // The default UI's host has no light DOM children, and Playwright's CSS reaches into open shadow roots.
        var host = $"[id=\"{dialogId.Replace("\"", "\\\"", StringComparison.Ordinal)}\"]";
        return page.Locator($"{host}:empty .components-reconnect-dialog, {host}:not(:empty)");
    }

    private const string DefaultReconnectionDialogId = "components-reconnect-modal";
}