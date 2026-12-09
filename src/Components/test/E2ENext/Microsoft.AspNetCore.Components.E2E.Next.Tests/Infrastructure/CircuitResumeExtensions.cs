// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Steps of the circuit resume scenarios (circuit/disconnection and circuit/server-pause), with Blazor's reconnection UI
/// or the app's (custom-reconnect-ui).
/// </summary>
/// <remarks>
/// <para>
/// Blazor shows the paused UI when a pause starts, before the server has persisted the circuit, and a resume during the
/// pause fails, so the UI reloads the page. The steps wait until the pause has finished before they resume: the client
/// closes the connection, and SignalR logs "Connection disconnected." at the Information level, so the tests set
/// <c>circuit.logLevel</c> to 2.
/// </para>
/// <para>
/// When the connection drops instead, the server persists the circuit in the background when it evicts it. The steps
/// wait for the circuit's <c>DisposeStarted</c> event, which comes after that, so the tests log
/// <see cref="CircuitHostCategory"/> at the Debug level.
/// </para>
/// </remarks>
internal static class CircuitResumeExtensions
{
    public const string CircuitHostCategory = "Microsoft.AspNetCore.Components.Server.Circuits.CircuitHost";

    public static string DisconnectionScenario(bool useCustomReconnectionUI)
        => useCustomReconnectionUI ? "circuit/disconnection?custom-reconnect-ui" : "circuit/disconnection";

    /// <summary>The render GUID of the persistent counter, which changes when the counter renders in a new circuit.</summary>
    public static ILocator PersistentCounterRender(this IPage page) => page.Locator("#persistent-counter-render");

    /// <summary>
    /// Drops the circuit's connection and lets Blazor reconnect once the server has persisted the circuit. The server no
    /// longer has the circuit, so Blazor resumes it from the persisted state: the counter renders in a new circuit.
    /// </summary>
    public static async Task DisconnectAndResumeAsync(this IPage page, ServerLog serverLog)
    {
        var previousRender = await page.PersistentCounterRender().TextContentAsync();
        await serverLog.ClearAsync();

        await using (var disconnection = await page.DisconnectCircuitAsync())
        {
            await Expect(page.GetReconnectionUI()).ToBeVisibleAsync();
            await serverLog.WaitForEventAsync("DisposeStarted");
            await disconnection.ReconnectAsync();
        }

        await Expect(page.GetReconnectionUI()).ToBeHiddenAsync();
        await Expect(page.PersistentCounterRender()).Not.ToHaveTextAsync(previousRender!);
    }

    /// <summary>
    /// Clicks a button that pauses the circuit, and waits until the pause has finished and the reconnection UI shows the
    /// paused state, in which it offers to resume but not to retry.
    /// </summary>
    /// <returns>The resume button.</returns>
    public static async Task<ILocator> PauseAsync(this IPage page, BrowserConsole console, string pauseButton)
    {
        await console.ClearAsync();
        await page.Locator(pauseButton).ClickAsync();

        var reconnectionUI = page.GetReconnectionUI();
        await Expect(reconnectionUI).ToBeVisibleAsync();
        await console.WaitForMessageAsync(message =>
            message.Level is BrowserConsoleLevel.Info && message.Text.Contains("Connection disconnected.", StringComparison.Ordinal));

        // Both UIs have a retry button and a resume button, in that order.
        var buttons = reconnectionUI.Locator("button");
        await Expect(buttons).ToHaveCountAsync(2);
        await Expect(buttons.Nth(0)).ToBeHiddenAsync();
        await Expect(buttons.Nth(1)).ToBeVisibleAsync();
        return buttons.Nth(1);
    }

    /// <summary>
    /// Clicks the reconnection UI's resume button, and waits until the counter renders in the resumed circuit.
    /// </summary>
    public static async Task ResumeAsync(this IPage page, ILocator resumeButton, string previousRender)
    {
        await resumeButton.ClickAsync();
        await Expect(page.GetReconnectionUI()).ToBeHiddenAsync();
        await Expect(page.PersistentCounterRender()).Not.ToHaveTextAsync(previousRender);
    }

    /// <summary>Pauses the circuit with a button, and resumes it from the reconnection UI.</summary>
    public static async Task PauseAndResumeAsync(this IPage page, BrowserConsole console, string pauseButton = "#pause-circuit")
    {
        var previousRender = await page.PersistentCounterRender().TextContentAsync();
        var resumeButton = await page.PauseAsync(console, pauseButton);
        await page.ResumeAsync(resumeButton, previousRender!);
    }
}
