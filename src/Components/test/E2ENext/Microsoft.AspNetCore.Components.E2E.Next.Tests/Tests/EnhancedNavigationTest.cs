// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Enhanced navigation between statically rendered pages. Tests of static pages run with static rendering. Tests of pages
// with Server and WebAssembly components of their own run with mixed render modes, where the pages are excluded from
// interactive routing, so the router renders statically and Blazor navigates between them with enhanced navigation.
[TestClass]
public partial class EnhancedNavigationTest : ScenarioTest
{
    private const string NotFoundResourceError = "the server responded with a status of 404";

    private ILocator Heading => Page.Locator("h1");

    private ILocator NavLink(string name) => Page.Locator("nav").GetByRole(AriaRole.Link, new() { Name = name, Exact = true });

    // The streaming pages wait for the test's server locks.
    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.ConfigureTestServices(LockedStreamingControl.Register);
        return Task.CompletedTask;
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task CanNavigateToAnotherPageWhilePreservingCommonDOMElements()
    {
        await NavigateToScenarioAsync("enhanced-nav");
        await Expect(Heading).ToHaveTextAsync("Hello");
        var heading = await Heading.ElementHandleAsync();

        await NavLink("Streaming").ClickAsync();

        // The same <h1> shows the destination's heading while its response still streams: enhanced navigation updated the
        // document's elements instead of loading a new document.
        await GetServerLock(LockedStreamingControl.End).WaitUntilReachedAsync();
        await Page.WaitForFunctionAsync("heading => heading.isConnected && heading.textContent === 'Streaming Rendering'", heading);
        await Expect(Page.Locator("#status")).ToHaveTextAsync("Waiting for more...");

        await GetServerLock(LockedStreamingControl.End).ReleaseAsync();
        await Expect(Page.Locator("#status")).ToHaveTextAsync("Finished");
        Assert.IsTrue(await heading.EvaluateAsync<bool>("heading => heading.isConnected"));
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task CanNavigateToAnHtmlPageWithAnErrorStatus()
    {
        await NavigateToScenarioAsync("enhanced-nav");
        await NavLink("Error page with 404 content").ClickAsync();
        await Expect(Heading).ToHaveTextAsync("404");

        // The browser logs the error status of the enhanced navigation's request.
        await BrowserConsole.WaitForErrorAsync(NotFoundResourceError);
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task DisplaysStatusCodeIfResponseIsErrorWithNoContent()
    {
        await NavigateToScenarioAsync("enhanced-nav");
        await NavLink("Error page with no content").ClickAsync();
        await Expect(Page.Locator("html")).ToHaveTextAsync("Error: 404 Not Found");
        await BrowserConsole.WaitForErrorAsync(NotFoundResourceError);
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task CanNavigateToNonHtmlResponse()
    {
        await NavigateToScenarioAsync("enhanced-nav");
        await NavLink("Non-HTML page").ClickAsync();
        await Expect(Page.Locator("body")).ToHaveTextAsync("Hello, this is plain text");

        // The fallback to a full page load logs a warning, not an error.
        await BrowserConsole.WaitForMessageAsync(IsFallbackToFullPageLoadWarning);
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task EnhancedNavRequestsIncludeExpectedHeaders()
    {
        await NavigateToScenarioAsync("enhanced-nav");
        await NavLink("List headers").ClickAsync();

        var headers = Page.Locator("#all-headers li");
        await Expect(headers.First).ToBeVisibleAsync();
        var allHeaders = (await headers.AllInnerTextsAsync()).Select(header => header.ToLowerInvariant()).ToList();

        // Specifying text/html makes the outcomes of enhanced navigation more similar to non-enhanced navigation. For
        // example, the default error middleware only serves the error page if this content type is requested. The
        // blazor-enhanced-nav parameter can be used to trigger arbitrary server-side behaviors.
        CollectionAssert.Contains(allHeaders, "accept: text/html; blazor-enhanced-nav=on");
    }

    [TestMethod]
    [RequiresStaticRendering]
    [DataRow("#not-enhanced-nav-link", BlazorNavigationKind.FullPageLoad)]
    [DataRow("text=Other (re-enabled enhanced nav)", BlazorNavigationKind.Enhanced)]
    [DataRow("#svg-nav-link >> text=Other SVG", BlazorNavigationKind.Enhanced)]
    [DataRow("#svg-not-enhanced-nav-link >> text=Other SVG (no enhanced nav)", BlazorNavigationKind.FullPageLoad)]
    [DataRow("#svg-in-anchor-not-enhanced-nav-link", BlazorNavigationKind.FullPageLoad)]
    public async Task EnhancedNavCanBeDisabledOrReenabledHierarchically(string linkSelector, BlazorNavigationKind expectedKind)
    {
        // The Selenium tests EnhancedNavCanBeDisabledHierarchically, EnhancedNavCanBeReenabledHierarchically,
        // EnhancedNavWorksInsideSVGElement, EnhancedNavCanBeDisabledInSVGElementContainingAnchor and
        // EnhancedNavCanBeDisabledInSVGElementInsideAnchor.
        await NavigateToScenarioAsync("enhanced-nav");
        await Expect(Heading).ToHaveTextAsync("Hello");

        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator("nav").Locator(linkSelector).ClickAsync());

        await Expect(Heading).ToHaveTextAsync("Other");
        Assert.AreEqual(expectedKind, navigation.Kind);
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task ScrollsToHashWithContentAddedAsynchronously()
    {
        await NavigateToScenarioAsync("enhanced-nav");
        await NavLink("Scroll to hash").ClickAsync();

        // The element of the hash streams in only when the test ends the response, so the page can't scroll to it yet.
        await GetServerLock(LockedStreamingControl.End).WaitUntilReachedAsync();
        await Expect(Heading).ToHaveTextAsync("Scroll to hash");
        Assert.AreEqual(0, await GetScrollYAsync());

        await GetServerLock(LockedStreamingControl.End).ReleaseAsync();
        await Expect(Page.Locator("#some-content")).ToHaveTextAsync("Some content");
        await Page.WaitForFunctionAsync("() => window.scrollY > 500");
    }

    [TestMethod]
    [RequiresStaticRendering]
    [DataRow("enhanced")]
    [DataRow("anchor")]
    [DataRow("navlink")]
    public async Task CanScrollToHashWithoutFetchingThePage(string linkContainer)
    {
        // The Selenium tests CanScrollToHashWithoutPerformingFullNavigation (enhanced),
        // NonEnhancedNavCanScrollToHashWithoutFetchingPageAnchor and NonEnhancedNavCanScrollToHashWithoutFetchingPageNavLink.
        await GoToScrollToHashPageAsync();
        var container = Page.Locator($"#{linkContainer}");
        var text = await Page.Locator("#anchor #text").ElementHandleAsync();

        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => container.Locator("#scroll-anchor").ClickAsync());

        await Page.WaitForFunctionAsync("() => window.scrollY > 500");
        Assert.AreEqual(BlazorNavigationKind.SameDocument, navigation.Kind);
        StringAssert.EndsWith(await container.Locator("#uri-on-page-load").GetAttributeAsync("data-value"), "scroll-to-hash");
        Assert.IsTrue(await text.EvaluateAsync<bool>("text => text.isConnected"));
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [DataRow("server")]
    [DataRow("webassembly")]
    public async Task CanPerformProgrammaticEnhancedNavigation(string renderMode)
    {
        await NavigateToScenarioAsync("enhanced-nav");
        var document = await GetDocumentAsync();

        await GoToInteractiveComponentNavigationAsync(renderMode);

        await AssertNavigationAsync(() => Page.Locator("#navigate-to-another-page").ClickAsync(), BlazorNavigationKind.Enhanced);
        await Expect(Heading).ToHaveTextAsync("Hello");
        StringAssert.EndsWith(Page.Url, "/enhanced-nav");

        // The history has both pages.
        await AssertNavigationAsync(() => Page.GoBackAsync(), BlazorNavigationKind.Enhanced);
        await Expect(Heading).ToHaveTextAsync("Page with interactive components that navigate");

        await AssertNavigationAsync(() => Page.GoBackAsync(), BlazorNavigationKind.Enhanced);
        await Expect(Heading).ToHaveTextAsync("Hello");
        StringAssert.EndsWith(Page.Url, "/enhanced-nav");
        Assert.AreEqual(document, await GetDocumentAsync());
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [DataRow("server", "refresh-with-navigate-to")]
    [DataRow("webassembly", "refresh-with-navigate-to")]
    [DataRow("server", "refresh-with-refresh")]
    [DataRow("webassembly", "refresh-with-refresh")]
    public async Task CanPerformProgrammaticEnhancedRefresh(string renderMode, string refreshButtonId)
    {
        await NavigateToScenarioAsync("enhanced-nav");
        await GoToInteractiveComponentNavigationAsync(renderMode);
        var renderId = await Page.Locator("#render-id").ElementHandleAsync();
        var initialRenderId = await GetRenderIdAsync();

        await AssertNavigationAsync(() => Page.Locator($"#{refreshButtonId}").ClickAsync(), BlazorNavigationKind.Enhanced);

        // The server rendered the page again, and enhanced navigation updated the same element.
        Assert.IsTrue(await GetRenderIdAsync() > initialRenderId);
        Assert.IsTrue(await renderId.EvaluateAsync<bool>("element => element.isConnected"));
        await AssertRefreshReplacedHistoryEntryAsync();
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [DataRow("server", "reload-with-navigate-to")]
    [DataRow("webassembly", "reload-with-navigate-to")]
    [DataRow("server", "reload-with-refresh")]
    [DataRow("webassembly", "reload-with-refresh")]
    public async Task ProgrammaticReloadPerformsFullPageLoad(string renderMode, string reloadButtonId)
    {
        // The Selenium tests NavigateToCanFallBackOnFullPageReload (reload-with-navigate-to) and
        // RefreshWithForceReloadDoesFullPageReload (reload-with-refresh).
        await NavigateToScenarioAsync("enhanced-nav");
        await GoToInteractiveComponentNavigationAsync(renderMode);
        var initialRenderId = await GetRenderIdAsync();

        await AssertNavigationAsync(() => Page.Locator($"#{reloadButtonId}").ClickAsync(), BlazorNavigationKind.FullPageLoad);

        Assert.IsTrue(await GetRenderIdAsync() > initialRenderId);
        await AssertRefreshReplacedHistoryEntryAsync();
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [BlazorStartOption("ssr.disableDomPreservation", true)]
    [DataRow("server")]
    [DataRow("webassembly")]
    public async Task RefreshCanFallBackOnFullPageReload(string renderMode)
    {
        // Without enhanced navigation (the Selenium test disabled it through session storage), Refresh loads the page again.
        await NavigateToScenarioAsync("enhanced-nav");
        await AssertNavigationAsync(
            () => NavLink($"Interactive component navigation ({renderMode})").ClickAsync(),
            BlazorNavigationKind.FullPageLoad);
        await Expect(Heading).ToHaveTextAsync("Page with interactive components that navigate");
        var initialRenderId = await GetRenderIdAsync();

        await AssertNavigationAsync(() => Page.Locator("#refresh-with-refresh").ClickAsync(), BlazorNavigationKind.FullPageLoad);

        Assert.IsTrue(await GetRenderIdAsync() > initialRenderId);
        await AssertRefreshReplacedHistoryEntryAsync();
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    public async Task CanRegisterAndRemoveEnhancedPageUpdateCallback()
    {
        await GoToPreserveContentPageAsync();
        await Page.Locator("#start-listening").ClickAsync();

        await RefreshAndAssertUpdateCountAsync(expectedCount: 1);
        await RefreshAndAssertUpdateCountAsync(expectedCount: 2);

        await Page.Locator("#stop-listening").ClickAsync();

        await RefreshAndAssertUpdateCountAsync(expectedCount: 2);
        await RefreshAndAssertUpdateCountAsync(expectedCount: 2);
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    public async Task ElementsWithDataPermanentAttribute_HavePreservedContent()
    {
        await GoToPreserveContentPageAsync();
        var preservedContent = Page.Locator("#preserved-content");

        await RefreshAsync();
        await Expect(preservedContent).ToHaveTextAsync("Preserved content");

        await RefreshAsync();
        await Expect(preservedContent).ToHaveTextAsync("Preserved content");
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    public async Task ElementsWithoutDataPermanentAttribute_DoNotHavePreservedContent()
    {
        await GoToPreserveContentPageAsync();
        var nonPreservedContent = Page.Locator("#non-preserved-content");
        await Expect(nonPreservedContent).ToHaveTextAsync("Non preserved content");

        await RefreshAsync();
        await Expect(nonPreservedContent).ToHaveTextAsync("");
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    public async Task ElementsWithDataPermanentAttribute_HavePreservedAttributes()
    {
        await GoToPreserveContentPageAsync();
        var preservedAttributes = Page.Locator("#preserved-attributes");
        var dynamicallyAddedClass = new Regex(@"\bdynamically-added-class\b");
        await Expect(preservedAttributes).ToHaveClassAsync(dynamicallyAddedClass);

        await RefreshAsync();
        await Expect(preservedAttributes).ToHaveClassAsync(dynamicallyAddedClass);

        await RefreshAsync();
        await Expect(preservedAttributes).ToHaveClassAsync(dynamicallyAddedClass);
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task EnhancedNavNotUsedForNonBlazorDestinations()
    {
        await NavigateToScenarioAsync("enhanced-nav");
        Assert.AreEqual("object", await Page.EvaluateAsync<string>("() => typeof Blazor"));

        // The endpoint isn't a Blazor page, so enhanced navigation falls back to loading it in full, with a warning.
        await AssertNavigationAsync(() => NavLink("Non-Blazor HTML page").ClickAsync(), BlazorNavigationKind.FullPageLoad);

        await Expect(Heading).ToHaveTextAsync("This is a non-Blazor endpoint");
        Assert.AreEqual("undefined", await Page.EvaluateAsync<string>("() => typeof Blazor"));
        await BrowserConsole.WaitForMessageAsync(IsFallbackToFullPageLoadWarning);
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [DataRow("server")]
    [DataRow("wasm")]
    public async Task LocationChangedEventGetsInvokedOnEnhancedNavigation_OnlyServerOrWebAssembly(string renderMode)
    {
        await GoToLocationChangedPageAsync(renderMode);
        await Expect(Page.Locator($"#location-changed-count-{renderMode}")).ToHaveTextAsync("0");

        await Page.Locator($"#update-query-string-{renderMode}").ClickAsync();

        await Expect(Page.Locator($"#location-changed-count-{renderMode}")).ToHaveTextAsync("1");
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [DataRow("server")]
    [DataRow("wasm")]
    public async Task LocationChangedEventGetsInvokedOnEnhancedNavigation_BothServerAndWebAssembly(string runtimeThatInvokedNavigation)
    {
        await GoToLocationChangedPageAsync("server-and-wasm");
        await Expect(Page.Locator("#location-changed-count-server")).ToHaveTextAsync("0");
        await Expect(Page.Locator("#location-changed-count-wasm")).ToHaveTextAsync("0");

        await Page.Locator($"#update-query-string-{runtimeThatInvokedNavigation}").ClickAsync();

        // LocationChanged gets invoked for both interactive runtimes
        await Expect(Page.Locator("#location-changed-count-server")).ToHaveTextAsync("1");
        await Expect(Page.Locator("#location-changed-count-wasm")).ToHaveTextAsync("1");
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [DataRow("server")]
    [DataRow("wasm")]
    public async Task NavigationManagerUriGetsUpdatedOnEnhancedNavigation_OnlyServerOrWebAssembly(string renderMode)
    {
        await GoToLocationChangedPageAsync(renderMode);
        await Expect(Page.Locator($"#nav-uri-{renderMode}")).ToHaveTextAsync(new Regex($"/enhanced-nav/location-changed/{renderMode}$"));

        await Page.Locator($"#update-query-string-{renderMode}").ClickAsync();

        await Expect(Page.Locator($"#nav-uri-{renderMode}")).ToHaveTextAsync(new Regex($@"/enhanced-nav/location-changed/{renderMode}\?query=1$"));
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [DataRow("server")]
    [DataRow("wasm")]
    public async Task NavigationManagerUriGetsUpdatedOnEnhancedNavigation_BothServerAndWebAssembly(string runtimeThatInvokedNavigation)
    {
        await GoToLocationChangedPageAsync("server-and-wasm");
        await Expect(Page.Locator("#nav-uri-server")).ToHaveTextAsync(new Regex("/enhanced-nav/location-changed/server-and-wasm$"));
        await Expect(Page.Locator("#nav-uri-wasm")).ToHaveTextAsync(new Regex("/enhanced-nav/location-changed/server-and-wasm$"));

        await Page.Locator($"#update-query-string-{runtimeThatInvokedNavigation}").ClickAsync();

        await Expect(Page.Locator("#nav-uri-server")).ToHaveTextAsync(new Regex(@"/enhanced-nav/location-changed/server-and-wasm\?query=1$"));
        await Expect(Page.Locator("#nav-uri-wasm")).ToHaveTextAsync(new Regex(@"/enhanced-nav/location-changed/server-and-wasm\?query=1$"));
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [DataRow("server")]
    [DataRow("wasm")]
    public async Task SupplyParameterFromQueryGetsUpdatedOnEnhancedNavigation_OnlyServerOrWebAssembly(string renderMode)
    {
        await GoToLocationChangedPageAsync(renderMode);

        await Page.Locator($"#update-query-string-{renderMode}").ClickAsync();
        await Expect(Page.Locator($"#query-{renderMode}")).ToHaveTextAsync("1");

        await Page.Locator($"#update-query-string-{renderMode}").ClickAsync();
        await Expect(Page.Locator($"#query-{renderMode}")).ToHaveTextAsync("2");
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [DataRow("server")]
    [DataRow("wasm")]
    public async Task SupplyParameterFromQueryGetsUpdatedOnEnhancedNavigation_BothServerAndWebAssembly(string runtimeThatInvokedNavigation)
    {
        await GoToLocationChangedPageAsync("server-and-wasm");

        await Page.Locator($"#update-query-string-{runtimeThatInvokedNavigation}").ClickAsync();
        await Expect(Page.Locator("#query-server")).ToHaveTextAsync("1");
        await Expect(Page.Locator("#query-wasm")).ToHaveTextAsync("1");

        await Page.Locator($"#update-query-string-{runtimeThatInvokedNavigation}").ClickAsync();
        await Expect(Page.Locator("#query-server")).ToHaveTextAsync("2");
        await Expect(Page.Locator("#query-wasm")).ToHaveTextAsync("2");
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [DataRow("server")]
    [DataRow("wasm")]
    public async Task LocationChangingEventGetsInvokedOnEnhancedNavigation_OnlyServerOrWebAssembly(string renderMode)
    {
        await GoToLocationChangedPageAsync(renderMode);
        await Expect(Page.Locator($"#location-changing-count-{renderMode}")).ToHaveTextAsync("0");

        await Page.Locator($"#update-query-string-{renderMode}").ClickAsync();

        await Expect(Page.Locator($"#location-changing-count-{renderMode}")).ToHaveTextAsync("1");
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [DataRow("server")]
    [DataRow("wasm")]
    public async Task LocationChangingEventGetsInvokedOnEnhancedNavigationOnlyForRuntimeThatInvokedNavigation(string runtimeThatInvokedNavigation)
    {
        await GoToLocationChangedPageAsync("server-and-wasm");
        await Expect(Page.Locator("#location-changing-count-server")).ToHaveTextAsync("0");
        await Expect(Page.Locator("#location-changing-count-wasm")).ToHaveTextAsync("0");

        await Page.Locator($"#update-query-string-{runtimeThatInvokedNavigation}").ClickAsync();

        // LocationChanging gets invoked only for the interactive runtime that invoked the navigation. The other runtime
        // also gets LocationChanged, after the point where it would have gotten LocationChanging, so its count is final.
        var anotherRuntime = runtimeThatInvokedNavigation == "server" ? "wasm" : "server";
        await Expect(Page.Locator($"#location-changing-count-{runtimeThatInvokedNavigation}")).ToHaveTextAsync("1");
        await Expect(Page.Locator($"#location-changed-count-{anotherRuntime}")).ToHaveTextAsync("1");
        await Expect(Page.Locator($"#location-changing-count-{anotherRuntime}")).ToHaveTextAsync("0");
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [DataRow("server")]
    [DataRow("wasm")]
    public async Task CanReceiveNullParameterValueOnEnhancedNavigation(string renderMode)
    {
        // See: https://github.com/dotnet/aspnetcore/issues/52434
        await NavigateToScenarioAsync("enhanced-nav");
        await Page.RunAndWaitForBlazorNavigationAsync(() => NavLink($"Null component parameter ({renderMode})").ClickAsync());
        await Expect(Heading).ToHaveTextAsync("Page rendering component with null parameter");
        await Expect(Page.Locator("#current-count")).ToHaveTextAsync("0");

        await Page.Locator("#button-increment").ClickAsync();
        await Expect(Page.Locator("#current-count")).ToHaveTextAsync("1");
        await Expect(Page.Locator("#location-changed-count")).ToHaveTextAsync("0");

        // This refresh causes the interactive component to receive a 'null' parameter value
        await Page.Locator("#button-refresh").ClickAsync();
        await Expect(Page.Locator("#location-changed-count")).ToHaveTextAsync("1");
        await Expect(Page.Locator("#current-count")).ToHaveTextAsync("1");

        // Interactivity still works. The end of the test fails it if the runtime logged an error.
        await Page.Locator("#button-increment").ClickAsync();
        await Expect(Page.Locator("#current-count")).ToHaveTextAsync("2");
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task CanUpdateHrefOnLinkTagWithIntegrity()
    {
        // Represents issue https://github.com/dotnet/aspnetcore/issues/54250
        // Previously, if the "integrity" attribute appeared after "href", then we'd be unable
        // to update "href" because the new content wouldn't match the existing "integrity".
        // This is fixed by ensuring we update "integrity" first in all cases.
        await NavigateToScenarioAsync("enhanced-nav/page-with-link-tag/1");
        await Expect(Heading).ToHaveTextAsync("PageWithLinkTag 1");
        await Expect(Heading).ToHaveCSSAsync("color", "rgb(255, 0, 0)");
        var heading = await Heading.ElementHandleAsync();

        await AssertNavigationAsync(
            () => Page.GetByRole(AriaRole.Link, new() { Name = "Go to page with link tag 2" }).ClickAsync(),
            BlazorNavigationKind.Enhanced);

        await Expect(Heading).ToHaveTextAsync("PageWithLinkTag 2");
        await Expect(Heading).ToHaveCSSAsync("color", "rgb(0, 0, 255)");
        Assert.IsTrue(await heading.EvaluateAsync<bool>("heading => heading.isConnected"));
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    public async Task CanNavigateBetweenPagesWhenLayoutContainsInteractiveComponent()
    {
        // Regression test for https://github.com/dotnet/aspnetcore/issues/64722
        // When an interactive component (InteractiveAuto) is placed in the layout, navigating between pages should not
        // cause a JS error from orphaned metadata comments in the logical children array. The end of the test fails it
        // if the browser logged an error.
        await NavigateToScenarioAsync("enhanced-nav/interactive-in-layout");
        await Expect(Page.Locator("#interactive-layout-home")).ToHaveTextAsync("Hello from interactive layout");

        await AssertNavigationAsync(() => NavLink("Other (interactive layout)").ClickAsync(), BlazorNavigationKind.Enhanced);
        await Expect(Page.Locator("#interactive-layout-other")).ToHaveTextAsync("Other page with interactive layout");
        await Expect(Page.Locator("#layout-counter-interactive")).ToHaveTextAsync("True");

        // Enhanced navigation preserves the interactive component's elements.
        var layoutCounter = await Page.Locator("#layout-counter").ElementHandleAsync();

        // Navigate back to home - this is the step that triggered the crash
        await AssertNavigationAsync(() => NavLink("Home (interactive layout)").ClickAsync(), BlazorNavigationKind.Enhanced);
        await Expect(Page.Locator("#interactive-layout-home")).ToHaveTextAsync("Hello from interactive layout");
        Assert.IsTrue(await layoutCounter.EvaluateAsync<bool>("element => element.isConnected"));
        await Expect(Page.Locator("#layout-counter-value")).ToHaveTextAsync("0");
        await Page.Locator("#layout-counter-button").ClickAsync();
        await Expect(Page.Locator("#layout-counter-value")).ToHaveTextAsync("1");
    }

    private static bool IsFallbackToFullPageLoadWarning(BrowserConsoleMessage message)
        => message.Level is BrowserConsoleLevel.Warning &&
            message.Text.Contains("Enhanced navigation failed for destination", StringComparison.Ordinal) &&
            message.Text.Contains("Falling back to full page load.", StringComparison.Ordinal) &&
            !message.Text.Contains("Error", StringComparison.Ordinal);

    private async Task AssertNavigationAsync(Func<Task> action, BlazorNavigationKind expectedKind)
    {
        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(action);
        Assert.AreEqual(expectedKind, navigation.Kind, $"Navigation to {navigation.Url}");
    }

    private Task<double> GetDocumentAsync() => Page.EvaluateAsync<double>("() => performance.timeOrigin");

    private Task<double> GetScrollYAsync() => Page.EvaluateAsync<double>("() => window.scrollY");

    private async Task<int> GetRenderIdAsync() => int.Parse(await Page.Locator("#render-id").TextContentAsync() ?? "", CultureInfo.InvariantCulture);

    private async Task GoToInteractiveComponentNavigationAsync(string renderMode)
    {
        await AssertNavigationAsync(
            () => NavLink($"Interactive component navigation ({renderMode})").ClickAsync(),
            BlazorNavigationKind.Enhanced);
        await Expect(Heading).ToHaveTextAsync("Page with interactive components that navigate");
    }

    // The refresh and reload replace the page's history entry, so going back returns to the page before it.
    private async Task AssertRefreshReplacedHistoryEntryAsync()
    {
        await Page.RunAndWaitForBlazorNavigationAsync(() => Page.GoBackAsync());
        await Expect(Heading).ToHaveTextAsync("Hello");
        StringAssert.EndsWith(Page.Url, "/enhanced-nav");
    }

    private async Task GoToLocationChangedPageAsync(string mode)
    {
        await NavigateToScenarioAsync("enhanced-nav");
        await AssertNavigationAsync(
            () => NavLink($"LocationChanged/LocationChanging event ({mode})").ClickAsync(),
            BlazorNavigationKind.Enhanced);
        await Expect(Heading).ToHaveTextAsync("Page with location changed components");
    }

    // The page loads as a new document, so that the scenarios' JavaScript initializer sets it up once Blazor has started.
    private async Task GoToPreserveContentPageAsync()
    {
        await NavigateToScenarioAsync("enhanced-nav/preserve-content?preserve-content");
        await Expect(Heading).ToHaveTextAsync("Page that preserves content");
        await Expect(Page.Locator("#preserved-content")).ToHaveTextAsync("Preserved content");
        await Page.WaitForFunctionAsync("() => typeof window.listenForEnhancedUpdates === 'function'");
    }

    // Refreshes the page with enhanced navigation. The navigation ends after Blazor has updated the page and dispatched
    // 'enhancedload', so the page shows the update, and its listeners have run.
    private Task RefreshAsync()
        => AssertNavigationAsync(() => Page.Locator("#refresh-with-refresh").ClickAsync(), BlazorNavigationKind.Enhanced);

    private async Task RefreshAndAssertUpdateCountAsync(int expectedCount)
    {
        await RefreshAsync();
        Assert.AreEqual(expectedCount, await Page.EvaluateAsync<int>("() => window.enhancedPageUpdateCount"));
    }

    private async Task GoToScrollToHashPageAsync()
    {
        // The page doesn't finish loading until its response ends.
        await Page.GotoAsync("enhanced-nav/scroll-to-hash", new() { WaitUntil = WaitUntilState.Commit });
        await GetServerLock(LockedStreamingControl.End).WaitUntilReachedAsync();
        await GetServerLock(LockedStreamingControl.End).ReleaseAsync();
        await Expect(Page.Locator("#some-content")).ToHaveTextAsync("Some content");
        await Page.WaitForBlazorReadyAsync();
        Assert.AreEqual(0, await GetScrollYAsync());
    }
}
