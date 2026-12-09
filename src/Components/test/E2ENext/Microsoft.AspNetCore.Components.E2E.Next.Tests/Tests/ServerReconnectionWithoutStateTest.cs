// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// The server neither keeps disconnected circuits nor persists their state, so a circuit that loses its connection
/// can't come back: the page reloads. A pause from the client still works, because the client holds the state.
/// </summary>
[UITest]
[RequiresCircuit]
// The resume steps wait for the end of the pause through the console, and for the circuit's eviction through the server log
// (see CircuitResumeExtensions).
[BlazorStartOption("circuit.logLevel", 2)]
[ServerLogLevel(CircuitResumeExtensions.CircuitHostCategory, LogLevel.Debug)]
[RequiresPrerendering]
[AppConfiguration("CircuitOptions:DisconnectedCircuitMaxRetained", "0")]
[AppConfiguration("CircuitOptions:PersistedCircuitInMemoryMaxRetained", "0")]
[AppConfiguration("CircuitOptions:DetailedErrors", "true")]
public partial class ServerReconnectionWithoutStateTest : ScenarioTest
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ReloadsPage_AfterDisconnection_WithoutServerState(bool useCustomReconnectionUI)
    {
        await NavigateToScenarioAsync(CircuitResumeExtensions.DisconnectionScenario(useCustomReconnectionUI));
        var nonPersistedCount = Page.Locator("#non-persisted-counter");
        await Expect(nonPersistedCount).ToHaveTextAsync("5");
        await Page.Locator("#increment-non-persisted-counter").ClickAsync();
        await Expect(nonPersistedCount).ToHaveTextAsync("6");

        var disconnection = await Page.DisconnectCircuitAsync();
        await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();

        // The server rejects the reconnection and has nothing to resume, so the page reloads.
        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(async () => await disconnection.DisposeAsync());
        Assert.AreEqual(BlazorNavigationKind.FullPageLoad, navigation.Kind);
        await Expect(nonPersistedCount).ToHaveTextAsync("5");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CanResume_AfterClientPause_WithoutServerState(bool useCustomReconnectionUI)
    {
        await NavigateToScenarioAsync(CircuitResumeExtensions.DisconnectionScenario(useCustomReconnectionUI));
        var persistentCount = Page.Locator("#persistent-counter-count");
        var nonPersistedCount = Page.Locator("#non-persisted-counter");
        await Expect(nonPersistedCount).ToHaveTextAsync("5");
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Page.Locator("#increment-non-persisted-counter").ClickAsync();
        await Expect(persistentCount).ToHaveTextAsync("1");
        await Expect(nonPersistedCount).ToHaveTextAsync("6");

        await Page.PauseAndResumeAsync(BrowserConsole);
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(persistentCount).ToHaveTextAsync("2");
        await Expect(nonPersistedCount).ToHaveTextAsync("0");
        await Page.Locator("#increment-non-persisted-counter").ClickAsync();
        await Expect(nonPersistedCount).ToHaveTextAsync("1");

        await Page.PauseAndResumeAsync(BrowserConsole);
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(persistentCount).ToHaveTextAsync("3");
        await Expect(nonPersistedCount).ToHaveTextAsync("0");
    }
}
