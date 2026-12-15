// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Text.RegularExpressions;
using BlazorE2E.Scenarios.RouterTest;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The Selenium suite mounted a router of its own (TestRouter) at the app's base URI, /subdir/. Here the app's router
// routes the RouterTest pages under /router-test, with their route parameters. With global interactivity, and in the
// standalone and WebView apps, the router is interactive and navigates within the document, as in the Selenium suite.
// With static rendering, the router renders on the server and links navigate with enhanced navigation. Tests that need
// an interactive page or an interactive router say so with a condition.
[TestClass]
// Per-page routing coverage is deferred (MIGRATION-EXPLORATION-LOG.md, G7): the Selenium suite never ran these tests
// with per-page interactivity, and with it the suite's pages aren't their own interactive roots.
[ExcludesPerPageInteractivity]
// The pages format numbers and dates with the app's culture.
[ScenarioCulture("en-US")]
public partial class RoutingTest : ScenarioTest
{
    // What the server answers a client whose circuit it has shut down because of an unhandled exception.
    private const string CircuitShutDownMessage = "Circuit has been shut down due to error.";

    private ILocator TestInfo => Page.Locator("#test-info");

    // An interactive router navigates within the document. A router that renders on the server navigates with enhanced
    // navigation.
    private static BlazorNavigationKind InternalNavigation =>
        TestRoot.Configuration.UsesEnhancedNavigation ? BlazorNavigationKind.Enhanced : BlazorNavigationKind.SameDocument;

    [TestMethod]
    public async Task CanArriveAtDefaultPage()
    {
        await NavigateToScenarioAsync("router-test/");

        await Expect(TestInfo).ToHaveTextAsync("This is the default page.");
        await AssertHighlightedLinksAsync("Default (matches all)", "Default with base-relative URL (matches all)");
    }

    // The Selenium suite's router was at the base URI, so this was the base URI without its trailing slash. Here it's
    // the router's default page without a trailing slash.
    [TestMethod]
    public async Task CanArriveAtDefaultPageWithoutTrailingSlash()
    {
        await NavigateToScenarioAsync("router-test");

        await Expect(TestInfo).ToHaveTextAsync("This is the default page.");
        await AssertHighlightedLinksAsync("Default (matches all)", "Default with base-relative URL (matches all)", "Default, no trailing slash (matches all)");
    }

    [TestMethod]
    public async Task CanArriveAtPageWithParameters()
    {
        await NavigateToScenarioAsync("router-test/WithParameters/Name/Ghi/LastName/O'Jkl");

        await Expect(TestInfo).ToHaveTextAsync("Your full name is Ghi O'Jkl.");
        await AssertHighlightedLinksAsync();
    }

    [TestMethod]
    public async Task CanArriveAtPageWithNumberParameters()
    {
        var testInt = int.MinValue;
        var testLong = long.MinValue;
        var testDec = -2.33333m;
        var testDouble = -1.489d;
        var testFloat = -2.666f;

        await ArriveAtAsync(FormattableString.Invariant($"router-test/WithNumberParameters/{testInt}/{testLong}/{testDouble}/{testFloat}/{testDec}"));

        await Expect(TestInfo).ToHaveTextAsync(FormattableString.Invariant($"Test parameters: {testInt} {testLong} {testDouble} {testFloat} {testDec}"));
    }

    [TestMethod]
    public async Task CanArriveAtPageWithOptionalParametersProvided()
    {
        await NavigateToScenarioAsync("router-test/WithOptionalParameters/101");

        await Expect(TestInfo).ToHaveTextAsync("Your age is 101.");
    }

    [TestMethod]
    public async Task CanArriveAtPageWithOptionalParametersNotProvided()
    {
        await NavigateToScenarioAsync("router-test/WithOptionalParameters?query=ignored");

        await Expect(TestInfo).ToHaveTextAsync("Your age is .");
    }

    [TestMethod]
    public async Task CanArriveAtPageWithCatchAllParameter()
    {
        await NavigateToScenarioAsync("router-test/WithCatchAllParameter/life/the/universe/and/everything%20%3D%2042?query=ignored");

        await Expect(TestInfo).ToHaveTextAsync("The answer: life/the/universe/and/everything = 42.");
    }

    [TestMethod]
    public async Task CanArriveAtNonDefaultPage()
    {
        await NavigateToScenarioAsync("router-test/Other");

        await Expect(TestInfo).ToHaveTextAsync("This is another page.");
        await AssertHighlightedLinksAsync("Other", "Other with base-relative URL (matches all)");
    }

    // The router renders its NotFoundPage. The Blazor Web App renders it for requests that no endpoint handles, with the
    // status code 404, which the browser logs.
    [TestMethod]
    public async Task CanArriveAtFallbackPageFromBadURI()
    {
        await NavigateToScenarioAsync("router-test/Oopsie_Daisies%20%This_Aint_A_Real_Page");

        await Expect(Page.Locator("#not-found")).ToHaveTextAsync("Not found");
        if (TestRoot.Configuration.HostingModel is HostingModel.WebApp)
        {
            await BrowserConsole.WaitForErrorAsync("the server responded with a status of 404");
        }
    }

    // A page in a class library that the router's AdditionalAssemblies include (the Blazor Web App maps it as an endpoint
    // too), and a page in a library that the scenarios reference but the router doesn't search.
    [TestMethod]
    public async Task RoutingToComponentOutsideMainAppWorksWithAdditionalAssemblySpecified()
    {
        await NavigateToScenarioAsync("routing/page-from-router-library");

        await Expect(Page.Locator("div.special-style")).ToContainTextAsync("This component is in a class library");
    }

    [TestMethod]
    public async Task RoutingToComponentOutsideMainAppDoesNotWork()
    {
        await NavigateToScenarioAsync("routing/page-from-other-library");

        await Expect(Page.Locator("#not-found")).ToHaveTextAsync("Not found");
        await Expect(Page.Locator("#page-from-other-library")).ToHaveCountAsync(0);
        if (TestRoot.Configuration.HostingModel is HostingModel.WebApp)
        {
            await BrowserConsole.WaitForErrorAsync("the server responded with a status of 404");
        }
    }

    [TestMethod]
    public async Task CanFollowLinkToOtherPage()
    {
        await NavigateToScenarioAsync("router-test/");

        await FollowLinkAsync("Other");

        await Expect(TestInfo).ToHaveTextAsync("This is another page.");
        await AssertHighlightedLinksAsync("Other", "Other with base-relative URL (matches all)");
    }

    // Blazor leaves modified clicks to the browser, which opens the link in a new tab. Playwright sometimes didn't report
    // the new tab under load, though the browser had loaded it, so the test observes the tab's request on the server. Had
    // Blazor navigated the page instead, the page would be ready only once that navigation had finished.
    [TestMethod]
    public async Task CanFollowLinkToOtherPageWithCtrlClick()
    {
        await NavigateToScenarioAsync("router-test/");
        var url = Page.Url;

        await ServerLog.RunAndWaitForEntryAsync(
            () => Link("Other").ClickAsync(new() { Modifiers = [KeyboardModifier.ControlOrMeta] }),
            entry => entry.Category == "Microsoft.AspNetCore.Hosting.Diagnostics" &&
                entry.EventId.Id == 1 &&
                entry.Properties.GetValueOrDefault("Path") == "/router-test/Other");

        await Page.WaitForBlazorReadyAsync();
        Assert.AreEqual(url, Page.Url);
        await Expect(TestInfo).ToHaveTextAsync("This is the default page.");
    }

    [TestMethod]
    public async Task CanFollowLinkToTargetBlankClick()
    {
        await NavigateToScenarioAsync("router-test/");

        var newPage = await Context.RunAndWaitForPageAsync(() => Link("Target (_blank)").ClickAsync());

        await newPage.WaitForURLAsync(new Regex("/$"));
        Assert.AreEqual(2, Context.Pages.Count);
    }

    // The browser opens a new tab while it handles the click, before the navigation ends.
    [TestMethod]
    public async Task CanFollowLinkToOtherPageDoesNotOpenNewWindow()
    {
        await NavigateToScenarioAsync("router-test/");

        await FollowLinkAsync("Other");

        await Expect(TestInfo).ToHaveTextAsync("This is another page.");
        Assert.AreEqual(1, Context.Pages.Count);
    }

    [TestMethod]
    public async Task CanFollowLinkToOtherPageWithBaseRelativeUrl()
    {
        await NavigateToScenarioAsync("router-test/");

        await FollowLinkAsync("Other with base-relative URL (matches all)");

        await Expect(TestInfo).ToHaveTextAsync("This is another page.");
        await AssertHighlightedLinksAsync("Other", "Other with base-relative URL (matches all)");
    }

    // The Selenium suite's link had an empty href, the base URI, where its router was. Here the router's default page
    // isn't at the base URI, so the base-relative link has the router's path.
    [TestMethod]
    public async Task CanFollowLinkToEmptyStringHrefAsBaseRelativeUrl()
    {
        await NavigateToScenarioAsync("router-test/Other");

        await FollowLinkAsync("Default with base-relative URL (matches all)");

        await Expect(TestInfo).ToHaveTextAsync("This is the default page.");
        await AssertHighlightedLinksAsync("Default (matches all)", "Default with base-relative URL (matches all)");
    }

    [TestMethod]
    public async Task CanFollowLinkToPageWithParameters()
    {
        await NavigateToScenarioAsync("router-test/Other");

        await FollowLinkAsync("With parameters");
        await Expect(TestInfo).ToHaveTextAsync("Your full name is Abc .");
        await AssertHighlightedLinksAsync("With parameters");

        // Can add more parameters while remaining on same page
        await FollowLinkAsync("With more parameters");
        await Expect(TestInfo).ToHaveTextAsync("Your full name is Abc McDef.");
        await AssertHighlightedLinksAsync("With parameters", "With more parameters");

        // Can remove parameters while remaining on same page
        await FollowLinkAsync("With parameters");
        await Expect(TestInfo).ToHaveTextAsync("Your full name is Abc .");
        await AssertHighlightedLinksAsync("With parameters");
    }

