// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Legacy InteractivityTest's tests of request redirection and not-found re-execution in apps with interactivity. The Web
// App re-executes every unhandled request to its not-found page (G7); the legacy app did it under "/reexecution" with a
// page of its own.
[UITest]
public partial class InteractiveNotFoundTest : ScenarioTest
{
    private const string NotFoundStatusError = "the server responded with a status of 404";

    [TestMethod]
    [RequiresMixedRenderModes]
    [DataRow(true)]
    [DataRow(false)]
    [AppContextSwitch(FrameworkSwitches.DisableThrowNavigationException, FromParameter = nameof(disableThrowNavigationException))]
    public async Task NavigatesWithInteractivityByRequestRedirection(bool disableThrowNavigationException)
    {
        await NavigateToScenarioAsync("routing/ssr-navigate-to");
        await Expect(Page.Locator("#test-info")).ToHaveTextAsync("Click submit to navigate to home");

        await Page.Locator("#redirectButton").ClickAsync();

        await Expect(Page.Locator("#test-info")).ToHaveTextAsync("Routing test cases");
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DataRow("ServerNonPrerendered", true)]
    [DataRow("WebAssemblyNonPrerendered", true)]
    [DataRow("ServerNonPrerendered", false)]
    [DataRow("WebAssemblyNonPrerendered", false)]
    public async Task NavigationToNotExistingPathReExecutesTo404(string renderMode, bool navigateProgrammatically)
    {
        // Legacy ProgrammaticNavigationToNotExistingPathReExecutesTo404 (navigateProgrammatically) and
        // LinkNavigationToNotExistingPathReExecutesTo404. Legacy BrowserNavigationToNotExistingPathReExecutesTo404 loads the
        // path directly, which the render mode of the starting page doesn't affect; NoInteractivityTest covers it.
        var url = $"not-found-cases/redirection-not-found?renderMode={renderMode}&navigate-programmatically={navigateProgrammatically}";
        if (navigateProgrammatically)
        {
            await Page.GotoAsync(url);
        }
        else
        {
            await NavigateToScenarioAsync(url);
            await Page.Locator("#link-to-not-existing-page").ClickAsync();
        }

        await Expect(Page.Locator("#not-found")).ToHaveTextAsync("Not found");
        await BrowserConsole.WaitForErrorAsync(NotFoundStatusError);
        StringAssert.EndsWith(Page.Url, "/not-found-cases/not-existing-page");
    }

    // With global interactivity, the re-executed not-found page becomes interactive, and restores the state that its
    // prerendering persisted.
    [TestMethod]
    [RequiresGlobalInteractivity]
    [RequiresServerSideRendering]
    public async Task BrowserNavigationToNotExistingPathReExecutesTo404_Interactive()
    {
        // Also legacy PersistedState_IsEmitted_OnReExecutedPage.
        await Page.GotoAsync("not-found-cases/not-existing-page");
        await BrowserConsole.WaitForErrorAsync(NotFoundStatusError);
        await Page.WaitForBlazorReadyAsync();
        await Expect(Page.Locator("#not-found")).ToHaveTextAsync("Not found");

        await Expect(Page.Locator("[role='status']")).ToHaveTextAsync("Current count: 0");
        await Page.Locator("#increment-button").ClickAsync();
        await Expect(Page.Locator("[role='status']")).ToHaveTextAsync("Current count: 1");

        await Expect(Page.Locator("#not-found-state")).ToHaveTextAsync("restored");
        await Expect(Page.Locator("#render-mode-not-found-state")).ToHaveTextAsync(TestRoot.Configuration.PageRendererName);
    }
}
