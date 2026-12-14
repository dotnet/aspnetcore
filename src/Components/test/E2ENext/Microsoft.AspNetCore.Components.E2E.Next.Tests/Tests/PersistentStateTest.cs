// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The Server and WebAssembly variants of legacy InteractivityTest's state persistence tests. The Auto variants are in
// AutoRenderModePersistentStateTest. Components with their own render modes on statically rendered pages.
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
public partial class PersistentStateTest : ScenarioTest
{
    [TestMethod]
    [DataRow("server", "Server")]
    [DataRow("wasm", "WebAssembly")]
    public async Task CanPersistPrerenderedState(string mode, string renderer)
    {
        // Legacy CanPersistPrerenderedState_Server and _WebAssembly.
        await NavigateToScenarioAsync($"mixed-render-modes/persist-state?{mode}=true");

        await Expect(Page.Locator($"#{mode}")).ToHaveTextAsync("restored");
        await Expect(Page.Locator($"#render-mode-{mode}")).ToHaveTextAsync(renderer);
    }

    [TestMethod]
    [DataRow("server", "Server")]
    [DataRow("wasm", "WebAssembly")]
    public async Task CanPersistPrerenderedStateDeclaratively(string mode, string renderer)
    {
        // Legacy CanPersistPrerenderedStateDeclaratively_Server and _WebAssembly.
        await NavigateToScenarioAsync($"mixed-render-modes/persist-state?{mode}=true&declarative=true");

        await Expect(Page.Locator($"#{mode}")).ToHaveTextAsync("restored");
        await Expect(Page.Locator($"#custom-{mode}")).ToHaveTextAsync("42");
        await Expect(Page.Locator($"#render-mode-{mode}")).ToHaveTextAsync(renderer);
        await Expect(Page.Locator($"#prerendering-disabled-{mode}")).ToHaveTextAsync("prerender-disabled-not-restored");
    }

    [TestMethod]
    [DataRow("server", "Server", "Server state", "Auto state", "not restored")]
    [DataRow("wasm", "WebAssembly", "not restored", "Auto state", "WebAssembly state")]
    public async Task CanPersistPrerenderedState_ServicesState(
        string mode,
        string renderer,
        string expectedServerState,
        string expectedAutoState,
        string expectedWebAssemblyState)
    {
        // Legacy CanPersistPrerenderedState_ServicesState_PersistsOnServer ("server" row) and _PersistsOnWasm ("wasm" row).
        await NavigateToScenarioAsync($"mixed-render-modes/persist-services-state?mode={mode}");

        await Expect(Page.Locator("#render-mode")).ToHaveTextAsync(renderer);
        await Expect(Page.Locator("#server-state")).ToHaveTextAsync(expectedServerState);
        await Expect(Page.Locator("#auto-state")).ToHaveTextAsync(expectedAutoState);
        await Expect(Page.Locator("#wasm-state")).ToHaveTextAsync(expectedWebAssemblyState);
        await Expect(Page.Locator("#filtered-server-state")).ToHaveTextAsync("not restored");
        await Expect(Page.Locator("#filtered-auto-state")).ToHaveTextAsync("not restored");
        await Expect(Page.Locator("#filtered-wasm-state")).ToHaveTextAsync("not restored");
    }

    [TestMethod]
    public async Task CanPersistState_AllRenderModesAtTheSameTime()
    {
        await NavigateToScenarioAsync("mixed-render-modes/persist-state?server=true&wasm=true&auto=true");

        await Expect(Page.Locator("#server")).ToHaveTextAsync("restored");
        await Expect(Page.Locator("#render-mode-server")).ToHaveTextAsync("Server");
        await Expect(Page.Locator("#wasm")).ToHaveTextAsync("restored");
        await Expect(Page.Locator("#render-mode-wasm")).ToHaveTextAsync("WebAssembly");

        // The page has a WebAssembly component, so Auto uses WebAssembly.
        await Expect(Page.Locator("#auto")).ToHaveTextAsync("restored");
        await Expect(Page.Locator("#render-mode-auto")).ToHaveTextAsync("WebAssembly");
    }

    [TestMethod]
    [DataRow("server", "persist-server-state")]
    [DataRow("wasm", "persist-wasm-state")]
    public async Task CanPersistPrerenderedState_PrerenderedStateAvailableOnlyOnFirstRender(string mode, string page)
    {
        // Legacy CanPersistPrerenderedState_ServerPrerenderedStateAvailableOnlyOnFirstRender and the WebAssembly one.
        await NavigateToScenarioAsync($"mixed-render-modes/{page}");
        await Expect(Page.Locator($"#{mode}")).ToHaveTextAsync("restored");

        await Page.Locator("#destroy-and-recreate").ClickAsync();

        await Expect(Page.Locator($"#{mode}")).ToHaveTextAsync("not restored");
    }

    [TestMethod]
    [DataRow("persist-multiple-state-declaratively", "server", "Server")]
    [DataRow("persist-multiple-state-declaratively", "wasm", "WebAssembly")]
    [DataRow("persist-multiple-root-component-state-declaratively", "server", "Server")]
    [DataRow("persist-multiple-root-component-state-declaratively", "wasm", "WebAssembly")]
    public async Task CanPersistMultiplePrerenderedStateDeclaratively(string page, string mode, string renderer)
    {
        // Legacy CanPersistMultiplePrerenderedStateDeclaratively_Server/_WebAssembly and
        // CanPersistMultipleRootPrerenderedStateDeclaratively_Server/_WebAssembly.
        await NavigateToScenarioAsync($"mixed-render-modes/{page}?{mode}=true");

        await Expect(Page.Locator($"#{mode}-1")).ToHaveTextAsync("restored 1");
        await Expect(Page.Locator($"#render-mode-{mode}-1")).ToHaveTextAsync(renderer);
        await Expect(Page.Locator($"#{mode}-2")).ToHaveTextAsync("restored 2");
        await Expect(Page.Locator($"#render-mode-{mode}-2")).ToHaveTextAsync(renderer);
    }

    [TestMethod]
    public async Task NavigationManagerCanRefreshSSRPageWhenServerInteractivityEnabled()
    {
        // The app has Server interactivity; the page is static (in the Web App, since it shows the request method).
        await NavigateToScenarioAsync("forms/form-that-calls-navigation-manager-refresh");
        var guid = await Page.Locator("#guid").TextContentAsync();

        await Page.Locator("#submit-button").ClickAsync();

        await Expect(Page.Locator("#guid")).Not.ToHaveTextAsync(guid ?? "");
        await Expect(Page.Locator("#method")).ToHaveTextAsync("GET");
    }
}