    [TestMethod]
    public async Task CanFollowLinkToDefaultPage()
    {
        await NavigateToScenarioAsync("router-test/Other");

        await FollowLinkAsync("Default (matches all)");

        await Expect(TestInfo).ToHaveTextAsync("This is the default page.");
        await AssertHighlightedLinksAsync("Default (matches all)", "Default with base-relative URL (matches all)");
    }

    [TestMethod]
    public async Task CanFollowLinkToDefaultPage_NoTrailingSlash()
    {
        await NavigateToScenarioAsync("router-test/Other");

        await FollowLinkAsync("Default, no trailing slash (matches all)");

        await Expect(TestInfo).ToHaveTextAsync("This is the default page.");
        await AssertHighlightedLinksAsync("Default (matches all)", "Default with base-relative URL (matches all)", "Default, no trailing slash (matches all)");
    }

    [TestMethod]
    public async Task CanFollowLinkToOtherPageWithQueryString()
    {
        await NavigateToScenarioAsync("router-test/");

        await FollowLinkAsync("Other with query");

        await Expect(TestInfo).ToHaveTextAsync("This is another page.");
        await AssertHighlightedLinksAsync("Other", "Other with base-relative URL (matches all)", "Other with query");
    }

    [TestMethod]
    public async Task CanFollowLinkToDefaultPageWithQueryString()
    {
        await NavigateToScenarioAsync("router-test/Other");

        await FollowLinkAsync("Default with query");

        await Expect(TestInfo).ToHaveTextAsync("This is the default page.");
        await AssertHighlightedLinksAsync(
            "Default (matches all)",
            "Default with base-relative URL (matches all)",
            "Default with query");
    }

    [TestMethod]
    public async Task CanFollowLinkToDefaultPageWithQueryString_NoTrailingSlash()
    {
        await NavigateToScenarioAsync("router-test/Other");

        await FollowLinkAsync("Default with query, no trailing slash");

        await Expect(TestInfo).ToHaveTextAsync("This is the default page.");
        await AssertHighlightedLinksAsync(
            "Default (matches all)",
            "Default with base-relative URL (matches all)",
            "Default, no trailing slash (matches all)",
            "Default with query, no trailing slash");
    }

    // The fragment doesn't reach the server, so a link that the server renders can't match it.
    [TestMethod]
    [RequiresInteractivity]
    public async Task CanFollowLinkToOtherPageWithHash()
    {
        await NavigateToScenarioAsync("router-test/");

        await FollowLinkAsync("Other with hash");

        await Expect(TestInfo).ToHaveTextAsync("This is another page.");
        await AssertHighlightedLinksAsync("Other", "Other with base-relative URL (matches all)", "Other with hash");
    }

    // The fragment doesn't reach the server, so a link that the server renders can't match it.
    [TestMethod]
    [RequiresInteractivity]
    public async Task CanFollowLinkToDefaultPageWithHash()
    {
        await NavigateToScenarioAsync("router-test/Other");

        await FollowLinkAsync("Default with hash");

        await Expect(TestInfo).ToHaveTextAsync("This is the default page.");
        await AssertHighlightedLinksAsync(
            "Default (matches all)",
            "Default with base-relative URL (matches all)",
            "Default with hash");
    }

    // The fragment doesn't reach the server, so a link that the server renders can't match it.
    [TestMethod]
    [RequiresInteractivity]
    public async Task CanFollowLinkToDefaultPageWithHash_NoTrailingSlash()
    {
        await NavigateToScenarioAsync("router-test/Other");

        await FollowLinkAsync("Default with hash, no trailing slash");

        await Expect(TestInfo).ToHaveTextAsync("This is the default page.");
        await AssertHighlightedLinksAsync(
            "Default (matches all)",
            "Default with base-relative URL (matches all)",
            "Default, no trailing slash (matches all)",
            "Default with hash, no trailing slash");
    }

    [TestMethod]
    public async Task CanFollowLinkToNotAComponent()
    {
        await NavigateToScenarioAsync("router-test/");

        await FollowLinkToNotAComponentAsync();
    }

    // The Selenium suite clicked the link with script, because Selenium can't find elements in a shadow root.
    // Playwright's locators find them.
    [TestMethod]
    public async Task CanFollowLinkDefinedInOpenShadowRoot()
    {
        await NavigateToScenarioAsync("router-test/");

        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(
            () => Page.Locator("custom-link-with-shadow-root a").ClickAsync());
        Assert.AreEqual(InternalNavigation, navigation.Kind);

        await Expect(TestInfo).ToHaveTextAsync("This is another page.");
        await AssertHighlightedLinksAsync("Other", "Other with base-relative URL (matches all)");
    }

    // The fragment doesn't reach the server, so a link that the server renders can't match it.
    [TestMethod]
    [RequiresInteractivity]
    public async Task CanOverrideNavLinkToNotIgnoreFragment()
    {
        await NavigateToScenarioAsync("router-test/layout-overridden/for-hash");

        await FollowLinkAsync("Override layout with hash, no trailing slash");

        await Expect(TestInfo).ToHaveTextAsync("This is the page with overridden layout.");
        await AssertHighlightedLinksAsync("Override layout with hash, no trailing slash");
    }

    [TestMethod]
    public async Task CanOverrideNavLinkToNotIgnoreQuery()
    {
        await NavigateToScenarioAsync("router-test/layout-overridden");

        await FollowLinkAsync("Override layout with query, no trailing slash");

        await Expect(TestInfo).ToHaveTextAsync("This is the page with overridden layout.");
        await AssertHighlightedLinksAsync("Override layout with query, no trailing slash");
    }

