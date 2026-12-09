// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Converted from the Selenium test by a script (convert-generic.py, see the migration log), then fixed by hand.
[UITest]
[RequiresStaticRendering]
public partial class QuickGridNoInteractivityTest : ScenarioTest
{
    [TestMethod]
    public async Task PaginatorLinkLoadsCorrectPage()
    {
        await NavigateToScenarioAsync("quickgrid?page=3");

        await Expect(Page.Locator(".first-paginator .paginator nav > div > strong:nth-child(1)")).ToHaveTextAsync("3");
    }

    [TestMethod]
    public async Task PaginatorGoPreviousFromSecondPage()
    {
        await NavigateToScenarioAsync("quickgrid");

        await Page.Locator(".first-paginator .go-next").First.ClickAsync();
        await Expect(Page.Locator(".first-paginator .paginator nav > div > strong:nth-child(1)")).ToHaveTextAsync("2");

        await Page.Locator(".first-paginator .go-previous").First.ClickAsync();
        await Expect(Page.Locator(".first-paginator .paginator nav > div > strong:nth-child(1)")).ToHaveTextAsync("1");
    }

    [TestMethod]
    public async Task PaginatorNavigationLinksDisabledCorrectly()
    {
        await NavigateToScenarioAsync("quickgrid");

        await AssertPaginatorBoundaryStateAsync(canGoBack: false, canGoForwards: true);

        await Page.Locator(".first-paginator .go-last").First.ClickAsync();
        await Expect(Page.Locator(".first-paginator .paginator nav > div > strong:nth-child(1)")).ToHaveTextAsync("5");

        await AssertPaginatorBoundaryStateAsync(canGoBack: true, canGoForwards: false);
    }

    [TestMethod]
    public async Task PaginatorOutOfRangePageClampsToLastPage()
    {
        await NavigateToScenarioAsync("quickgrid?page=999");

        await Expect(Page.Locator(".first-paginator .paginator nav > div > strong:nth-child(1)")).ToHaveTextAsync("5");
    }

    [TestMethod]
    public async Task PaginatorInvalidPageValueDefaultsToFirstPage()
    {
        await NavigateToScenarioAsync("quickgrid?page=abc");

        await Expect(Page.Locator(".first-paginator .paginator nav > div > strong:nth-child(1)")).ToHaveTextAsync("1");
    }

    [TestMethod]
    public async Task DualPaginatorsNavigatesAndBothUpdate()
    {
        await NavigateToScenarioAsync("quickgrid");

        await Expect(Page.Locator(".third-top-paginator .paginator nav > div > strong:nth-child(1)")).ToHaveTextAsync("1");
        await Expect(Page.Locator(".third-bottom-paginator .paginator nav > div > strong:nth-child(1)")).ToHaveTextAsync("1");

        await Page.Locator(".third-top-paginator .go-next").First.ClickAsync();

        await Expect(Page.Locator(".third-top-paginator .paginator nav > div > strong:nth-child(1)")).ToHaveTextAsync("2");
        await Expect(Page.Locator(".third-bottom-paginator .paginator nav > div > strong:nth-child(1)")).ToHaveTextAsync("2");
    }

    private const string FirstCurrentPage = ".first-paginator .paginator nav > div > strong:nth-child(1)";

    [TestMethod]
    public async Task PaginatorDisplaysCorrectItemCount()
    {
        await NavigateToScenarioAsync("quickgrid");

        var paginator = Page.Locator(".first-paginator .paginator");
        await Expect(paginator.Locator("div > strong").First).ToHaveTextAsync("43");
        await Expect(paginator.Locator("nav > div > strong:nth-child(1)")).ToHaveTextAsync("1");
        await Expect(paginator.Locator("nav > div > strong:nth-child(2)")).ToHaveTextAsync("5");
        await Expect(paginator.Locator("nav")).ToHaveAccessibleNameAsync("Pagination");
    }

    [TestMethod]
    public async Task PaginatorGoNextShowsNextPage()
    {
        await NavigateToScenarioAsync("quickgrid");

        await Page.Locator(".first-paginator .go-next").ClickAsync();

        await Expect(Page.Locator(FirstCurrentPage)).ToHaveTextAsync("2");
        await Expect(Page).ToHaveURLAsync(new Regex("page=2"));
        await Expect(Page.Locator("#grid .quickgrid tbody > tr")).ToHaveCountAsync(10);
    }

    [TestMethod]
    public async Task MultiplePaginatorsWorkIndependently()
    {
        await NavigateToScenarioAsync("quickgrid");

        await Page.Locator(".second-paginator .go-next").ClickAsync();

        await Expect(Page.Locator(".second-paginator .paginator nav > div > strong:nth-child(1)")).ToHaveTextAsync("2");
        await Expect(Page.Locator(FirstCurrentPage)).ToHaveTextAsync("1");
        await Expect(Page.Locator("#grid .quickgrid tbody > tr")).ToHaveCountAsync(10);
        await Expect(Page.Locator("#grid2 .quickgrid tbody > tr")).ToHaveCountAsync(5);
    }

