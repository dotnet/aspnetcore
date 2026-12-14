// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// A globally interactive Blazor Web App with pages that opt out of interactive routing. The legacy app used global
// WebAssembly; here every global interactivity configuration runs it.
[TestClass]
[DependsOnConfiguration(ConfigurationDimensions.Prerendering | ConfigurationDimensions.AutoRenderMode)]
public partial class GlobalInteractivityTest : ScenarioTest
{
    private string InteractiveMode => $"interactive {TestRoot.Configuration.PageRendererName.ToLowerInvariant()}";

    [TestMethod]
    [RequiresGlobalInteractivity]
    [RequiresServerSideRendering]
    public async Task CanNavigateFromStaticToInteractiveAndBack()
    {
        await NavigateToScenarioAsync("globally-interactive/static-via-attribute");
        await AssertPageAsync("Static via attribute", "static");

        await Page.RunAndWaitForBlazorNavigationAsync(() => Link("Globally-interactive by default").ClickAsync());
        await AssertPageAsync("Default", InteractiveMode);

        await Page.RunAndWaitForBlazorNavigationAsync(() => Page.GoBackAsync());
        await AssertPageAsync("Static via attribute", "static");
    }

    [TestMethod]
    [RequiresGlobalInteractivity]
    [RequiresServerSideRendering]
    public async Task CanNavigateFromInteractiveToStaticAndBack()
    {
        await NavigateToScenarioAsync("globally-interactive");
        await AssertPageAsync("Default", InteractiveMode);

        await Page.RunAndWaitForBlazorNavigationAsync(() => Link("Static via attribute").ClickAsync());
        await AssertPageAsync("Static via attribute", "static");

        await Page.RunAndWaitForBlazorNavigationAsync(() => Page.GoBackAsync());
        await AssertPageAsync("Default", InteractiveMode);
    }

    [TestMethod]
    [RequiresGlobalInteractivity]
    [RequiresServerSideRendering]
    public async Task CanNavigateBetweenStaticPagesViaEnhancedNav()
    {
        // Also legacy CanFindStaticallyRenderedPageAfterClickingBrowserBackButtonOnDynamicallyRenderedPage, whose page was
        // static by the app's choice of URL rather than by attribute; this app has no such rule.
        await NavigateToScenarioAsync("globally-interactive/static-via-attribute");
        await AssertPageAsync("Static via attribute", "static");
        var heading = await Page.Locator("h1").ElementHandleAsync();

        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => Link("Another static page").ClickAsync());
        Assert.AreEqual(BlazorNavigationKind.Enhanced, navigation.Kind);
        await AssertPageAsync("Another static page", "static");

        await Page.RunAndWaitForBlazorNavigationAsync(() => Page.GoBackAsync());
        await AssertPageAsync("Static via attribute", "static");
        Assert.IsTrue(await heading.EvaluateAsync<bool>("heading => heading.isConnected"));
    }

    [TestMethod]
    [RequiresGlobalInteractivity]
    public async Task CanRenderNotFoundInteractive()
    {
        // The Selenium test's rows with a custom page; the app's router has its NotFoundPage.
        await NavigateToScenarioAsync("globally-interactive/render-not-found");

        await Page.Locator("#trigger-not-found").ClickAsync();

        await Expect(Page.Locator("#not-found")).ToHaveTextAsync("Not found");
        await Expect(Page.Locator("#test-info")).ToHaveCountAsync(0);
    }

    // The Selenium test's rows without a custom page: without a NotFoundPage, the interactive router renders nothing for
    // "not found", so the page stays.
    [TestMethod]
    [RequiresGlobalInteractivity]
    [RequiresWebApp]
    [AppConfiguration("Scenarios:NotFoundPage", "false")]
    public async Task CanRenderNotFoundInteractive_WithoutNotFoundPage()
    {
        await NavigateToScenarioAsync("globally-interactive/render-not-found");

        await Page.RunAndWaitForBlazorEventsAsync(() => Page.Locator("#trigger-not-found").ClickAsync());

        await Expect(Page.Locator("#test-info")).ToHaveTextAsync("Any content");
        await Expect(Page.Locator("#not-found")).ToHaveCountAsync(0);
    }

    [TestMethod]
    [RequiresServerSideRendering]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CanRenderNotFoundPage_SSR(bool streamingStarted)
    {
        var response = await Page.GotoAsync(streamingStarted ? "not-found-cases/set-not-found-ssr-streaming" : "not-found-cases/set-not-found-ssr");

        await Expect(Page.Locator("#not-found")).ToHaveTextAsync("Not found");
        if (!streamingStarted)
        {
            // Legacy CanSetNotFoundStatus. Once the response has started, its status can't change.
            Assert.AreEqual(404, response?.Status);
            await BrowserConsole.WaitForErrorAsync("the server responded with a status of 404");
        }
    }

    [TestMethod]
    [RequiresGlobalInteractivity]
    [RequiresServerSideRendering]
    public async Task HeadRequestReturnsSuccessWithNoBody()
    {
        var response = await Page.APIRequest.HeadAsync("globally-interactive");

        Assert.AreEqual(200, response.Status);
        Assert.AreEqual("text/html; charset=utf-8", response.Headers["content-type"]);
        Assert.AreEqual(0, (await response.BodyAsync()).Length);
    }

    private ILocator Link(string name) => Page.Locator("nav").GetByRole(AriaRole.Link, new() { Name = name, Exact = true });

    private async Task AssertPageAsync(string name, string executionMode)
    {
        await Expect(Page.Locator("h1")).ToHaveTextAsync($"Global interactivity page: {name}");
        await Expect(Page.Locator("#execution-mode")).ToHaveTextAsync(executionMode);
    }
}
