// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The server persists prerendered state for Auto components for both Server and WebAssembly, because it can't know
// which one the browser will use. These tests restore it on each of them.
[UITest]
[RequiresMixedRenderModes]
public partial class AutoRenderModePersistentStateTest : ScenarioTest
{
    [TestMethod]
    [DataRow(AutoRenderModeVisit.FirstVisit, "Server")]
    [DataRow(AutoRenderModeVisit.ReturningVisit, "WebAssembly")]
    public async Task CanPersistPrerenderedState_Auto(AutoRenderModeVisit visit, string renderer)
    {
        await GoToScenarioAsync(visit, "/mixed-render-modes/persist-state?auto=true");

        await Expect(Page.Locator("#auto")).ToHaveTextAsync("restored");
        await Expect(Page.Locator("#render-mode-auto")).ToHaveTextAsync(renderer);
    }

    [TestMethod]
    [DataRow(AutoRenderModeVisit.FirstVisit, "Server")]
    [DataRow(AutoRenderModeVisit.ReturningVisit, "WebAssembly")]
    public async Task CanPersistPrerenderedStateDeclaratively_Auto(AutoRenderModeVisit visit, string renderer)
    {
        await GoToScenarioAsync(visit, "/mixed-render-modes/persist-state?auto=true&declarative=true");

        await Expect(Page.Locator("#auto")).ToHaveTextAsync("restored");
        await Expect(Page.Locator("#custom-auto")).ToHaveTextAsync("42");
        await Expect(Page.Locator("#render-mode-auto")).ToHaveTextAsync(renderer);
        await Expect(Page.Locator("#prerendering-disabled-auto")).ToHaveTextAsync("prerender-disabled-not-restored");
    }

    [TestMethod]
    [DataRow(AutoRenderModeVisit.FirstVisit, "Server")]
    [DataRow(AutoRenderModeVisit.ReturningVisit, "WebAssembly")]
    public async Task CanPersistMultiplePrerenderedStateDeclaratively_Auto(AutoRenderModeVisit visit, string renderer)
    {
        await GoToScenarioAsync(visit, "/mixed-render-modes/persist-multiple-state-declaratively?auto=true");

        await Expect(Page.Locator("#auto-1")).ToHaveTextAsync("restored 1");
        await Expect(Page.Locator("#render-mode-auto-1")).ToHaveTextAsync(renderer);

        await Expect(Page.Locator("#auto-2")).ToHaveTextAsync("restored 2");
        await Expect(Page.Locator("#render-mode-auto-2")).ToHaveTextAsync(renderer);
    }

    [TestMethod]
    [DataRow(AutoRenderModeVisit.FirstVisit, "Server")]
    [DataRow(AutoRenderModeVisit.ReturningVisit, "WebAssembly")]
    public async Task CanPersistMultipleRootPrerenderedStateDeclaratively_Auto(AutoRenderModeVisit visit, string renderer)
    {
        await GoToScenarioAsync(visit, "/mixed-render-modes/persist-multiple-root-component-state-declaratively?auto=true");

        await Expect(Page.Locator("#auto-1")).ToHaveTextAsync("restored 1");
        await Expect(Page.Locator("#render-mode-auto-1")).ToHaveTextAsync(renderer);

        await Expect(Page.Locator("#auto-2")).ToHaveTextAsync("restored 2");
        await Expect(Page.Locator("#render-mode-auto-2")).ToHaveTextAsync(renderer);
    }

    // Each service's state is restored only on the renderer that its render mode allows. Auto state is restored on
    // both.
    [TestMethod]
    [DataRow(AutoRenderModeVisit.FirstVisit, "Server", "Server state", "Auto state", "not restored")]
    [DataRow(AutoRenderModeVisit.ReturningVisit, "WebAssembly", "not restored", "Auto state", "WebAssembly state")]
    public async Task CanPersistPrerenderedState_ServicesState_Auto(
        AutoRenderModeVisit visit,
        string renderer,
        string expectedServerState,
        string expectedAutoState,
        string expectedWebAssemblyState)
    {
        await GoToScenarioAsync(visit, "/mixed-render-modes/persist-services-state?mode=auto");

        await Expect(Page.Locator("#render-mode")).ToHaveTextAsync(renderer);
        await Expect(Page.Locator("#server-state")).ToHaveTextAsync(expectedServerState);
        await Expect(Page.Locator("#auto-state")).ToHaveTextAsync(expectedAutoState);
        await Expect(Page.Locator("#wasm-state")).ToHaveTextAsync(expectedWebAssemblyState);

        await Expect(Page.Locator("#filtered-server-state")).ToHaveTextAsync("not restored");
        await Expect(Page.Locator("#filtered-auto-state")).ToHaveTextAsync("not restored");
        await Expect(Page.Locator("#filtered-wasm-state")).ToHaveTextAsync("not restored");
    }

    private async Task GoToScenarioAsync(AutoRenderModeVisit visit, string relativeUrl)
    {
        await Context.PrepareAutoRenderModeVisitAsync(Server, visit);
        await Page.GotoAsync(GetScenarioUrl(relativeUrl));
    }
}