    [TestMethod]
    public async Task CanColumnSortByInt()
    {
        await NavigateToScenarioAsync("quickgrid");
        var firstRow = Page.Locator("#grid table tbody > tr:nth-child(1)");

        await Page.Locator("#grid table thead > tr > th:nth-child(1) a.col-title").ClickAsync();
        await Expect(firstRow.Locator("td:nth-child(1)")).ToHaveTextAsync("10895");
        await Expect(Page).ToHaveURLAsync(new Regex("sort=PersonId"));
        await Expect(Page).ToHaveURLAsync(new Regex("direction=asc"));

        await Page.Locator("#grid table thead > tr > th:nth-child(1) a.col-title").ClickAsync();
        await Expect(firstRow.Locator("td:nth-child(1)")).ToHaveTextAsync("12381");
        await Expect(Page).ToHaveURLAsync(new Regex("sort=PersonId"));
        await Expect(Page).ToHaveURLAsync(new Regex("direction=desc"));
        await Expect(firstRow.Locator("td:nth-child(2)")).ToHaveTextAsync("Matti");
        await Expect(firstRow.Locator("td:nth-child(3)")).ToHaveTextAsync("Karttunen");
        await Expect(firstRow.Locator("td:nth-child(4)")).ToHaveTextAsync("1981-06-04");
    }

    [TestMethod]
    public async Task SortLinkLoadsCorrectOrder()
    {
        await NavigateToScenarioAsync("quickgrid?sort=PersonId&direction=desc");

        await Expect(Page.Locator("#grid table tbody > tr:nth-child(1) > td:nth-child(1)")).ToHaveTextAsync("12381");
        await Expect(Page.Locator("#grid table tbody > tr:nth-child(1) > td:nth-child(2)")).ToHaveTextAsync("Matti");
    }

    [TestMethod]
    public async Task SortNavigationWithPagination()
    {
        await NavigateToScenarioAsync("quickgrid?page=2");
        await Expect(Page.Locator(FirstCurrentPage)).ToHaveTextAsync("2");

        await Page.Locator("#grid table thead > tr > th:nth-child(1) a.col-title").ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex("sort=PersonId"));
        await Expect(Page).ToHaveURLAsync(new Regex("direction=asc"));
        await Expect(Page.Locator("#grid table tbody > tr:nth-child(1)")).ToBeAttachedAsync();
    }

    [TestMethod]
    public async Task TwoGridsSortIndependently()
    {
        await NavigateToScenarioAsync("quickgrid");
        var firstGridFirstId = Page.Locator("#grid table tbody > tr:nth-child(1) > td:nth-child(1)");
        var secondGridFirstName = Page.Locator("#grid2 table tbody > tr:nth-child(1) > td:nth-child(2)");

        await Page.Locator("#grid table thead > tr > th:nth-child(1) a.col-title").ClickAsync();
        await Expect(firstGridFirstId).ToHaveTextAsync("10895");

        await Page.Locator("#grid2 table thead > tr > th:nth-child(2) a.col-title").ClickAsync();
        await Expect(secondGridFirstName).ToHaveTextAsync("Bangalore");
        await Expect(firstGridFirstId).ToHaveTextAsync("10895");
        await Expect(Page).ToHaveURLAsync(new Regex("sort=PersonId"));
        await Expect(Page).ToHaveURLAsync(new Regex("direction=asc"));
        await Expect(Page).ToHaveURLAsync(new Regex("QuickGrid2_sort=Name"));
        await Expect(Page).ToHaveURLAsync(new Regex("QuickGrid2_direction=asc"));

        await Page.Locator("#grid2 table thead > tr > th:nth-child(2) a.col-title").ClickAsync();
        await Expect(secondGridFirstName).ToHaveTextAsync("Tokyo");
        await Expect(firstGridFirstId).ToHaveTextAsync("10895");
        await Expect(Page).ToHaveURLAsync(new Regex("sort=PersonId"));
        await Expect(Page).ToHaveURLAsync(new Regex("direction=asc"));
        await Expect(Page).ToHaveURLAsync(new Regex("QuickGrid2_sort=Name"));
        await Expect(Page).ToHaveURLAsync(new Regex("QuickGrid2_direction=desc"));
    }

    private async Task AssertPaginatorBoundaryStateAsync(bool canGoBack, bool canGoForwards)
    {
        await AssertControlStateAsync(".first-paginator .go-first", disabled: !canGoBack);
        await AssertControlStateAsync(".first-paginator .go-previous", disabled: !canGoBack);
        await AssertControlStateAsync(".first-paginator .go-next", disabled: !canGoForwards);
        await AssertControlStateAsync(".first-paginator .go-last", disabled: !canGoForwards);

        async Task AssertControlStateAsync(string selector, bool disabled)
        {
            var control = Page.Locator(selector);
            await Expect(control).ToHaveAttributeAsync("href", new Regex(".*"));
            await Expect(control).ToHaveAttributeAsync("aria-disabled", disabled ? "true" : "false");
            if (disabled)
            {
                await Expect(control).ToHaveAttributeAsync("tabindex", "-1");
            }
            else
            {
                Assert.IsNull(await control.GetAttributeAsync("tabindex"));
            }
        }
    }
}