    [TestMethod]
    public async Task CanGoBackFromNotAComponent()
    {
        await NavigateToScenarioAsync("router-test/");

        // First go to some URL on the router
        await FollowLinkAsync("Other");
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/Other$"));

        // Now follow a link out of the app entirely
        await FollowLinkToNotAComponentAsync();
        await Expect(Page).ToHaveURLAsync(new Regex("/NotAComponent.html$"));

        // Going back loads the app again, which shows the page.
        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => Page.GoBackAsync());
        Assert.AreEqual(BlazorNavigationKind.FullPageLoad, navigation.Kind);
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/Other$"));
        await Expect(TestInfo).ToHaveTextAsync("This is another page.");
    }

    // The Selenium suite checked that the test selector kept its state, so the page wasn't loaded again. Here the
    // navigation's kind shows it.
    [TestMethod]
    [RequiresInteractivity]
    public async Task CanNavigateProgrammatically()
    {
        await NavigateToScenarioAsync("router-test/");

        await ClickAndWaitForNavigationAsync("#do-navigation", InternalNavigation);

        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/Other$"));
        await Expect(TestInfo).ToHaveTextAsync("This is another page.");
        await AssertHighlightedLinksAsync("Other", "Other with base-relative URL (matches all)");
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task CanNavigateProgrammaticallyWithForceLoad()
    {
        await NavigateToScenarioAsync("router-test/");

        await ClickAndWaitForNavigationAsync("#do-navigation-forced", BlazorNavigationKind.FullPageLoad);

        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/Other$"));
        await Expect(TestInfo).ToHaveTextAsync("This is another page.");
    }

    // History entry state is for an interactive router: enhanced navigation doesn't keep it.
    [TestMethod]
    [RequiresGlobalInteractivity]
    public async Task CanNavigateProgrammaticallyWithStateValidateNoReplaceHistoryEntry()
    {
        // This test checks if default navigation does not replace Browser history entries
        await NavigateToProgrammaticNavigationCasesAsync();

        // We navigate to the /Other page
        await ClickAndWaitForNavigationAsync("#do-other-navigation-state", InternalNavigation);
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/Other$"));
        await Expect(Page.Locator("#test-state")).ToHaveTextAsync("state");
        await AssertHighlightedLinksAsync("Other", "Other with base-relative URL (matches all)");

        // After we press back, we should end up at the "/ProgrammaticNavigationCases" page so we know browser history has not been replaced
        // If history had been replaced we would have ended up at the "/" page
        await GoBackAsync(InternalNavigation);
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/ProgrammaticNavigationCases$"));
        await AssertHighlightedLinksAsync("Programmatic navigation cases");

        // When the navigation is forced, the state is ignored (we could choose to throw here).
        await ClickAndWaitForNavigationAsync("#do-other-navigation-forced-state", BlazorNavigationKind.FullPageLoad);
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/Other$"));
        await Expect(TestInfo).ToHaveTextAsync("This is another page.");
        await Expect(Page.Locator("#test-state")).ToHaveTextAsync("");

        // But still we should be able to navigate back, and end up at the "/ProgrammaticNavigationCases" page
        await GoBackAsync(BlazorNavigationKind.FullPageLoad);
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/ProgrammaticNavigationCases$"));
        await Expect(TestInfo).ToContainTextAsync("programmatic navigation");
    }

    [TestMethod]
    [RequiresGlobalInteractivity]
    public async Task CanNavigateProgrammaticallyWithStateReplaceHistoryEntry()
    {
        await NavigateToProgrammaticNavigationCasesAsync();

        // We navigate to the /Other page, with "replace" enabled
        await ClickAndWaitForNavigationAsync("#do-other-navigation-state-replacehistoryentry", InternalNavigation);
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/Other$"));
        await Expect(Page.Locator("#test-state")).ToHaveTextAsync("state");
        await AssertHighlightedLinksAsync("Other", "Other with base-relative URL (matches all)");

        // After we press back, we should end up at the default page so we know browser history has been replaced
        // If history would not have been replaced we would have ended up at the "/ProgrammaticNavigationCases" page
        await GoBackAsync(InternalNavigation);
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/$"));
        await AssertHighlightedLinksAsync("Default (matches all)", "Default with base-relative URL (matches all)");
    }

    // Navigating to the same path, also with another query, doesn't scroll. The page counts the location changes, so the
    // test knows when the app has handled each navigation, and its render, after which the scroll would reset.
    [TestMethod]
    [RequiresInteractivity]
    public async Task NavigationToSamePathDoesNotScrollToTheTop()
    {
        await NavigateToProgrammaticNavigationCasesAsync();
        var locationChangedCount = Page.Locator("#location-changed-count");

        var maxScrollPosition = await Page.EvaluateAsync<int>("() => document.documentElement.scrollHeight - window.innerHeight");
        await ScrollToAsync(0);
        var fragmentScrollPosition = await Page.EvaluateAsync<int>("() => document.getElementById('fragment').getBoundingClientRect().top + window.scrollY");

        // scroll maximally down
        await ScrollToAsync(maxScrollPosition);

        await Page.Locator("#do-self-navigate").ClickAsync();
        await Expect(locationChangedCount).ToHaveTextAsync("1");
        Assert.AreEqual(maxScrollPosition, await GetScrollYAsync(), "Expected to stay scrolled down after navigating to the same URL.");

        await Page.Locator("#do-self-navigate-with-query").ClickAsync();
        await Expect(locationChangedCount).ToHaveTextAsync("2");
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/ProgrammaticNavigationCases\\?random=1$"));
        Assert.AreEqual(maxScrollPosition, await GetScrollYAsync(), "Expected to stay scrolled down after navigating to the same path with a query.");

        await Page.Locator("#do-self-navigate-to-fragment").ClickAsync();
        await WaitForScrollYAsync(fragmentScrollPosition);
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task CanNavigateProgrammaticallyValidateNoReplaceHistoryEntry()
    {
        // This test checks if default navigation does not replace Browser history entries
        await NavigateToProgrammaticNavigationCasesAsync();

        // We navigate to the /Other page
        // This will also test our new NavigateTo(string uri) overload (it should not replace the browser history)
        await ClickAndWaitForNavigationAsync("#do-other-navigation", InternalNavigation);
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/Other$"));
        await AssertHighlightedLinksAsync("Other", "Other with base-relative URL (matches all)");

        // After we press back, we should end up at the "/ProgrammaticNavigationCases" page so we know browser history has not been replaced
        // If history had been replaced we would have ended up at the "/" page
        await GoBackAsync(InternalNavigation);
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/ProgrammaticNavigationCases$"));
        await AssertHighlightedLinksAsync("Programmatic navigation cases");

        // For completeness, we will test if the normal NavigateTo(string uri, bool forceLoad) overload will also
        // NOT change the browser's history. So we basically repeat what we have done above.
        await ClickAndWaitForNavigationAsync("#do-other-navigation2", InternalNavigation);
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/Other$"));
        await AssertHighlightedLinksAsync("Other", "Other with base-relative URL (matches all)");

        await GoBackAsync(InternalNavigation);
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/ProgrammaticNavigationCases$"));
        await AssertHighlightedLinksAsync("Programmatic navigation cases");

        await ClickAndWaitForNavigationAsync("#do-other-navigation-forced", BlazorNavigationKind.FullPageLoad);
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/Other$"));

        // But still we should be able to navigate back, and end up at the "/ProgrammaticNavigationCases" page
        await GoBackAsync(BlazorNavigationKind.FullPageLoad);
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/ProgrammaticNavigationCases$"));
        await Expect(TestInfo).ToContainTextAsync("programmatic navigation");
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task CanNavigateProgrammaticallyWithReplaceHistoryEntry()
    {
        await NavigateToProgrammaticNavigationCasesAsync();

        // We navigate to the /Other page, with "replace" enabled
        await ClickAndWaitForNavigationAsync("#do-other-navigation-replacehistoryentry", InternalNavigation);
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/Other$"));
        await AssertHighlightedLinksAsync("Other", "Other with base-relative URL (matches all)");

        // After we press back, we should end up at the default page so we know browser history has been replaced
        // If history would not have been replaced we would have ended up at the "/ProgrammaticNavigationCases" page
        await GoBackAsync(InternalNavigation);
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/$"));
        await AssertHighlightedLinksAsync("Default (matches all)", "Default with base-relative URL (matches all)");
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task CanNavigateProgrammaticallyWithForceLoadAndReplaceHistoryEntry()
    {
        await NavigateToProgrammaticNavigationCasesAsync();

        // We navigate to the /Other page, with replacehistroyentry and forceload enabled
        await ClickAndWaitForNavigationAsync("#do-other-navigation-forced-replacehistoryentry", BlazorNavigationKind.FullPageLoad);
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/Other$"));

        // After we press back, we should end up at the default page so we know browser history has been replaced
        await GoBackAsync(BlazorNavigationKind.FullPageLoad);
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/$"));
        await Expect(TestInfo).ToHaveTextAsync("This is the default page.");
    }

    // A navigation would change the URL while the browser handles the click.
    [TestMethod]
    public async Task ClickingAnchorWithNoHrefShouldNotNavigate()
    {
        await NavigateToScenarioAsync("router-test/");
        var initialUrl = Page.Url;

        await Page.Locator("#anchor-with-no-href").ClickAsync();

        Assert.AreEqual(initialUrl, Page.Url);
        await AssertHighlightedLinksAsync("Default (matches all)", "Default with base-relative URL (matches all)");
    }

    [TestMethod]
    [DataRow("router-test/Other-With-Hyphens", "Other with hyphens")]
    [DataRow("router-test/Other.With.Dots", "Other with dots")]
    [DataRow("router-test/Other_With_Underscores", "Other with underscores")]
    [DataRow("router-test/Other~With~Tildes", "Other with tildes")]
    public async Task RoutePrefixDoesNotMatchWithNonSeparatorCharacters(string url, string linkText)
    {
        await ArriveAtAsync(url);

        await Expect(TestInfo).ToHaveTextAsync("This is another page.");
        await AssertHighlightedLinksAsync(linkText); // The 'Other' link text should not be highlighted.
    }

    // The Selenium suite's component had no router. Here the app's router renders it for every URL under its path.
    [TestMethod]
    [RequiresInteractivity]
    public async Task UsingNavigationManagerWithoutRouterWorks()
    {
        await NavigateToNavigationManagerComponentAsync();
        var initialUrl = Page.Url;
        await Expect(TestInfo).ToHaveTextAsync(initialUrl);

        await NavigateWithBlazorAsync("/router-test/navigation-manager/mytestpath");
        await Expect(TestInfo).ToHaveTextAsync(ToAbsoluteUrl("/router-test/navigation-manager/mytestpath"));

        await Page.EvaluateAsync("() => history.back()");
        await Expect(TestInfo).ToHaveTextAsync(initialUrl);
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task UriHelperCanReadAbsoluteUriIncludingHash()
    {
        await NavigateToNavigationManagerComponentAsync();
        await Expect(TestInfo).ToHaveTextAsync(Page.Url);

        var uri = "/router-test/navigation-manager/mytestpath?my=query&another#some/hash?tokens";
        await NavigateWithBlazorAsync(uri);

        await Expect(TestInfo).ToHaveTextAsync(ToAbsoluteUrl(uri));
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task NavigationLock_CanBlockNavigation_ThenContinue()
    {
        await NavigateToNavigationManagerComponentAsync();

        // Add two navigation locks that block internal navigations
        await AddNavigationLocksAsync(2, blockInternalNavigation: true);

        var uriBeforeBlockedNavigation = await TestInfo.TextContentAsync();
        var relativeUriPostNavigation = "/router-test/navigation-manager/mytestpath";

        await NavigateWithBlazorAsync(relativeUriPostNavigation);

        // The navigation was blocked and the navigation controls are displaying
        await Expect(Page.Locator("#navigation-lock-0 > div.blocking-controls")).ToBeVisibleAsync();
        await Expect(Page.Locator("#navigation-lock-1 > div.blocking-controls")).ToBeVisibleAsync();

        // The location was reverted to what it was before the navigation started
        await Expect(TestInfo).ToHaveTextAsync(uriBeforeBlockedNavigation!);

        // The "LocationChanged" event was not called
        await Expect(LocationChangedCount).ToHaveTextAsync("0");

        // Unblock the first navigation lock
        await Page.Locator("#navigation-lock-0 > div.blocking-controls > button.navigation-continue").ClickAsync();

        // Wait until the navigation controls have disappeared before continuing
        await Expect(Page.Locator("#navigation-lock-0 > div.blocking-controls")).ToHaveCountAsync(0);

        // The second navigation lock is still blocking navigation
        await Expect(TestInfo).ToHaveTextAsync(uriBeforeBlockedNavigation!);

        // Unblock the second navigation lock
        await Page.Locator("#navigation-lock-1 > div.blocking-controls > button.navigation-continue").ClickAsync();

        // The navigation finally continues
        await Expect(TestInfo).ToHaveTextAsync(ToAbsoluteUrl(relativeUriPostNavigation));

        // The "LocationChanged" event was called
        await Expect(LocationChangedCount).ToHaveTextAsync("1");
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task NavigationLock_CanBlockNavigation_ThenCancel()
    {
        await NavigateToNavigationManagerComponentAsync();

        // Add two navigation locks that block internal navigations
        await AddNavigationLocksAsync(2, blockInternalNavigation: true);

        var uriBeforeBlockedNavigation = await TestInfo.TextContentAsync();

        await NavigateWithBlazorAsync("/router-test/navigation-manager/mytestpath");

        // Both navigation locks have initiated their "location changing" handlers and are displaying navigation controls
        await Expect(Page.Locator("#navigation-lock-0 > div.blocking-controls")).ToBeVisibleAsync();
        await Expect(Page.Locator("#navigation-lock-1 > div.blocking-controls")).ToBeVisibleAsync();

        // The location was reverted to what it was before the navigation started
        await Expect(TestInfo).ToHaveTextAsync(uriBeforeBlockedNavigation!);

        // The "LocationChanged" event was not called
        await Expect(LocationChangedCount).ToHaveTextAsync("0");

        // Cancel the navigation using the first navigation lock
        await Page.Locator("#navigation-lock-0 > div.blocking-controls > button.navigation-cancel").ClickAsync();

        // The second navigation lock callback has completed and has thus removed its navigation controls
        await Expect(Page.Locator("#navigation-lock-1 > div.blocking-controls")).ToHaveCountAsync(0);

        // The navigation was canceled and the URI has not changed
        await Expect(TestInfo).ToHaveTextAsync(uriBeforeBlockedNavigation!);

        // The "LocationChanged" event was still not called
        await Expect(LocationChangedCount).ToHaveTextAsync("0");
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task NavigationLock_CanAddAndRemoveLocationChangingCallback()
    {
        await NavigateToNavigationManagerComponentAsync();

        // Add a navigation lock that blocks internal navigations
        await AddNavigationLocksAsync(1, blockInternalNavigation: true);

        var uriBeforeBlockedNavigation = await TestInfo.TextContentAsync();
        var relativeUriPostNavigation = "/router-test/navigation-manager/mytestpath";

        await NavigateWithBlazorAsync(relativeUriPostNavigation);

        // The navigation lock has initiated its "location changing" handler and is displaying navigation controls
        await Expect(Page.Locator("#navigation-lock-0 > div.blocking-controls")).ToBeVisibleAsync();

        // The location was reverted to what it was before the navigation started
        await Expect(TestInfo).ToHaveTextAsync(uriBeforeBlockedNavigation!);

        // Cancel the navigation using the first navigation lock
        await Page.Locator("#navigation-lock-0 > div.blocking-controls > button.navigation-cancel").ClickAsync();

        // The navigation lock callback has completed and so the navigation controls have been removed
        await Expect(Page.Locator("#navigation-lock-0 > div.blocking-controls")).ToHaveCountAsync(0);

        // The "LocationChanged" event was not called
        await Expect(LocationChangedCount).ToHaveTextAsync("0");

        // The navigation was canceled and the URI has not changed
        await Expect(TestInfo).ToHaveTextAsync(uriBeforeBlockedNavigation!);

        // Remove the location changing callback
        await Page.Locator("#navigation-lock-0 > input.block-internal-navigation").ClickAsync();
        await Expect(Page.Locator("#navigation-lock-0 > input.navigation-lock-ready")).ToHaveValueAsync("false");

        await NavigateWithBlazorAsync(relativeUriPostNavigation);

        // The navigation was not blocked because the location changed callback parameter was removed
        await Expect(TestInfo).ToHaveTextAsync(ToAbsoluteUrl(relativeUriPostNavigation));

        // The "LocationChanged" event was called
        await Expect(LocationChangedCount).ToHaveTextAsync("1");
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task NavigationLock_RemovesLock_WhenDisposed()
    {
        await NavigateToNavigationManagerComponentAsync();

        // Add a navigation lock that blocks internal navigations
        await AddNavigationLocksAsync(1, blockInternalNavigation: true);

        var uriBeforeBlockedNavigation = await TestInfo.TextContentAsync();
        var relativeUriPostNavigation = "/router-test/navigation-manager/mytestpath";

        await NavigateWithBlazorAsync(relativeUriPostNavigation);

        // The navigation lock has initiated its "location changing" handler and is displaying navigation controls
        await Expect(Page.Locator("#navigation-lock-0 > div.blocking-controls")).ToBeVisibleAsync();

        // The navigation was blocked
        await Expect(TestInfo).ToHaveTextAsync(uriBeforeBlockedNavigation!);

        // The "LocationChanged" event was not called
        await Expect(LocationChangedCount).ToHaveTextAsync("0");

        // Cancel the navigation using the first navigation lock
        await Page.Locator("#navigation-lock-0 > div.blocking-controls > button.navigation-cancel").ClickAsync();

        // The navigation lock callback has completed and so the navigation controls have been removed
        await Expect(Page.Locator("#navigation-lock-0 > div.blocking-controls")).ToHaveCountAsync(0);

        // The navigation was canceled and the URI has not changed
        await Expect(TestInfo).ToHaveTextAsync(uriBeforeBlockedNavigation!);

        // Remove the navigation lock component
        await Page.Locator("#remove-navigation-lock").ClickAsync();
        await Expect(Page.Locator("#navigation-lock-0")).ToHaveCountAsync(0);

        await NavigateWithBlazorAsync(relativeUriPostNavigation);

        // The navigation was not blocked because the lock was removed when the navigation lock component was disposed
        await Expect(TestInfo).ToHaveTextAsync(ToAbsoluteUrl(relativeUriPostNavigation));

        // The "LocationChanged" event was called
        await Expect(LocationChangedCount).ToHaveTextAsync("1");
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task NavigationLock_OverlappingNavigationsCancelExistingNavigations_PushState()
    {
        await NavigateToNavigationManagerComponentAsync();

        // Add a navigation lock that blocks internal navigations
        await AddNavigationLocksAsync(1, blockInternalNavigation: true);

        var uriBeforeBlockedNavigation = await TestInfo.TextContentAsync();
        var relativeCanceledUri = "/router-test/navigation-manager/mycanceledtestpath";

        await NavigateWithBlazorAsync(relativeCanceledUri);

        // The navigation lock has initiated its "location changing" handler and is displaying navigation controls
        await Expect(Page.Locator("#navigation-lock-0 > div.blocking-controls")).ToBeVisibleAsync();

        // The location was reverted to what it was before the navigation started
        await Expect(TestInfo).ToHaveTextAsync(uriBeforeBlockedNavigation!);

        // The "LocationChanged" event was not called
        await Expect(LocationChangedCount).ToHaveTextAsync("0");

        var relativeUriPostNavigation = "/router-test/navigation-manager/mytestpath";

        await NavigateWithBlazorAsync(relativeUriPostNavigation);

        // The navigation was canceled and logged
        await Expect(Page.Locator("#navigation-lock-0 > p.navigation-log > span.navigation-log-entry-0"))
            .ToHaveTextAsync($"Canceling '{ToAbsoluteUrl(relativeCanceledUri)}'");

        // The location was reverted again
        await Expect(TestInfo).ToHaveTextAsync(uriBeforeBlockedNavigation!);

        // Unblock the new navigation
        await Page.Locator("#navigation-lock-0 > div.blocking-controls > button.navigation-continue").ClickAsync();

        // We navigated to the updated URL
        await Expect(TestInfo).ToHaveTextAsync(ToAbsoluteUrl(relativeUriPostNavigation));

        // The "LocationChanged" event was called
        await Expect(LocationChangedCount).ToHaveTextAsync("1");
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task NavigationLock_OverlappingNavigationsCancelExistingNavigations_HistoryNavigation()
    {
        await NavigateToNavigationManagerComponentAsync();

        await NavigateWithBlazorAsync("/router-test/navigation-manager/mytestpath0");
        await Expect(LocationChangedCount).ToHaveTextAsync("1");
        await NavigateWithBlazorAsync("/router-test/navigation-manager/mytestpath1");

        // The "LocationChanged" event was called twice
        await Expect(LocationChangedCount).ToHaveTextAsync("2");

        // We have the expected initial URI
        var expectedStartingAbsoluteUri = ToAbsoluteUrl("/router-test/navigation-manager/mytestpath1");
        await Expect(TestInfo).ToHaveTextAsync(expectedStartingAbsoluteUri);

        // Add a navigation lock that blocks internal navigations
        await AddNavigationLocksAsync(1, blockInternalNavigation: true);

        await Page.GoBackAsync();

        // The navigation lock has initiated its "location changing" handler and is displaying navigation controls
        await Expect(Page.Locator("#navigation-lock-0 > div.blocking-controls")).ToBeVisibleAsync();

        // The location was reverted to what it was before the navigation started
        await Expect(TestInfo).ToHaveTextAsync(expectedStartingAbsoluteUri);

        // The "LocationChanged" event was not called after the two initial navigations
        await Expect(LocationChangedCount).ToHaveTextAsync("2");

        await Page.GoBackAsync();

        // The first navigation was canceled and logged
        var expectedCanceledAbsoluteUri = ToAbsoluteUrl("/router-test/navigation-manager/mytestpath0");
        await Expect(Page.Locator("#navigation-lock-0 > p.navigation-log > span.navigation-log-entry-0"))
            .ToHaveTextAsync($"Canceling '{expectedCanceledAbsoluteUri}'");

        // Unblock the new navigation
        await Page.Locator("#navigation-lock-0 > div.blocking-controls > button.navigation-continue").ClickAsync();

        // We navigated to the updated URL
        await Expect(TestInfo).ToHaveTextAsync(ToAbsoluteUrl("/router-test/navigation-manager/mytestpath0"));

        // The "LocationChanged" event was called
        await Expect(LocationChangedCount).ToHaveTextAsync("3");
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task NavigationLock_OverlappingNavigationsCancelExistingNavigations_ProgrammaticNavigation()
    {
        await NavigateToNavigationManagerComponentAsync();

        // Add a navigation lock that blocks internal navigations
        await AddNavigationLocksAsync(1, blockInternalNavigation: true);

        var uriBeforeBlockedNavigation = await TestInfo.TextContentAsync();

        await Page.Locator("#programmatic-navigation").ClickAsync();

        // The navigation lock has initiated its "location changing" handler and is displaying navigation controls
        await Expect(Page.Locator("#navigation-lock-0 > div.blocking-controls")).ToBeVisibleAsync();

        // The location was reverted to what it was before the navigation started
        await Expect(TestInfo).ToHaveTextAsync(uriBeforeBlockedNavigation!);

        // The "LocationChanged" event was not called
        await Expect(LocationChangedCount).ToHaveTextAsync("0");

        await Page.Locator("#programmatic-navigation").ClickAsync();

        // The navigation was canceled and logged. A navigation that .NET starts has the URI that the app passed.
        await Expect(Page.Locator("#navigation-lock-0 > p.navigation-log > span.navigation-log-entry-0"))
            .ToHaveTextAsync("Canceling '/router-test/navigation-manager/some-path-0'");

        // The location was reverted again
        await Expect(TestInfo).ToHaveTextAsync(uriBeforeBlockedNavigation!);

        // Unblock the new navigation
        await Page.Locator("#navigation-lock-0 > div.blocking-controls > button.navigation-continue").ClickAsync();

        // We navigated to the updated URL
        await Expect(TestInfo).ToHaveTextAsync(ToAbsoluteUrl("/router-test/navigation-manager/some-path-1"));

        // The "LocationChanged" event was called
        await Expect(LocationChangedCount).ToHaveTextAsync("1");
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task NavigationLock_OverlappingNavigationsCancelExistingNavigations_InternalLinkNavigation()
    {
        await NavigateToNavigationManagerComponentAsync();

        // Add a navigation lock that blocks internal navigations
        await AddNavigationLocksAsync(1, blockInternalNavigation: true);

        var uriBeforeBlockedNavigation = await TestInfo.TextContentAsync();

        await Page.Locator("#internal-link-navigation").ClickAsync();

        // The navigation lock has initiated its "location changing" handler and is displaying navigation controls
        await Expect(Page.Locator("#navigation-lock-0 > div.blocking-controls")).ToBeVisibleAsync();

        // The location was reverted to what it was before the navigation started
        await Expect(TestInfo).ToHaveTextAsync(uriBeforeBlockedNavigation!);

        // The "LocationChanged" event was not called
        await Expect(LocationChangedCount).ToHaveTextAsync("0");

        await Page.Locator("#increment-link-navigation-index").ClickAsync();
        await Expect(Page.Locator("#internal-link-navigation")).ToHaveTextAsync("/some-path-1");
        await Page.Locator("#internal-link-navigation").ClickAsync();

        // The navigation was canceled and logged
        await Expect(Page.Locator("#navigation-lock-0 > p.navigation-log > span.navigation-log-entry-0"))
            .ToHaveTextAsync($"Canceling '{ToAbsoluteUrl("/router-test/navigation-manager/some-path-0")}'");

        // The location was reverted again
        await Expect(TestInfo).ToHaveTextAsync(uriBeforeBlockedNavigation!);

        // Unblock the new navigation
        await Page.Locator("#navigation-lock-0 > div.blocking-controls > button.navigation-continue").ClickAsync();

        // We navigated to the updated URL
        await Expect(TestInfo).ToHaveTextAsync(ToAbsoluteUrl("/router-test/navigation-manager/some-path-1"));

        // The "LocationChanged" event was called
        await Expect(LocationChangedCount).ToHaveTextAsync("1");
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task NavigationLock_HistoryNavigationWorks_AfterRefresh()
    {
        await NavigateToNavigationManagerComponentAsync();
        await NavigateWithBlazorAsync("/router-test/navigation-manager/mytestpath0");
        await Expect(LocationChangedCount).ToHaveTextAsync("1");
        await NavigateWithBlazorAsync("/router-test/navigation-manager/mytestpath1");
        await Expect(LocationChangedCount).ToHaveTextAsync("2");

        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => Page.ReloadAsync());
        Assert.AreEqual(BlazorNavigationKind.FullPageLoad, navigation.Kind);
        await Expect(Page.Locator("#navigation-interception-enabled")).ToBeVisibleAsync();

        // Add a navigation lock that blocks internal navigations
        await AddNavigationLocksAsync(1, blockInternalNavigation: true);

        // We have the expected initial URI
        var expectedStartingAbsoluteUri = ToAbsoluteUrl("/router-test/navigation-manager/mytestpath1");
        await Expect(TestInfo).ToHaveTextAsync(expectedStartingAbsoluteUri);

        await Page.GoBackAsync();

        // The navigation lock has initiated its "location changing" handler and is displaying navigation controls
        await Expect(Page.Locator("#navigation-lock-0 > div.blocking-controls")).ToBeVisibleAsync();

        // The location was reverted to what it was before the navigation started
        await Expect(TestInfo).ToHaveTextAsync(expectedStartingAbsoluteUri);

        // The "LocationChanged" event was not called
        await Expect(LocationChangedCount).ToHaveTextAsync("0");

        // Unblock the navigation
        await Page.Locator("#navigation-lock-0 > div.blocking-controls > button.navigation-continue").ClickAsync();

        // The navigation was continued
        var expectedFinalAbsoluteUri = ToAbsoluteUrl("/router-test/navigation-manager/mytestpath0");
        await Expect(TestInfo).ToHaveTextAsync(expectedFinalAbsoluteUri);

        // The navigation was logged
        await Expect(Page.Locator("#navigation-lock-0 > p.navigation-log > span.navigation-log-entry-0"))
            .ToHaveTextAsync($"Continuing '{expectedFinalAbsoluteUri}'");

        // The "LocationChanged" event was called
        await Expect(LocationChangedCount).ToHaveTextAsync("1");
    }

    // The locks ask the browser to confirm navigations away from the app with its beforeunload dialog. The Selenium suite
    // counted the locks through framework internals, and checked that the URL didn't change; here the dialog shows that a
    // lock applies, and the test dismisses it. The browser only shows it once the user has interacted with the page,
    // which the clicks do.
    [TestMethod]
    [RequiresInteractivity]
    public async Task NavigationLock_CanBlockExternalNavigation()
    {
        await NavigateToNavigationManagerComponentAsync();
        var expectedStartingUri = Page.Url;

        // Add two navigation locks that block external navigations
        await Page.Locator("#add-navigation-lock").ClickAsync();
        await Page.Locator("#add-navigation-lock").ClickAsync();
        await SetConfirmExternalNavigationAsync(0, true);
        await SetConfirmExternalNavigationAsync(1, true);

        await AssertExternalNavigationIsConfirmedAsync();

        // The navigation was canceled and we're on the starting URI
        await Expect(TestInfo).ToHaveTextAsync(expectedStartingUri);

        // Disable external navigation confirmation on one of the navigation locks
        await SetConfirmExternalNavigationAsync(0, false);

        await AssertExternalNavigationIsConfirmedAsync();

        // The navigation was canceled again and we're on the starting URI
        await Expect(TestInfo).ToHaveTextAsync(expectedStartingUri);

        // Disable external navigation confirmation on the other navigation lock
        await SetConfirmExternalNavigationAsync(1, false);

        // The external navigation is not blocked. A dialog would stop it, because Playwright dismisses dialogs that the
        // test doesn't handle.
        await NavigateWithBlazorAsync("about:blank");
        await Expect(Page).ToHaveURLAsync("about:blank");
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task NavigationLock_CanReadHistoryStateEntry_InLocationChangingHandler()
    {
        await NavigateToNavigationManagerComponentAsync();

        // Add a navigation lock that blocks internal navigations
        await Page.Locator("#add-navigation-lock").ClickAsync();

        // Add a history entry
        await Page.Locator("#programmatic-navigation").ClickAsync();

        var expectedInitialUri = ToAbsoluteUrl("/router-test/navigation-manager/some-path-0");
        await Expect(TestInfo).ToHaveTextAsync(expectedInitialUri);

        // Block internal navigations
        await Page.Locator("#navigation-lock-0 > input.block-internal-navigation").ClickAsync();
        await Expect(Page.Locator("#navigation-lock-0 > input.navigation-lock-ready")).ToHaveValueAsync("true");

        // Add another history entry
        await Page.Locator("#programmatic-navigation").ClickAsync();

        // The navigation lock has initiated its "location changing" handler and is displaying navigation controls
        await Expect(Page.Locator("#navigation-lock-0 > div.blocking-controls")).ToBeVisibleAsync();

        // The state was captured in the programmatically-initiated navigation.
        await Expect(Page.Locator("#navigation-lock-0 > div.blocking-controls > span.history-state")).ToHaveTextAsync("State = 'Navigation index 1'");

        // Unblock the navigation
        await Page.Locator("#navigation-lock-0 > div.blocking-controls > button.navigation-continue").ClickAsync();

        // The location reflects what it should be after the navigation completes
        await Expect(TestInfo).ToHaveTextAsync(ToAbsoluteUrl("/router-test/navigation-manager/some-path-1"));

        await Page.GoBackAsync();

        // The state was captured in the browser-initiated navigation.
        await Expect(Page.Locator("#navigation-lock-0 > div.blocking-controls > span.history-state")).ToHaveTextAsync("State = 'Navigation index 0'");

        // Unblock the navigation
        await Page.Locator("#navigation-lock-0 > div.blocking-controls > button.navigation-continue").ClickAsync();

        // The location reflects what it should be after the navigation completes
        await Expect(TestInfo).ToHaveTextAsync(expectedInitialUri);
    }

    [TestMethod]
    [RequiresInteractivity]
    [AllowErrors(ConfigurableNavigationLock.ExceptionMessage)]
    public async Task NavigationLock_CanRenderUIForExceptions_ProgrammaticNavigation()
    {
        await NavigateToNavigationManagerComponentAsync();

        // Add a navigation lock that blocks internal navigations
        await AddNavigationLocksAsync(1, blockInternalNavigation: true);

        var uriBeforeBlockedNavigation = await TestInfo.TextContentAsync();

        await Page.Locator("#programmatic-navigation").ClickAsync();

        await AssertNavigationLockExceptionAsync(uriBeforeBlockedNavigation!);
    }

    [TestMethod]
    [RequiresInteractivity]
    [AllowErrors(ConfigurableNavigationLock.ExceptionMessage)]
    public async Task NavigationLock_CanRenderUIForExceptions_InternalLinkNavigation()
    {
        await NavigateToNavigationManagerComponentAsync();

        // Add a navigation lock that blocks internal navigations
        await AddNavigationLocksAsync(1, blockInternalNavigation: true);

        var uriBeforeBlockedNavigation = await TestInfo.TextContentAsync();

        await Page.Locator("#internal-link-navigation").ClickAsync();

        await AssertNavigationLockExceptionAsync(uriBeforeBlockedNavigation!);
    }

    [TestMethod]
    public async Task CanArriveAtRouteWithExtension()
    {
        // This is an odd test, but it's primarily here to verify routing for routeablecomponentfrompackage isn't available due to
        // some unknown reason
        await ArriveAtAsync("router-test/Default.html");

        await Expect(TestInfo).ToHaveTextAsync("This is the default page.");
        await AssertHighlightedLinksAsync("With extension");
    }

    [TestMethod]
    public async Task ResetsScrollPositionWhenPerformingInternalNavigation_LinkClick()
    {
        await NavigateToScenarioAsync("router-test/LongPage1");
        await Expect(TestInfo).ToHaveTextAsync("This is a long page you can scroll.");
        await ScrollToAsync(500);
        await Page.WaitForFunctionAsync("() => window.scrollY > 300"); // Exact position doesn't matter

        await FollowLinkAsync("Long page 2");
        await Expect(TestInfo).ToHaveTextAsync("This is another long page you can scroll.");
        await WaitForScrollYAsync(0);
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task ResetsScrollPositionWhenPerformingInternalNavigation_ProgrammaticNavigation()
    {
        await NavigateToScenarioAsync("router-test/LongPage1");
        await Expect(TestInfo).ToHaveTextAsync("This is a long page you can scroll.");
        await ScrollToAsync(500);
        await Page.WaitForFunctionAsync("() => window.scrollY > 300"); // Exact position doesn't matter

        await ClickAndWaitForNavigationAsync("#go-to-longpage2", InternalNavigation);
        await Expect(TestInfo).ToHaveTextAsync("This is another long page you can scroll.");
        await WaitForScrollYAsync(0);
    }

    // In the Selenium suite, the page reloaded in full and lost the mounted component. A Blazor Web App refreshes the page
    // with enhanced navigation.
    [TestMethod]
    [RequiresInteractivity]
    public async Task Refresh_FullyReloadsTheCurrentPage()
    {
        await NavigateToNavigationManagerComponentAsync();

        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator("#programmatic-refresh").ClickAsync());

        Assert.AreEqual(
            TestRoot.Configuration.HostingModel is HostingModel.WebApp ? BlazorNavigationKind.Enhanced : BlazorNavigationKind.FullPageLoad,
            navigation.Kind);
        await Expect(Page.Locator("#programmatic-refresh")).ToBeVisibleAsync();
    }

    // The Selenium suite had two facts for two of the cases (ForInternalNavigation_PreventDefaultTarget,
    // ForExternalNavigation_PreventDefaultAncestor) and a theory for the others. Blazor's navigation, and the browser's,
    // only respond to preventDefault, so the test checks that the click was canceled, and that the URL didn't change
    // while the browser handled it; the counter shows that the page is still there, as in the Selenium suite.
    [TestMethod]
    [RequiresInteractivity]
    [DataRow("internal", "target")]
    [DataRow("external", "ancestor")]
    [DataRow("external", "target")]
    [DataRow("external", "descendant")]
    [DataRow("internal", "ancestor")]
    [DataRow("internal", "descendant")]
    public async Task PreventDefault_CanBlockNavigation(string navigationType, string whereToPreventDefault)
    {
        await NavigateToScenarioAsync("router-test/PreventDefaultCases");
        var preventDefaultToggle = Page.Locator($".prevent-default .{whereToPreventDefault}");
        var linkElement = Page.Locator($"#{navigationType}-navigation");
        var counterButton = Page.Locator(".counter-button");
        if (whereToPreventDefault == "descendant")
        {
            // We're testing clicks on the link's descendant element
            linkElement = linkElement.Locator("span");
        }

        // If preventDefault is on, then navigation does not occur. The toggle's render applies preventDefault.
        await Page.RunAndWaitForBlazorEventsAsync(() => preventDefaultToggle.ClickAsync());

        // Records whether the click was canceled once it has reached the window, after Blazor's listeners on the
        // document. The browser and Blazor only navigate for a click that wasn't canceled.
        var click = await Page.EvaluateHandleAsync("""
            () => ({
                defaultPrevented: new Promise(resolve =>
                    window.addEventListener('click', event => resolve(event.defaultPrevented), { once: true })),
            })
            """);
        var initialUrl = Page.Url;
        await linkElement.ClickAsync();
        Assert.IsTrue(await click.EvaluateAsync<bool>("click => click.defaultPrevented"), "The click on the link wasn't canceled.");
        Assert.AreEqual(initialUrl, Page.Url, "The click on the link navigated, although it was canceled.");

        // We check that no navigation occurred by observing that we can still use the counter
        await counterButton.ClickAsync();
        await Expect(counterButton).ToHaveTextAsync("Counter: 1");
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/PreventDefaultCases$"));

        // Now if we toggle preventDefault back off, then navigation will occur
        await Page.RunAndWaitForBlazorEventsAsync(() => preventDefaultToggle.ClickAsync());

        if (navigationType == "external")
        {
            await linkElement.ClickAsync();
            await Expect(Page).ToHaveURLAsync("about:blank");
        }
        else
        {
            var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => linkElement.ClickAsync());
            Assert.AreEqual(InternalNavigation, navigation.Kind);
            await Expect(TestInfo).ToHaveTextAsync("This is another page.");
            await AssertHighlightedLinksAsync("Other", "Other with base-relative URL (matches all)");
        }
    }

    // The Selenium suite's router waited 2 seconds in OnNavigateAsync. Here the navigation waits until the test
    // completes it.
    [TestMethod]
    [RequiresGlobalInteractivity]
    public async Task OnNavigate_CanRenderLoadingFragment()
    {
        await NavigateToOnNavigateCasesAsync();

        await NavigateWithBlazorAsync("/router-test/LongPage1");

        await Expect(Page.Locator("#loading-banner")).ToBeVisibleAsync();
        await Expect(OnNavigateLog).ToHaveTextAsync(["Started router-test/LongPage1"]);

        await Page.Locator("#complete-navigation").ClickAsync();
        await Expect(TestInfo).ToHaveTextAsync("This is a long page you can scroll.");
        await Expect(Page.Locator("#loading-banner")).ToHaveCountAsync(0);
    }

    // The Selenium suite checked that the browser didn't log what the canceled callback logs after 2 seconds. Here the
    // callback records that the token canceled it, so it can't continue.
    [TestMethod]
    [RequiresGlobalInteractivity]
    public async Task OnNavigate_CanCancelCallback()
    {
        await NavigateToOnNavigateCasesAsync();

        // Navigating from one page to another should
        // cancel the previous OnNavigate Task
        await NavigateWithBlazorAsync("/router-test/LongPage2");
        await Expect(OnNavigateLog).ToHaveTextAsync(["Started router-test/LongPage2"]);
        await NavigateWithBlazorAsync("/router-test/LongPage1");
        await Expect(OnNavigateLog).ToHaveTextAsync(["Started router-test/LongPage2", "Canceled router-test/LongPage2", "Started router-test/LongPage1"]);

        await Page.Locator("#complete-navigation").ClickAsync();
        await Expect(OnNavigateLog).ToHaveTextAsync(
            ["Started router-test/LongPage2", "Canceled router-test/LongPage2", "Started router-test/LongPage1", "Completed router-test/LongPage1"]);
        await Expect(TestInfo).ToHaveTextAsync("This is a long page you can scroll.");
    }

    // The router renders the exception, which ends the circuit. The browser acknowledges the render batch that the server
    // sent before the failure, and the server answers that acknowledgment with an error, which the browser logs only if it
    // arrives before the server closes the connection, so the test can't wait for it.
    [TestMethod]
    [RequiresGlobalInteractivity]
    [AllowErrors(OnNavigateScenario.ExceptionMessage)]
    [AllowErrors(CircuitShutDownMessage)]
    public async Task OnNavigate_CanRenderUIForExceptions()
    {
        await NavigateToOnNavigateCasesAsync();

        await NavigateWithBlazorAsync("/router-test/Other");

        await Expect(Page.Locator("#blazor-error-ui")).ToBeVisibleAsync();
        await BrowserConsole.WaitForErrorAsync(OnNavigateScenario.ExceptionMessage);
    }

    // The Selenium suite's callback for this page threw asynchronously like the one above; this one throws before it
    // returns a task, as the test's name says. The circuit ends as above.
    [TestMethod]
    [RequiresGlobalInteractivity]
    [AllowErrors(OnNavigateScenario.ExceptionMessage)]
    [AllowErrors(CircuitShutDownMessage)]
    public async Task OnNavigate_CanRenderUIForSyncExceptions()
    {
        await NavigateToOnNavigateCasesAsync();

        // Should capture exception from synchronously thrown
        await NavigateWithBlazorAsync("/router-test/WithLazyAssembly");

        await Expect(Page.Locator("#blazor-error-ui")).ToBeVisibleAsync();
        await BrowserConsole.WaitForErrorAsync(OnNavigateScenario.ExceptionMessage);
    }

    [TestMethod]
    [RequiresGlobalInteractivity]
    public async Task OnNavigate_DoesNotRenderWhileOnNavigateExecuting()
    {
        await NavigateToOnNavigateCasesAsync();

        // Navigate to a route
        await NavigateWithBlazorAsync("/router-test/WithParameters/name/Abc");
        await Expect(OnNavigateLog).ToHaveTextAsync(["Started router-test/WithParameters/name/Abc"]);

        // Click the button to trigger a re-render. The router renders in the same batch as the count.
        await Page.Locator("#trigger-rerender").ClickAsync();
        await Expect(Page.Locator("#rerender-count")).ToHaveTextAsync("1");

        // Assert that the parameter route didn't render
        await Expect(Page.Locator("#loading-banner")).ToBeVisibleAsync();
        await Expect(TestInfo).ToHaveCountAsync(0);

        // Navigate to another page to cancel the previous `OnNavigateAsync`
        // task and trigger a re-render on its completion
        await NavigateWithBlazorAsync("/router-test/LongPage1");
        await Expect(OnNavigateLog).ToHaveTextAsync(["Started router-test/WithParameters/name/Abc", "Started router-test/LongPage1"]);
        await Page.Locator("#complete-navigation").ClickAsync();

        // Confirm that the route was rendered
        await Expect(TestInfo).ToHaveTextAsync("This is a long page you can scroll.");
    }

    // The Selenium suite navigated with forceLoad and only checked that the error UI stayed hidden.
    [TestMethod]
    [DataRow("router-test/WithParameters/Name/Ñoño ñi/LastName/O'Jkl", "Your full name is Ñoño ñi O'Jkl.")]
    [DataRow("router-test/WithParameters/Name/[Ñoño ñi]/LastName/O'Jkl", "Your full name is [Ñoño ñi] O'Jkl.")]
    [DataRow("router-test/other?abc=Ñoño ñi", "This is another page.")]
    [DataRow("router-test/other?abc=[Ñoño ñi]", "This is another page.")]
    public async Task CanArriveAtPageWithSpecialURL(string relativeUrl, string expectedText)
    {
        await NavigateToScenarioAsync(relativeUrl);

        await Expect(TestInfo).ToHaveTextAsync(expectedText);
        await Expect(Page.Locator("#blazor-error-ui")).ToHaveCSSAsync("display", "none");
    }

    // The interactive router's FocusOnNavigate focuses the page's element after each navigation. The router that renders
    // on the server does it with FocusOnNavigateTest's mechanism.
    [TestMethod]
    [RequiresGlobalInteractivity]
    public async Task FocusOnNavigation_SetsFocusToMatchingElement()
    {
        // Applies focus on initial load
        await NavigateToScenarioAsync("router-test/");
        await Expect(TestInfo).ToBeFocusedAsync();
        await Expect(TestInfo).ToHaveTextAsync("This is the default page.");

        // Updates focus after navigation to regular page
        await FollowLinkAsync("Other");
        await Expect(TestInfo).ToHaveTextAsync("This is another page.");
        await Expect(TestInfo).ToBeFocusedAsync();

        // If there's no matching element, we leave the focus unchanged
        var linkWithoutMatchingElement = Page.Locator("#with-lazy-assembly");
        await Page.RunAndWaitForBlazorNavigationAsync(() => linkWithoutMatchingElement.ClickAsync());
        await Expect(Page.Locator("#use-package-button")).ToBeVisibleAsync();
        await Expect(linkWithoutMatchingElement).ToBeFocusedAsync();

        // No errors from lack of matching element - app still functions
        await FollowLinkAsync("Other");
        await Expect(TestInfo).ToHaveTextAsync("This is another page.");
        await Expect(TestInfo).ToBeFocusedAsync();
    }

    [TestMethod]
    public async Task CanArriveAtQueryStringPageWithNoQuery()
    {
        await NavigateToScenarioAsync("router-test/WithQueryParameters/Abc");

        await Expect(TestInfo).ToHaveTextAsync("Hello Abc .");
        await AssertQueryValuesAsync();
        await AssertHighlightedLinksAsync("With query parameters (none)");
    }

    [TestMethod]
    public async Task CanArriveAtQueryStringPageWithStringQuery()
    {
        await NavigateToScenarioAsync("router-test/WithQueryParameters/Abc?stringvalue=Hello+there#123");

        await Expect(TestInfo).ToHaveTextAsync("Hello Abc .");
        await AssertQueryValuesAsync(stringValue: "Hello there");
        await AssertHighlightedLinksAsync("With query parameters (none)", "With query parameters (passing string value)");
    }

    [TestMethod]
    public async Task CanArriveAtQueryStringPageWithDateTimeQuery()
    {
        var dateTime = new DateTime(2000, 1, 2, 3, 4, 5, 6);
        var dateOnly = new DateOnly(2000, 1, 2);
        var timeOnly = new TimeOnly(3, 4, 5, 6);
        await NavigateToScenarioAsync("router-test/WithQueryParameters/Abc?NullableDateTimeValue=2000-01-02%2003:04:05&NullableDateOnlyValue=2000-01-02&NullableTimeOnlyValue=03:04:05");

        await Expect(TestInfo).ToHaveTextAsync("Hello Abc .");
        await AssertQueryValuesAsync(
            dateTimeValue: dateTime.ToString("hh:mm:ss on yyyy-MM-dd", CultureInfo.InvariantCulture),
            dateOnlyValue: dateOnly.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            timeOnlyValue: timeOnly.ToString("hh:mm:ss", CultureInfo.InvariantCulture));
        await AssertHighlightedLinksAsync("With query parameters (none)", "With query parameters (passing Date Time values)");
    }

    [TestMethod]
    public async Task CanNavigateToQueryStringPageWithNoQuery()
    {
        await NavigateToScenarioAsync("router-test/");

        await FollowLinkAsync("With query parameters (none)");

        await Expect(TestInfo).ToHaveTextAsync("Hello Abc .");
        await AssertQueryValuesAsync();
        await AssertHighlightedLinksAsync("With query parameters (none)");
    }

    // The page keeps its instance while the query changes, which needs an interactive page.
    [TestMethod]
    [RequiresInteractivity]
    public async Task CanNavigateWithinPageWithQueryStrings()
    {
        await NavigateToScenarioAsync("router-test/");

        // Navigate to a page with querystring
        await FollowLinkAsync("With query parameters (passing string value)");

        await Expect(TestInfo).ToHaveTextAsync("Hello Abc .");
        await AssertQueryValuesAsync(stringValue: "Hello there");
        var instanceId = await Page.Locator("#instance-id").TextContentAsync();
        Assert.IsFalse(string.IsNullOrWhiteSpace(instanceId));

        await AssertHighlightedLinksAsync("With query parameters (none)", "With query parameters (passing string value)");

        // We can also navigate to a different query while retaining the same component instance
        await FollowLinkAsync("With IntValue and LongValues");
        await Expect(Page.Locator("#value-QueryInt")).ToHaveTextAsync("123");
        await AssertQueryValuesAsync(intValue: "123", longValues: "3 values (50, 100, -20)");
        await Expect(Page.Locator("#instance-id")).ToHaveTextAsync(instanceId!);
        await AssertHighlightedLinksAsync("With query parameters (none)");

        // We can also click back to go the preceding query while retaining the same component instance
        await GoBackAsync(InternalNavigation);
        await Expect(Page.Locator("#value-QueryInt")).ToHaveTextAsync("0");
        await AssertQueryValuesAsync(stringValue: "Hello there");
        await Expect(Page.Locator("#instance-id")).ToHaveTextAsync(instanceId!);
        await AssertHighlightedLinksAsync("With query parameters (none)", "With query parameters (passing string value)");
    }

    [TestMethod]
    public async Task CanNavigateBetweenDifferentPagesWithQueryStrings()
    {
        await NavigateToScenarioAsync("router-test/");

        // Navigate between pages with the same querystring parameter "l" for LongValues and GuidValue.
        // https://github.com/dotnet/aspnetcore/issues/52483
        await FollowLinkAsync("With query parameters (none)");
        await Expect(TestInfo).ToHaveTextAsync("Hello Abc .");
        await FollowLinkAsync("With IntValue and LongValues");
        await Expect(Page.Locator("#value-LongValues")).ToHaveTextAsync("3 values (50, 100, -20)");
        await FollowLinkAsync("Another page with GuidValue");

        await Expect(Page.Locator("#value-QueryGuid")).ToHaveTextAsync("8b7ae9ee-de22-4dd0-8fa1-b31e66abcc79");
        // Verify that OnParametersSet was only called once.
        await Expect(Page.Locator("#param-set-count")).ToHaveTextAsync("1");

        await FollowLinkAsync("Another page with LongValues");
        await Expect(Page.Locator("#value-LongValues")).ToHaveTextAsync("3 values (50, 100, -20)");

        // We can also click back to go the preceding query while retaining the same component instance.
        await GoBackAsync(InternalNavigation);
        await Expect(Page.Locator("#value-QueryGuid")).ToHaveTextAsync("8b7ae9ee-de22-4dd0-8fa1-b31e66abcc79");
    }

    [TestMethod]
    public Task AnchorWithHrefContainingHashSamePage_ScrollsToElementOnTheSamePage()
        => ClickAndAssertScrolledToElementAsync("#anchor-test1", "/router-test/LongPageWithHash#test1", "test1");

    [TestMethod]
    public Task AnchorWithHrefToSameUrlWithQueryAndHash_ScrollsToElementOnTheSamePage()
        => ClickAndAssertScrolledToElementAsync("#anchor-test1-with-query", "/router-test/LongPageWithHash?color=green&number=123#test1", "test1");

    [TestMethod]
    public Task AnchorWithHrefToSameUrlWithParamAndHash_ScrollsToElementOnTheSamePage()
        => ClickAndAssertScrolledToElementAsync("#anchor-test1-with-param", "/router-test/LongPageWithHash/11#test1", "test1");

    [TestMethod]
    public Task AnchorWithHrefToSameUrlWithParamQueryAndHash_ScrollsToElementOnTheSamePage()
        => ClickAndAssertScrolledToElementAsync("#anchor-test1-with-param-and-query", "/router-test/LongPageWithHash/11?color=green&number=123#test1", "test1");

    [TestMethod]
    public Task AnchorWithHrefContainingHashAnotherPage_NavigatesToPageAndScrollsToElement()
        => ClickAndAssertScrolledToElementAsync("#anchor-test2", "/router-test/LongPageWithHash2#test2", "test2");

    [TestMethod]
    [RequiresInteractivity]
    public Task NavigationManagerNavigateToAnotherUrlWithHash_NavigatesToPageAndScrollsToElement()
        => ClickAndAssertScrolledToElementAsync("#navigate-test2", "/router-test/LongPageWithHash2#test2", "test2");

    [TestMethod]
    [RequiresInteractivity]
    public Task NavigationManagerNavigateToSameUrlWithHash_ScrollsToElementOnTheSamePage()
        => ClickAndAssertScrolledToElementAsync("#navigate-test1", "/router-test/LongPageWithHash#test1", "test1");

    [TestMethod]
    [RequiresInteractivity]
    public Task NavigationManagerNavigateToSameUrlWithQueryAndHash_ScrollsToElementOnTheSamePage()
        => ClickAndAssertScrolledToElementAsync("#navigate-test1-with-query", "/router-test/LongPageWithHash?color=green&number=123#test1", "test1");

    [TestMethod]
    [RequiresInteractivity]
    public Task NavigationManagerNavigateToSameUrlWithParamAndHash_ScrollsToElementOnTheSamePage()
        => ClickAndAssertScrolledToElementAsync("#navigate-test1-with-param", "/router-test/LongPageWithHash/22#test1", "test1");

    [TestMethod]
    [RequiresInteractivity]
    public Task NavigationManagerNavigateToSameUrlWithParamQueryAndHash_ScrollsToElementOnTheSamePage()
        => ClickAndAssertScrolledToElementAsync("#navigate-test1-with-param-and-query", "/router-test/LongPageWithHash/22?color=green&number=123#test1", "test1");

    [TestMethod]
    [RequiresInteractivity]
    public async Task ClickOnAnchorInsideSVGElementGetsIntercepted()
    {
        await NavigateToScenarioAsync("router-test/");
        await FollowLinkAsync("Anchor inside SVG Element");

        await Expect(LocationChangedCount).ToHaveTextAsync("0");

        await Page.Locator("#svg-link").ClickAsync();

        // If the click was intercepted then LocationChanged works
        await Expect(LocationChangedCount).ToHaveTextAsync("1");
    }

    private ILocator LocationChangedCount => Page.Locator("#location-changed-count");

    private ILocator OnNavigateLog => Page.Locator("#on-navigate-log > li");

    private ILocator Link(string text) => Page.GetByRole(AriaRole.Link, new() { Name = text, Exact = true });

    private async Task FollowLinkAsync(string linkText, BlazorNavigationKind? expectedKind = null)
    {
        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => Link(linkText).ClickAsync());
        Assert.AreEqual(expectedKind ?? InternalNavigation, navigation.Kind, $"The kind of the navigation of the link '{linkText}'.");
    }

    // The link goes to a static file. An interactive router doesn't find a page for it and loads it in full, and
    // enhanced navigation loads it in full because it doesn't come from Blazor. The interactive router changes the URL
    // first, so RunAndWaitForBlazorNavigationAsync can report a navigation within the document before the page loads;
    // the static file's content shows that the browser loaded it.
    private async Task FollowLinkToNotAComponentAsync()
    {
        await Link("Not a component").ClickAsync();
        await Expect(TestInfo).ToHaveTextAsync("Not a component!");
        await Expect(Page.Locator("#e2e-renderer")).ToHaveCountAsync(0);
    }

    // The standalone and WebView hosts answer requests for paths that look like files, such as "Default.html" or
    // "-2.33333", with 404 instead of the app, like the hosts of such apps. There the test loads the app and navigates
    // to the URL within the app, as the Selenium suite did.
    private async Task ArriveAtAsync(string relativeUrl)
    {
        var lastSegment = relativeUrl.Split('?', '#')[0].Split('/')[^1];
        if (TestRoot.Configuration.HostingModel is HostingModel.WebApp || !lastSegment.Contains('.'))
        {
            await NavigateToScenarioAsync(relativeUrl);
            return;
        }

        await NavigateToScenarioAsync("router-test/");
        await Page.RunAndWaitForBlazorNavigationAsync(() => NavigateWithBlazorAsync("/" + relativeUrl));
    }

    private async Task ClickAndWaitForNavigationAsync(string selector, BlazorNavigationKind expectedKind)
    {
        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator(selector).ClickAsync());
        Assert.AreEqual(expectedKind, navigation.Kind, $"The kind of the navigation of '{selector}'.");
    }

    private async Task GoBackAsync(BlazorNavigationKind expectedKind)
    {
        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => Page.GoBackAsync());
        Assert.AreEqual(expectedKind, navigation.Kind, "The kind of the navigation back.");
    }

    // Blazor's JavaScript API, which navigates like NavigationManager.NavigateTo. The Selenium suite used it to set the
    // URL.
    private Task NavigateWithBlazorAsync(string url)
        => Page.EvaluateAsync("url => Blazor.navigateTo(url)", url);

    private string ToAbsoluteUrl(string rootRelativeUrl) => new Uri(new Uri(Page.Url), rootRelativeUrl).AbsoluteUri;

    private Task AssertHighlightedLinksAsync(params string[] linkTexts)
        => linkTexts.Length == 0
            ? Expect(Page.Locator("a.active")).ToHaveCountAsync(0)
            : Expect(Page.Locator("a.active")).ToHaveTextAsync(linkTexts);

    private async Task NavigateToProgrammaticNavigationCasesAsync()
    {
        await NavigateToScenarioAsync("router-test/");
        await FollowLinkAsync("Programmatic navigation cases");
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/ProgrammaticNavigationCases$"));
        await Expect(TestInfo).ToContainTextAsync("programmatic navigation");
    }

    // The page navigates within the document once it has enabled navigation interception.
    private async Task NavigateToNavigationManagerComponentAsync()
    {
        await NavigateToScenarioAsync("router-test/navigation-manager/");
        await Expect(Page.Locator("#navigation-interception-enabled")).ToBeVisibleAsync();
    }

    private async Task NavigateToOnNavigateCasesAsync()
    {
        await NavigateToScenarioAsync("router-test/on-navigate");
        await Expect(Page.Locator("#on-navigate-status")).ToBeVisibleAsync();
    }

    // Adds navigation locks and waits until they apply to the browser's navigations.
    private async Task AddNavigationLocksAsync(int count, bool blockInternalNavigation)
    {
        for (var i = 0; i < count; i++)
        {
            await Page.Locator("#add-navigation-lock").ClickAsync();
        }

        if (blockInternalNavigation)
        {
            for (var i = 0; i < count; i++)
            {
                await Page.Locator($"#navigation-lock-{i} > input.block-internal-navigation").ClickAsync();
            }

            for (var i = 0; i < count; i++)
            {
                await Expect(Page.Locator($"#navigation-lock-{i} > input.navigation-lock-ready")).ToHaveValueAsync("true");
            }
        }
    }

    private async Task SetConfirmExternalNavigationAsync(int lockIndex, bool confirm)
    {
        await Page.Locator($"#navigation-lock-{lockIndex} > input.confirm-external-navigation").SetCheckedAsync(confirm);
        await Expect(Page.Locator($"#navigation-lock-{lockIndex} > input.external-navigation-lock-ready")).ToHaveValueAsync(confirm ? "true" : "false");
    }

    // The page waits for the dialog, so the navigation's script finishes once the test has dismissed it.
    private async Task AssertExternalNavigationIsConfirmedAsync()
    {
        var dialogShown = new TaskCompletionSource<IDialog>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnDialog(object? sender, IDialog dialog) => dialogShown.TrySetResult(dialog);
        Page.Dialog += OnDialog;
        try
        {
            var navigation = NavigateWithBlazorAsync("about:blank");
            var dialog = await dialogShown.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.AreEqual(DialogType.BeforeUnload, dialog.Type);
            await dialog.DismissAsync();
            await navigation;
        }
        finally
        {
            Page.Dialog -= OnDialog;
        }
    }

    // Server and WebView treat an exception in a location changing handler as unhandled, which shows the error UI.
    // WebAssembly logs the exception and continues. The Selenium suite only checked that the error UI element existed,
    // which it always does.
    private async Task AssertNavigationLockExceptionAsync(string uriBeforeBlockedNavigation)
    {
        // The navigation lock has initiated its "location changing" handler and is displaying navigation controls
        await Expect(Page.Locator("#navigation-lock-0 > div.blocking-controls")).ToBeVisibleAsync();

        // The location was reverted to what it was before the navigation started
        await Expect(TestInfo).ToHaveTextAsync(uriBeforeBlockedNavigation);

        // Throw an exception for the current navigation
        await Page.Locator("#navigation-lock-0 > div.blocking-controls > button.navigation-throw-exception").ClickAsync();

        await BrowserConsole.WaitForErrorAsync(ConfigurableNavigationLock.ExceptionMessage);
        if (TestRoot.Configuration.PageRendererName != "WebAssembly")
        {
            // The exception shows up in the UI
            await Expect(Page.Locator("#blazor-error-ui")).ToBeVisibleAsync();
        }
    }

    private async Task AssertQueryValuesAsync(
        string intValue = "0",
        string dateTimeValue = "",
        string dateOnlyValue = "",
        string timeOnlyValue = "",
        string stringValue = "",
        string longValues = "0 values ()")
    {
        await Expect(Page.Locator("#value-QueryInt")).ToHaveTextAsync(intValue);
        await Expect(Page.Locator("#value-nested-QueryInt")).ToHaveTextAsync(intValue);
        await Expect(Page.Locator("#value-NullableDateTimeValue")).ToHaveTextAsync(dateTimeValue);
        await Expect(Page.Locator("#value-NullableDateOnlyValue")).ToHaveTextAsync(dateOnlyValue);
        await Expect(Page.Locator("#value-NullableTimeOnlyValue")).ToHaveTextAsync(timeOnlyValue);
        await Expect(Page.Locator("#value-StringValue")).ToHaveTextAsync(stringValue);
        await Expect(Page.Locator("#value-LongValues")).ToHaveTextAsync(longValues);
        await Expect(Page.Locator("#value-nested-LongValues")).ToHaveTextAsync(longValues);
    }

    private Task ScrollToAsync(int y) => Page.EvaluateAsync("y => window.scrollTo(0, y)", y);

    private Task<int> GetScrollYAsync() => Page.EvaluateAsync<int>("() => Math.round(window.scrollY)");

    private Task WaitForScrollYAsync(int y) => Page.WaitForFunctionAsync("y => Math.abs(window.scrollY - y) < 1", y);

    // Clicks a link or button of LongPageWithHash. The URL changes, and the page scrolls the element to the top. The
    // element is far below the top of its page, so it's only in the viewport once the page has scrolled to it.
    private async Task ClickAndAssertScrolledToElementAsync(string selector, string expectedRootRelativeUrl, string elementId)
    {
        await NavigateToScenarioAsync("router-test/");
        await FollowLinkAsync("Long page with hash");
        await Expect(Page.Locator("#test1")).Not.ToBeInViewportAsync();

        await Page.Locator(selector).ClickAsync();

        await Expect(Page).ToHaveURLAsync(ToAbsoluteUrl(expectedRootRelativeUrl));
        await Expect(Page.Locator($"#{elementId}")).ToBeInViewportAsync();
        await Page.WaitForFunctionAsync(
            "id => Math.abs(document.getElementById(id).getBoundingClientRect().top) < 1",
            elementId);
    }
}
