// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Microsoft.Playwright.Assertions;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Steps of the circuit resume scenarios (circuit/disconnection and circuit/server-pause), with Blazor's reconnection UI
/// or the app's (custom-reconnect-ui).
/// </summary>
/// <remarks>
/// <para>
/// Blazor shows the paused UI when a pause starts, but a resume works only once the pause has finished in the page and
/// on the server. Before that, the resume fails and the UI reloads the page, which the resume steps report (see
/// <see cref="BlazorReadinessExtensions.RunAndWaitForCircuitResumeAsync(IPage, Func{Task}, TimeSpan?)"/>).
/// </para>
/// <para>
/// In the page, a pause that the test starts with <see cref="BlazorCircuitExtensions.PauseCircuitAsync(IPage, TimeSpan?)"/>
/// has finished when the method returns. A pause that a button, the server, or auto-pause starts has finished when the
/// page closes the connection, and SignalR logs "Connection disconnected." at the Information level, so the tests that
/// use them set <c>circuit.logLevel</c> to 2.
/// </para>
/// <para>
/// The server persists the circuit's state after the pause, or in the background when it evicts a disconnected circuit,
/// and disposes the circuit then. The steps wait for the circuit's <c>DisposeStarted</c> event, so the tests log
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
    /// longer has the circuit, so Blazor resumes it from the persisted state, and the counter renders in a new circuit.
    /// </summary>
    public static async Task DisconnectAndResumeAsync(this IPage page, ServerLog serverLog)
    {
        var previousRender = await page.PersistentCounterRender().TextContentAsync();

        CircuitDisconnection disconnection = null!;
        await serverLog.RunAndWaitForEventAsync(async () => disconnection = await page.DisconnectCircuitAsync(), "DisposeStarted");
        await using (disconnection)
        {
            await Expect(page.GetReconnectionUI()).ToBeVisibleAsync();

            // The server no longer has the circuit, so Blazor resumes it when the page reconnects.
            await page.RunAndWaitForCircuitResumeAsync(async () => await disconnection.DisposeAsync());
        }

        await Expect(page.GetReconnectionUI()).ToBeHiddenAsync();
        await Expect(page.PersistentCounterRender()).Not.ToHaveTextAsync(previousRender!);
    }

    /// <summary>
    /// Pauses the circuit with <c>Blazor.pauseCircuit()</c>, as the Selenium tests did from a script, and waits until the
    /// pause has finished in the page and on the server, and the reconnection UI shows the paused state.
    /// </summary>
    /// <returns>The reconnection UI's resume button.</returns>
    public static async Task<ILocator> PauseAsync(this IPage page, ServerLog serverLog)
    {
        var paused = false;
        await serverLog.RunAndWaitForEventAsync(async () => paused = await page.PauseCircuitAsync(), "DisposeStarted");
        Assert.IsTrue(paused, "Blazor didn't pause the circuit.");
        return await GetResumeButtonAsync(page);
    }

    /// <summary>
    /// Clicks a button that pauses the circuit, and waits until the pause has finished in the page and on the server, and
    /// the reconnection UI shows the paused state.
    /// </summary>
    /// <returns>The reconnection UI's resume button.</returns>
    public static async Task<ILocator> PauseAsync(this IPage page, BrowserConsole console, ServerLog serverLog, string pauseButton)
    {
        await RunAndWaitForPauseAsync(console, serverLog, () => page.Locator(pauseButton).ClickAsync());
        return await GetResumeButtonAsync(page);
    }

    /// <summary>
    /// Runs an action that makes the app or the server pause the circuit, such as hiding the page with auto-pause, and
    /// waits until the pause has finished in the page and on the server.
    /// </summary>
    public static async Task RunAndWaitForPauseAsync(BrowserConsole console, ServerLog serverLog, Func<Task> action)
    {
        await serverLog.RunAndWaitForEventAsync(
            () => console.RunAndWaitForMessageAsync(
                action,
                message => message.Level is BrowserConsoleLevel.Info && message.Text.Contains("Connection disconnected.", StringComparison.Ordinal)),
            "DisposeStarted");
    }

    /// <summary>
    /// Clicks the reconnection UI's resume button, and waits until Blazor has resumed the circuit and the counter renders
    /// in it.
    /// </summary>
    public static async Task ResumeAsync(this IPage page, ILocator resumeButton, string previousRender)
    {
        await page.RunAndWaitForCircuitResumeAsync(() => resumeButton.ClickAsync());
        await Expect(page.GetReconnectionUI()).ToBeHiddenAsync();
        await Expect(page.PersistentCounterRender()).Not.ToHaveTextAsync(previousRender);
    }

    /// <summary>Pauses the circuit with <c>Blazor.pauseCircuit()</c>, and resumes it from the reconnection UI.</summary>
    public static async Task PauseAndResumeAsync(this IPage page, ServerLog serverLog)
    {
        var previousRender = await page.PersistentCounterRender().TextContentAsync();
        var resumeButton = await page.PauseAsync(serverLog);
        await page.ResumeAsync(resumeButton, previousRender!);
    }

    /// <summary>Pauses the circuit with a button, and resumes it from the reconnection UI.</summary>
    public static async Task PauseAndResumeAsync(this IPage page, BrowserConsole console, ServerLog serverLog, string pauseButton)
    {
        var previousRender = await page.PersistentCounterRender().TextContentAsync();
        var resumeButton = await page.PauseAsync(console, serverLog, pauseButton);
        await page.ResumeAsync(resumeButton, previousRender!);
    }

    // The paused UI offers to resume but not to retry. Both UIs have a retry button and a resume button, in that order.
    private static async Task<ILocator> GetResumeButtonAsync(IPage page)
    {
        var reconnectionUI = page.GetReconnectionUI();
        await Expect(reconnectionUI).ToBeVisibleAsync();

        var buttons = reconnectionUI.Locator("button");
        await Expect(buttons).ToHaveCountAsync(2);
        await Expect(buttons.Nth(0)).ToBeHiddenAsync();
        await Expect(buttons.Nth(1)).ToBeVisibleAsync();
        return buttons.Nth(1);
    }
}