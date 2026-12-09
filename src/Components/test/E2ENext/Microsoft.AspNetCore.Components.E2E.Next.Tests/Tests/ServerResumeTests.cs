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
/// The server doesn't keep disconnected circuits, so a circuit that loses its connection resumes from the state that
/// the server persisted. The counter's persisted state survives; the non-persisted counter skips the last snapshot.
/// The Selenium suite had a subclass for each reconnection UI and one with HybridCache; they are data rows here.
/// </summary>
[UITest]
[RequiresCircuit]
// The resume steps wait for the end of the pause through the console, and for the circuit's eviction through the server log
// (see CircuitResumeExtensions).
[BlazorStartOption("circuit.logLevel", 2)]
[ServerLogLevel(CircuitResumeExtensions.CircuitHostCategory, LogLevel.Debug)]
[RequiresPrerendering]
[AppConfiguration("CircuitOptions:DisconnectedCircuitMaxRetained", "0")]
[AppConfiguration("CircuitOptions:DetailedErrors", "true")]
public partial class ServerResumeTests : ScenarioTest
{
    private ILocator PersistentCount => Page.Locator("#persistent-counter-count");

    private ILocator NonPersistedCount => Page.Locator("#non-persisted-counter");

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    // The Selenium suite's HybridCacheServerResumeTests: the server persists circuits in HybridCache.
    [DataRow(false, true)]
    [HybridCacheStore(FromParameter = "useHybridCache")]
    public async Task CanResumeCircuitAfterDisconnection(bool useCustomReconnectionUI, bool useHybridCache)
    {
        await NavigateToScenarioAsync(CircuitResumeExtensions.DisconnectionScenario(useCustomReconnectionUI));
        await Expect(NonPersistedCount).ToHaveTextAsync("5");
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Page.Locator("#increment-non-persisted-counter").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("1");
        await Expect(NonPersistedCount).ToHaveTextAsync("6");

        await Page.DisconnectAndResumeAsync(ServerLog);
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("2");
        await Expect(NonPersistedCount).ToHaveTextAsync("0");
        await Page.Locator("#increment-non-persisted-counter").ClickAsync();
        await Expect(NonPersistedCount).ToHaveTextAsync("1");

        await Page.DisconnectAndResumeAsync(ServerLog);
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("3");
        await Expect(NonPersistedCount).ToHaveTextAsync("0");
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    // The Selenium suite's HybridCacheServerResumeTests: the server persists circuits in HybridCache.
    [DataRow(false, true)]
    [HybridCacheStore(FromParameter = "useHybridCache")]
    public async Task CanResumeCircuitFromJavaScript(bool useCustomReconnectionUI, bool useHybridCache)
    {
        await NavigateToScenarioAsync(CircuitResumeExtensions.DisconnectionScenario(useCustomReconnectionUI));
        await Expect(NonPersistedCount).ToHaveTextAsync("5");
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Page.Locator("#increment-non-persisted-counter").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("1");
        await Expect(NonPersistedCount).ToHaveTextAsync("6");

        await Page.PauseAndResumeAsync(BrowserConsole);
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("2");
        await Expect(NonPersistedCount).ToHaveTextAsync("0");
        await Page.Locator("#increment-non-persisted-counter").ClickAsync();
        await Expect(NonPersistedCount).ToHaveTextAsync("1");

        await Page.PauseAndResumeAsync(BrowserConsole);
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("3");
        await Expect(NonPersistedCount).ToHaveTextAsync("0");
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    // The Selenium suite's HybridCacheServerResumeTests: the server persists circuits in HybridCache.
    [DataRow(false, true)]
    [HybridCacheStore(FromParameter = "useHybridCache")]
    public async Task CanResumeUngracefullyPauseGracefullyPauseUngracefullyAgain(bool useCustomReconnectionUI, bool useHybridCache)
    {
        await NavigateToScenarioAsync(CircuitResumeExtensions.DisconnectionScenario(useCustomReconnectionUI));
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("1");

        await Page.DisconnectAndResumeAsync(ServerLog);
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("2");

        await Page.PauseAndResumeAsync(BrowserConsole);
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("3");

        await Page.DisconnectAndResumeAsync(ServerLog);
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("4");
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    // The Selenium suite's HybridCacheServerResumeTests: the server persists circuits in HybridCache.
    [DataRow(false, true)]
    [HybridCacheStore(FromParameter = "useHybridCache")]
    public async Task CanPauseGracefullyUngracefulPauseGracefullyPauseAgain(bool useCustomReconnectionUI, bool useHybridCache)
    {
        await NavigateToScenarioAsync(CircuitResumeExtensions.DisconnectionScenario(useCustomReconnectionUI));
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("1");

        await Page.PauseAndResumeAsync(BrowserConsole);
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("2");

        await Page.DisconnectAndResumeAsync(ServerLog);
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("3");

        await Page.PauseAndResumeAsync(BrowserConsole);
        await Page.Locator("#increment-persistent-counter-count").ClickAsync();
        await Expect(PersistentCount).ToHaveTextAsync("4");
    }
}
