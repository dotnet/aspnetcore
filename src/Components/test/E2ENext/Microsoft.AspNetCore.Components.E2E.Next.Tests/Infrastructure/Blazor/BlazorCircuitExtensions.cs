// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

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
    /// <param name="timeout">How long to wait for Blazor to try to reconnect. The default is 15 seconds.</param>
    /// <returns>The disconnection.</returns>
    /// <exception cref="TimeoutException">Blazor didn't try to reconnect in time.</exception>
    /// <exception cref="InvalidOperationException">The page hasn't started a circuit.</exception>
    public static Task<CircuitDisconnection> DisconnectCircuitAsync(this IPage page, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(page);

        return CircuitDisconnection.CreateAsync(page, timeout);
    }

    /// <summary>
    /// Pauses the page's circuit with Blazor's <c>Blazor.pauseCircuit()</c>, and waits until Blazor has paused it in the
    /// page.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Blazor shows its reconnection UI in the paused state as soon as a pause starts, but refuses to resume the circuit
    /// until the server has started pausing it and the page has closed the circuit's connection. This method returns
    /// after that.
    /// </para>
    /// <para>
    /// The server then persists the circuit's state, and resuming the circuit restores it. A resume before the server
    /// has finished fails. Blazor doesn't tell the page when that happens, but the server logs the circuit's
    /// <c>DisposeStarted</c> event at the <c>Debug</c> level for category
    /// <c>Microsoft.AspNetCore.Components.Server.Circuits.CircuitHost</c> after it, which a test can wait for with
    /// <see cref="ServerLog"/>. Then resume the circuit with <see cref="ResumeCircuitAsync(IPage, TimeSpan?)"/>, or with
    /// an action of the page, such as the resume button of the reconnection UI, through
    /// <see cref="RunAndWaitForCircuitResumeAsync(IPage, Func{Task}, TimeSpan?)"/>.
    /// </para>
    /// <para>
    /// The method doesn't apply to a pause that something else starts, such as the page, the server, or the browser
    /// hiding the tab.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var paused = false;
    /// await ServerLog.RunAndWaitForEventAsync(async () => paused = await Page.PauseCircuitAsync(), "DisposeStarted");
    /// Assert.IsTrue(paused);
    ///
    /// Assert.IsTrue(await Page.ResumeCircuitAsync());
    /// await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
    /// </code>
    /// </example>
    /// <param name="page">A page with an active circuit, which renders Server components interactively.</param>
    /// <param name="timeout">How long to wait for the pause. The default is 15 seconds.</param>
    /// <returns>
    /// Whether the circuit paused, as Blazor reports it. Blazor doesn't pause a circuit whose connection is already
    /// closed, or that the server refuses to pause.
    /// </returns>
    /// <exception cref="TimeoutException">The pause didn't finish in time.</exception>
    /// <exception cref="InvalidOperationException">The page hasn't started a circuit.</exception>
    public static Task<bool> PauseCircuitAsync(this IPage page, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(page);

        return CallCircuitFunctionAsync(page, "pauseCircuit", "pause the circuit", timeout);
    }

    /// <summary>
    /// Resumes the page's paused circuit with Blazor's <c>Blazor.resumeCircuit()</c>, and waits until the page is ready
    /// for interaction again (see <see cref="BlazorReadinessExtensions.WaitForBlazorReadyAsync(IPage, TimeSpan?)"/>).
    /// </summary>
    /// <remarks>
    /// The server starts a new circuit from the state that it persisted when the circuit paused, and the components
    /// render in it after the method returns, so assert on what they render.
    /// </remarks>
    /// <param name="page">
    /// A page whose circuit has paused, for example with <see cref="PauseCircuitAsync(IPage, TimeSpan?)"/>.
    /// </param>
    /// <param name="timeout">How long to wait for the resume, and then for the page. The default is 15 seconds each.</param>
    /// <returns>
    /// Whether the circuit resumed, as Blazor reports it. Blazor doesn't resume a circuit that hasn't paused, that is
    /// still pausing, or whose persisted state the server no longer has.
    /// </returns>
    /// <exception cref="TimeoutException">The resume, or the page, didn't finish in time.</exception>
    /// <exception cref="InvalidOperationException">The page hasn't started a circuit.</exception>
    public static async Task<bool> ResumeCircuitAsync(this IPage page, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(page);

        var resumed = await CallCircuitFunctionAsync(page, "resumeCircuit", "resume the circuit", timeout).ConfigureAwait(false);
        if (resumed)
        {
            await page.WaitForBlazorReadyAsync(timeout).ConfigureAwait(false);
        }

        return resumed;
    }

    /// <summary>
    /// Runs <paramref name="action"/>, and waits until Blazor has resumed the page's paused circuit and the page is ready
    /// for interaction again (see <see cref="BlazorReadinessExtensions.WaitForBlazorReadyAsync(IPage, TimeSpan?)"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Use it for an action that makes Blazor resume the circuit, such as clicking the resume button of the reconnection
    /// UI, or showing a page that auto-pause paused. To resume the circuit from the test, use
    /// <see cref="ResumeCircuitAsync(IPage, TimeSpan?)"/>.
    /// </para>
    /// <para>
    /// The method observes <c>Blazor.resumeCircuit()</c>, through which Blazor's reconnection UI, auto-pause, and apps
    /// resume a circuit. It fails as soon as Blazor reports that it didn't resume the circuit, or the page starts to load
    /// again, which the reconnection UI does then. Checks of the page can't tell those from a resumed circuit, because
    /// the reconnection UI disappears and the components render again either way.
    /// </para>
    /// <para>
    /// The server starts a new circuit from the state that it persisted when the circuit paused, and the components
    /// render in it after the method returns, so assert on what they render.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// await Page.RunAndWaitForCircuitResumeAsync(() => Page.GetReconnectionUI().GetByRole(AriaRole.Button, new() { Name = "Resume" }).ClickAsync());
    /// await Expect(Page.GetByText("Current count: 1")).ToBeVisibleAsync();
    /// </code>
    /// </example>
    /// <param name="page">A page whose circuit has paused.</param>
    /// <param name="action">The action that makes Blazor resume the circuit.</param>
    /// <param name="timeout">How long to wait after the action. The default is 15 seconds.</param>
    /// <exception cref="TimeoutException">
    /// Blazor didn't resume the circuit in time, or the page wasn't ready. The message lists what Blazor still had to do.
    /// </exception>
    /// <exception cref="InvalidOperationException">Blazor didn't resume the circuit, or the page loaded again.</exception>
    public static Task RunAndWaitForCircuitResumeAsync(this IPage page, Func<Task> action, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(action);

        return BlazorReadinessExtensions.RunAndWaitForCircuitResumeCoreAsync(page, action, timeout);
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

    // Calls one of Blazor's functions for the circuit, which Blazor defines once the page has started a circuit.
    private static async Task<bool> CallCircuitFunctionAsync(IPage page, string functionName, string description, TimeSpan? timeout)
    {
        var actualTimeout = timeout ?? WaitTimeouts.Default;
        var result = await page.EvaluateAsync<string>(
            """
            async ([functionName, timeoutMs]) => {
              const circuitFunction = window.Blazor?.[functionName];
              if (typeof circuitFunction !== 'function') {
                return 'noCircuit';
              }

              let timer;
              const timedOut = new Promise(resolve => timer = setTimeout(() => resolve('timeout'), timeoutMs));
              try {
                return await Promise.race([circuitFunction().then(succeeded => String(succeeded)), timedOut]);
              } finally {
                clearTimeout(timer);
              }
            }
            """,
            new object[] { functionName, Math.Max(0, Math.Floor(actualTimeout.TotalMilliseconds)) }).ConfigureAwait(false);

        return result switch
        {
            "true" => true,
            "false" => false,
            "noCircuit" => throw new InvalidOperationException(
                $"The page hasn't started a circuit, so Blazor can't {description}. Use a page that renders Server components interactively."),
            _ => throw new TimeoutException(
                $"Blazor didn't {description} within {actualTimeout.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)} seconds."),
        };
    }

    private const string DefaultReconnectionDialogId = "components-reconnect-modal";
}