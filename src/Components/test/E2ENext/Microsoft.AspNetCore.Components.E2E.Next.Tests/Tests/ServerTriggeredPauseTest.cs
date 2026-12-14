// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// The server pauses a circuit (<c>Circuit.RequestCircuitPauseAsync</c>): the client persists the state, shows the
/// paused UI, and resumes in a new circuit when the user asks. The scenario's buttons start the steps that must happen
/// in one JavaScript turn, which the Selenium tests ran with injected scripts (and <c>DotNet.invokeMethodAsync</c>).
/// </summary>
[TestClass]
[RequiresCircuit]
// The pause steps wait for the end of the pause in the page through the console, and on the server through the server log
// (see CircuitResumeExtensions).
[BlazorStartOption("circuit.logLevel", 2)]
[ServerLogLevel(CircuitResumeExtensions.CircuitHostCategory, LogLevel.Debug)]
[AppConfiguration("CircuitOptions:DisconnectedCircuitMaxRetained", "0")]
[AppConfiguration("CircuitOptions:DetailedErrors", "true")]
[DependsOnConfiguration(ConfigurationDimensions.Interactivity | ConfigurationDimensions.AutoRenderMode)]
public partial class ServerTriggeredPauseTest : ScenarioTest
{
    private ILocator PersistentCount => Page.Locator("#persistent-counter-count");

    private async Task NavigateToServerPauseAsync(string query = "")
    {
        await NavigateToScenarioAsync("circuit/server-pause" + query);
        await Expect(Page.Locator("#pause-from-server[data-ready]")).ToBeAttachedAsync();
    }

    [TestMethod]
    public async Task ServerPause_StateRestoredAfterResume()
    {
        await NavigateToServerPauseAsync();
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("1");

        // The helper checks that the counter renders in a new circuit.
        await Page.PauseAndResumeAsync(BrowserConsole, ServerLog, "#pause-from-server");

        await Expect(PersistentCount).ToHaveTextAsync("1");
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("2");
    }

    [TestMethod]
    public async Task PauseDuringRender_StateMutationPreservedAfterResume()
    {
        await NavigateToServerPauseAsync();
        var inlineCount = Page.Locator("#inline-count");
        await Expect(inlineCount).ToHaveTextAsync("0");

        await Page.PauseAndResumeAsync(BrowserConsole, ServerLog, "#increment-and-pause");
        await Expect(inlineCount).ToHaveTextAsync("1");

        await Page.PauseAndResumeAsync(BrowserConsole, ServerLog, "#increment-and-pause");
        await Expect(inlineCount).ToHaveTextAsync("2");
    }

    [TestMethod]
    public async Task ConcurrentClientAndServerPause_ClientPauseWins()
    {
        await NavigateToServerPauseAsync();
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("1");

        await Page.PauseAndResumeAsync(BrowserConsole, ServerLog, "#pause-from-client-and-server");

        await Expect(PersistentCount).ToHaveTextAsync("1");
    }

    [TestMethod]
    public async Task EventDispatchDuringPause_EventProcessedBeforePause()
    {
        await NavigateToServerPauseAsync();
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("1");

        await Page.PauseAndResumeAsync(BrowserConsole, ServerLog, "#click-then-pause");

        await Expect(PersistentCount).ToHaveTextAsync("2");
    }

    [TestMethod]
    public async Task ResumeWhilePausing_ResumeRejectedThenSucceedsAfterPause()
    {
        await NavigateToServerPauseAsync();
        await Page.PauseAsync(BrowserConsole, ServerLog, "#pause-from-server");

        // The Selenium test's name says that the resume is rejected during the pause and succeeds after it. But
        // Blazor.resumeCircuit() returns false during a pause, so like the Selenium test (which was slow enough), this
        // resumes after the pause.
        await Page.Locator("#resume-from-js").DispatchEventAsync("click");

        await Expect(Page.Locator("html[data-server-pause-result='true']")).ToBeAttachedAsync();
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
    }

    [TestMethod]
    public async Task MultipleEventsBeforePause_CircuitPausesCleanly()
    {
        await NavigateToServerPauseAsync();

        await Page.PauseAndResumeAsync(BrowserConsole, ServerLog, "#click-3-then-pause");

        await Expect(PersistentCount).ToHaveTextAsync("3");
    }

    [TestMethod]
    public async Task NewCircuitConnectsDuringDrain()
    {
        await NavigateToServerPauseAsync();

        await Page.PauseAndResumeAsync(BrowserConsole, ServerLog, "#pause-from-server");

        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("2");
    }

    [TestMethod]
    public async Task MultiplePauseRequests_CircuitPausesAndResumesCleanly()
    {
        await NavigateToServerPauseAsync();
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("1");

        await Page.PauseAndResumeAsync(BrowserConsole, ServerLog, "#pause-twice-from-server");

        await Expect(PersistentCount).ToHaveTextAsync("1");
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("2");
    }

    [TestMethod]
    public async Task PauseDuringResume_PauseRejectedByClient()
    {
        await NavigateToServerPauseAsync();
        await Page.PauseAsync(BrowserConsole, ServerLog, "#pause-from-server");

        await Page.Locator("#pause-during-resume").DispatchEventAsync("click");

        await Expect(Page.Locator("html[data-server-pause-result='pause false']")).ToBeAttachedAsync();
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
    }

    [TestMethod]
    public async Task PauseAfterRender_StateIncludesPriorMutations()
    {
        await NavigateToServerPauseAsync();
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("1");
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("2");

        await Page.PauseAndResumeAsync(BrowserConsole, ServerLog, "#pause-from-server");

        await Expect(PersistentCount).ToHaveTextAsync("2");
    }

    [TestMethod]
    public async Task PausedUI_ShowsResumeButtonNotRetry()
    {
        await NavigateToServerPauseAsync();
        var previousRender = await Page.PersistentCounterRender().TextContentAsync();
        // The helper checks that the retry button is hidden and the resume button visible.
        var resumeButton = await Page.PauseAsync(BrowserConsole, ServerLog, "#pause-from-server");

        await Page.ResumeAsync(resumeButton, previousRender!);
    }

    [TestMethod]
    public async Task CustomReconnectUI_HandlesServerPause()
    {
        await NavigateToServerPauseAsync("?custom-reconnect-ui");
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("1");

        var resumeButton = await Page.PauseAsync(BrowserConsole, ServerLog, "#pause-from-server");
        await Expect(Page.Locator("#components-reconnect-modal")).ToHaveAttributeAsync("open", "");
        await Expect(resumeButton).ToHaveIdAsync("components-resume-button");
        await Page.RunAndWaitForCircuitResumeAsync(() => resumeButton.ClickAsync());

        await Expect(Page.Locator("#components-reconnect-modal")).Not.ToHaveAttributeAsync("open", new System.Text.RegularExpressions.Regex(".*"));
        await Expect(PersistentCount).ToHaveTextAsync("1");
    }
}
