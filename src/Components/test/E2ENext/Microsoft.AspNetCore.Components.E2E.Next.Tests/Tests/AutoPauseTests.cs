// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// Auto-pause (Microsoft.AspNetCore.Components.Server.AutoPause) pauses the circuit when the tab has been hidden for a
/// while (200 ms here), and resumes it when the tab is visible again. The page's visibility is emulated (see
/// <see cref="PageVisibilityExtensions.SetVisibilityStateAsync"/>).
/// </summary>
[TestClass]
[RequiresCircuit]
[AppConfiguration("CircuitOptions:DisconnectedCircuitMaxRetained", "0")]
// The steps wait for the end of the pause in the page through the console, and on the server through the server log (see
// CircuitResumeExtensions).
[BlazorStartOption("circuit.logLevel", 2)]
[ServerLogLevel(CircuitResumeExtensions.CircuitHostCategory, LogLevel.Debug)]
[DependsOnConfiguration(ConfigurationDimensions.Interactivity | ConfigurationDimensions.AutoRenderMode)]
public partial class AutoPauseTests : ScenarioTest
{
    private const string Scenario = "circuit/disconnection?auto-pause-delay-ms=200";

    private ILocator PersistentCount => Page.Locator("#persistent-counter-count");

    [TestMethod]
    public async Task HiddenTab_PausesCircuit_AndResumesOnVisible()
    {
        await NavigateToScenarioAsync(Scenario);
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("1");

        await HideAndResumeOnVisibleAsync();

        // The app's pausing handler ran before the pause.
        Assert.AreEqual(1, await Page.EvaluateAsync<int>("window.autoPauseEvents.length"));
        await Expect(PersistentCount).ToHaveTextAsync("1");
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("2");
    }

    [TestMethod]
    public async Task AutoPause_StillWorks_AfterAPauseResumeCycle()
    {
        await NavigateToScenarioAsync(Scenario);

        await HideAndResumeOnVisibleAsync();
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("1");

        await HideAndResumeOnVisibleAsync();
        await Expect(PersistentCount).ToHaveTextAsync("1");
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("2");
    }

    [TestMethod]
    public async Task HiddenTab_BecomesVisibleBeforeDelay_DoesNotPause()
    {
        // Fake timers, so that the test runs the page's time past the delay instead of waiting for it.
        await Page.Clock.InstallAsync();
        await NavigateToScenarioAsync(Scenario);
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("1");

        await Page.Clock.PauseAtAsync(DateTimeOffset.FromUnixTimeMilliseconds(await Page.EvaluateAsync<long>("Date.now()") + 100).UtcDateTime);
        await Page.SetVisibilityStateAsync(PageVisibilityState.Hidden);
        await Page.SetVisibilityStateAsync(PageVisibilityState.Visible);

        // If the second visibilitychange didn't cancel the pause, its timer fires now.
        await Page.Clock.RunForAsync(1000);
        await Page.Clock.ResumeAsync();

        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("2");
        Assert.AreEqual(0, await Page.EvaluateAsync<int>("window.autoPauseEvents.length"));
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
    }

    private async Task HideAndResumeOnVisibleAsync()
    {
        var previousRender = await Page.PersistentCounterRender().TextContentAsync();

        await CircuitResumeExtensions.RunAndWaitForPauseAsync(BrowserConsole, ServerLog, () => Page.SetVisibilityStateAsync(PageVisibilityState.Hidden));
        await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();

        await Page.RunAndWaitForCircuitResumeAsync(() => Page.SetVisibilityStateAsync(PageVisibilityState.Visible));
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
        await Expect(Page.PersistentCounterRender()).Not.ToHaveTextAsync(previousRender!);
    }
}

/// <summary>
/// Auto-pause starts with the circuit when an enhanced navigation from a static page adds the first Server component,
/// whether the auto-pause configuration comes with the navigation's response or was already on the static page (the
/// legacy BlazorWebJsInitializersTest.ServerInitializerActivatedAfterEnhancedNavigationFromStaticPage).
/// </summary>
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
[AppConfiguration("CircuitOptions:DisconnectedCircuitMaxRetained", "0")]
[BlazorStartOption("circuit.logLevel", 2)]
[ServerLogLevel(CircuitResumeExtensions.CircuitHostCategory, LogLevel.Debug)]
public partial class AutoPauseEnhancedNavigationTests : ScenarioTest
{
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public async Task AutoPause_StartsWhenInteractiveServerStartsAfterEnhancedNavigation(bool streaming, bool configuredOnLandingPage)
    {
        await Page.GotoAndWaitForBlazorReadyAsync(configuredOnLandingPage ? "auto-pause/landing?auto-pause-delay-ms=200" : "auto-pause/landing");
        await Expect(Page.Locator("#execution-mode")).ToHaveTextAsync("static");

        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(
            () => Page.Locator(streaming ? "#navigate-to-streaming-auto-pause" : "#navigate-to-auto-pause").ClickAsync());
        Assert.AreEqual(BlazorNavigationKind.Enhanced, navigation.Kind);

        var persistentCount = Page.Locator("#persistent-counter-count");
        var nonPersistedCount = Page.Locator("#non-persisted-counter");
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(persistentCount).ToHaveTextAsync("1");
        await Page.Locator("#increment-non-persisted-counter").ClickAsync();
        await Expect(nonPersistedCount).ToHaveTextAsync("6");

        var previousRender = await Page.PersistentCounterRender().TextContentAsync();
        await CircuitResumeExtensions.RunAndWaitForPauseAsync(BrowserConsole, ServerLog, () => Page.SetVisibilityStateAsync(PageVisibilityState.Hidden));
        await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();

        await Page.RunAndWaitForCircuitResumeAsync(() => Page.SetVisibilityStateAsync(PageVisibilityState.Visible));
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
        await Expect(Page.PersistentCounterRender()).Not.ToHaveTextAsync(previousRender!);

        await Expect(persistentCount).ToHaveTextAsync("1");
        await Expect(nonPersistedCount).ToHaveTextAsync("0");
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(persistentCount).ToHaveTextAsync("2");
    }
}
