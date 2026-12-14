// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The scroll position after an enhanced navigation is the same as after the browser's own navigation, which the rows
// with the 'ssr.disableDomPreservation' start option use instead. The pages are interactive Server pages, excluded from
// interactive routing. Their content streams with the app's own streaming control, which continues each response at
// once, so that every page load streams: with server locks, a released lock stays released for the test.
//
// During enhanced navigation, the page records each window.scrollTo call with the page that the document showed at the
// time, to check that Blazor resets the scroll only after it has updated the document.
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
public partial class EnhancedNavigationScrollTest : ScenarioTest
{
    private const string FragmentId = "some-content";

    // Programmatic navigation needs enhanced navigation, so there are no rows for it without.
    [TestMethod]
    [DataRow(false, true, false)]
    [DataRow(false, false, false)]
    [DataRow(true, false, false)]
    [DataRow(true, true, false)]
    [DataRow(false, false, true)]
    [DataRow(true, false, true)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(disableDomPreservation))]
    public async Task ScrollsToTopOrFragmentOnNavigation(bool enableStreaming, bool disableDomPreservation, bool programmaticNavigation)
    {
        var expectedKind = disableDomPreservation ? BlazorNavigationKind.FullPageLoad : BlazorNavigationKind.Enhanced;
        var buttonKeyword = programmaticNavigation ? "-programmatic" : "";
        var navigateButton = Page.Locator($"#do{buttonKeyword}-navigation");
        await GoToLandingPageAsync(enableStreaming);
        if (!disableDomPreservation)
        {
            await RecordScrollCallsAsync();
        }

        // Landing page: scroll down to the button, and go to the next page, which shows its top.
        await SetScrollYAsync(await GetPositionAsync(navigateButton));
        await NavigateAsync(() => navigateButton.ClickAsync(), expectedKind, "Scroll tests next page");
        await AssertNoScrollBeforeDocumentUpdateAsync("next");
        Assert.AreEqual(0, await GetScrollYAsync());
        var fragmentPosition = await GetPositionAsync(Page.Locator($"#{FragmentId}"));

        // Next page: go back to the landing page.
        await NavigateAsync(() => navigateButton.ClickAsync(), expectedKind, "Scroll tests landing page");
        await AssertNoScrollBeforeDocumentUpdateAsync("landing");

        // Landing page: go to the fragment of the next page, which shows the fragment.
        await NavigateAsync(
            () => Page.Locator($"#do{buttonKeyword}-navigation-with-fragment").ClickAsync(),
            expectedKind,
            "Scroll tests next page");
        await AssertNoScrollBeforeDocumentUpdateAsync("next", expectReset: false);
        await AssertScrollYAsync(fragmentPosition, tolerance: 0);
    }

    // Programmatic navigation needs enhanced navigation, so there are no rows for it without.
    [TestMethod]
    [DataRow(false, true, false)]
    [DataRow(false, false, false)]
    [DataRow(true, false, false)]
    [DataRow(true, true, false)]
    [DataRow(false, false, true)]
    [DataRow(true, false, true)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(disableDomPreservation))]
    public async Task RestoresScrollPositionOnBackAndForward(bool enableStreaming, bool disableDomPreservation, bool programmaticNavigation)
    {
        var expectedKind = disableDomPreservation ? BlazorNavigationKind.FullPageLoad : BlazorNavigationKind.Enhanced;

        // The browser can restore a scroll position one pixel lower after a page load.
        var tolerance = disableDomPreservation ? 1 : 0;
        var navigateButton = Page.Locator(programmaticNavigation ? "#do-programmatic-navigation" : "#do-navigation");
        await GoToLandingPageAsync(enableStreaming);

        // Landing page: scroll to position 1, and go to the next page.
        var landingPosition1 = await GetPositionAsync(navigateButton) - 100;
        await SetScrollYAsync(landingPosition1);
        await NavigateAsync(() => navigateButton.ClickAsync(), expectedKind, "Scroll tests next page");

        // Next page: scroll to position 1, and go to the landing page.
        var nextPosition1 = await GetPositionAsync(navigateButton) - 100;
        Assert.AreNotEqual(landingPosition1, nextPosition1);
        await SetScrollYAsync(nextPosition1);
        await NavigateAsync(() => navigateButton.ClickAsync(), expectedKind, "Scroll tests landing page");

        // Landing page: scroll to position 2, and go back to the next page, at its position 1.
        const int landingPosition2 = 500;
        await SetScrollYAsync(landingPosition2);
        await NavigateAsync(() => Page.GoBackAsync(), expectedKind, "Scroll tests next page");
        await AssertScrollYAsync(nextPosition1, tolerance);

        // Next page: scroll to position 2, and go back to the landing page, at its position 1.
        const int nextPosition2 = 600;
        await SetScrollYAsync(nextPosition2);
        await NavigateAsync(() => Page.GoBackAsync(), expectedKind, "Scroll tests landing page");
        await AssertScrollYAsync(landingPosition1, tolerance);

        // Landing page: scroll to position 3, and go forward to the next page, at its position 2.
        await SetScrollYAsync(700);
        await NavigateAsync(() => Page.GoForwardAsync(), expectedKind, "Scroll tests next page");
        await AssertScrollYAsync(nextPosition2, tolerance);

        // Next page: go forward to the landing page, at its position 2.
        await NavigateAsync(() => Page.GoForwardAsync(), expectedKind, "Scroll tests landing page");
        await AssertScrollYAsync(landingPosition2, tolerance);
    }

    private async Task GoToLandingPageAsync(bool enableStreaming)
    {
        await NavigateToScenarioAsync(enableStreaming ? "enhanced-nav/scroll-test" : "enhanced-nav/scroll-test-no-streaming");
        await Expect(Page.Locator("#test-info-1")).ToHaveTextAsync("Scroll tests landing page");
        await Expect(Page.Locator($"#{FragmentId}")).ToBeVisibleAsync();
    }

    // Navigates, and waits until the page has its streamed content, and its Server component is interactive.
    private async Task NavigateAsync(Func<Task> action, BlazorNavigationKind expectedKind, string expectedHeading)
    {
        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(action);
        Assert.AreEqual(expectedKind, navigation.Kind, $"Navigation to {navigation.Url}");
        await Expect(Page.Locator("h1")).ToHaveTextAsync(expectedHeading);
        await Expect(Page.Locator($"#{FragmentId}")).ToBeVisibleAsync();
    }

    // Records each window.scrollTo call with the page that the document shows at the time. Blazor resets the scroll
    // position with window.scrollTo. The recording lasts while enhanced navigation keeps the document.
    private Task RecordScrollCallsAsync() => Page.EvaluateAsync("""
        () => {
          const scrollTo = window.scrollTo.bind(window);
          const currentPage = () =>
            document.getElementById('test-info-1')?.textContent === 'Scroll tests landing page' ? 'landing'
              : document.getElementById('test-info-2')?.textContent === 'Scroll tests next page' ? 'next'
              : 'other';
          window.scrollCalls = [];
          window.scrollTo = (...args) => {
            window.scrollCalls.push(currentPage());
            return scrollTo(...args);
          };
        }
        """);

    // Checks the scroll calls since the last check, when the test records them. Blazor resets the scroll position after
    // an enhanced navigation to another page, unless the URL has a fragment, which it scrolls to instead.
    private async Task AssertNoScrollBeforeDocumentUpdateAsync(string expectedPage, bool expectReset = true)
    {
        var pages = await Page.EvaluateAsync<string[]?>("""
            () => {
              const calls = window.scrollCalls;
              window.scrollCalls = calls && [];
              return calls ?? null;
            }
            """);
        if (pages is null)
        {
            return;
        }

        if (expectReset)
        {
            Assert.IsTrue(pages.Length > 0, "Blazor didn't reset the scroll position.");
        }

        var otherPages = pages.Where(page => page != expectedPage).ToArray();
        Assert.AreEqual(
            0,
            otherPages.Length,
            $"Blazor scrolled while the document showed another page than '{expectedPage}': {string.Join(", ", pages)}.");
    }

    // The document position of the element's top.
    private Task<int> GetPositionAsync(ILocator locator)
        => locator.EvaluateAsync<int>("element => Math.round(element.getBoundingClientRect().top + window.scrollY)");

    private Task<int> GetScrollYAsync() => Page.EvaluateAsync<int>("() => Math.round(window.scrollY)");

    // Scrolls without window.scrollTo, which the page records.
    private async Task SetScrollYAsync(int y)
    {
        await Page.EvaluateAsync("y => { document.scrollingElement.scrollTop = y; }", y);
        Assert.AreEqual(y, await GetScrollYAsync());
    }

    // The browser and Blazor can restore a scroll position after the navigation ends, so wait for it.
    private async Task AssertScrollYAsync(int expected, int tolerance)
    {
        try
        {
            await Page.WaitForFunctionAsync(
                "([expected, tolerance]) => Math.abs(Math.round(window.scrollY) - expected) <= tolerance",
                new[] { expected, tolerance });
        }
        catch (TimeoutException)
        {
            Assert.Fail($"Expected the scroll position {expected} (±{tolerance}), but it's {await GetScrollYAsync()}.");
        }
    }
}
