// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[UITest]
[RequiresStaticRendering]
public partial class NoInteractivityTest : ScenarioTest
{
    // A form post's handler navigates, and the server answers with a redirection.
    [TestMethod]
    [DataRow(false, true)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    [AppContextSwitch(FrameworkSwitches.DisableThrowNavigationException, FromParameter = nameof(disableThrowNavigationException))]
    public async Task NavigatesWithoutInteractivityByRequestRedirection(bool disableThrowNavigationException, bool isStreaming)
    {
        await NavigateToScenarioAsync(isStreaming ? "routing/ssr-streaming-navigate-to" : "routing/ssr-navigate-to");
        await Expect(Page.Locator("#test-info")).ToHaveTextAsync("Click submit to navigate to home");

        await Page.Locator("#redirectButton").ClickAsync();
        await Expect(Page.Locator("#test-info")).ToHaveTextAsync("Routing test cases");
    }

    [TestMethod]
    public async Task NavigationManagerCanRefreshSSRPageWhenInteractivityNotPresent()
    {
        await NavigateToScenarioAsync("forms/form-that-calls-navigation-manager-refresh");
        var guid = await Page.Locator("#guid").TextContentAsync();

        await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator("#submit-button").ClickAsync());

        // The server answered the post with a redirection to the page, so it rendered it again for a GET request.
        await Expect(Page.Locator("#guid")).Not.ToHaveTextAsync(guid ?? "");
        await Expect(Page.Locator("#method")).ToHaveTextAsync("GET");
    }

    // The Web App re-executes requests that no endpoint handles to its not-found page (G7). The Selenium suite's app did
    // that only under a "/reexecution" path and rendered a page of its own.
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [AppContextSwitch(FrameworkSwitches.DisableThrowNavigationException, true)]
    public async Task ProgrammaticNavigationToNotExistingPath_ReExecutesTo404(bool streaming, bool doAsync)
    {
        // The doAsync row is legacy ProgrammaticNavigationToNotExistingPath_AfterAsyncOperation_ReExecutesTo404.
        await Page.GotoAsync($"{RedirectionNotFoundPage(streaming)}?navigate-programmatically=true&doAsync={doAsync}");
        await AssertReExecutedToNotFoundPageAsync();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [AppContextSwitch(FrameworkSwitches.DisableThrowNavigationException, true)]
    public async Task LinkNavigationToNotExistingPath_ReExecutesTo404(bool streaming)
    {
        await NavigateToScenarioAsync(RedirectionNotFoundPage(streaming));
        await Page.Locator("#link-to-not-existing-page").ClickAsync();
        await AssertReExecutedToNotFoundPageAsync();
    }

    [TestMethod]
    [AppContextSwitch(FrameworkSwitches.DisableThrowNavigationException, true)]
    public async Task BrowserNavigationToNotExistingPath_ReExecutesTo404()
    {
        // The legacy test had a streaming row for its own re-execution page; here the not-found page doesn't stream.
        var response = await Page.GotoAsync("not-found-cases/not-existing-page");
        Assert.AreEqual(404, response?.Status);
        await AssertReExecutedToNotFoundPageAsync();
    }

    [TestMethod]
    public async Task StatusCodePagesWithReExecution()
    {
        var response = await Page.GotoAsync("not-found-cases/trigger-404");
        Assert.AreEqual(404, response?.Status);
        await AssertReExecutedToNotFoundPageAsync();
    }

    private static string RedirectionNotFoundPage(bool streaming)
        => streaming ? "not-found-cases/redirection-not-found-ssr-streaming" : "not-found-cases/redirection-not-found-ssr";

    private async Task AssertReExecutedToNotFoundPageAsync()
    {
        await Expect(Page.Locator("#not-found")).ToHaveTextAsync("Not found");

        // The browser logs the 404 status of the document.
        await BrowserConsole.WaitForErrorAsync("the server responded with a status of 404");

        // The browser asked for the page that doesn't exist; the server answered it with the not-found page.
        StringAssert.Contains(Page.Url, "not-found-cases/");
        Assert.IsFalse(Page.Url.EndsWith("/not-found", StringComparison.Ordinal));
    }
}

