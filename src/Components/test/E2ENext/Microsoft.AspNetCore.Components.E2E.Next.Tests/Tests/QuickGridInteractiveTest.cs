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
[RequiresInteractivity]
public partial class QuickGridInteractiveTest : ScenarioTest
{
    [TestMethod]
    public async Task CanColumnSortByInt()
    {
        await NavigateToScenarioAsync("quickgrid-interactive");
        await Expect(Page.Locator("#grid > table").First).ToBeAttachedAsync();

        // Click to sort ascending, wait for result
        await Page.Locator("#grid > table thead > tr > th:nth-child(1) > div > a").First.ClickAsync();
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).ToHaveTextAsync("10895");
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("sort=PersonId")));
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("direction=asc")));

        // Click again to sort descending
        await Page.Locator("#grid > table thead > tr > th:nth-child(1) > div > a").First.ClickAsync();

        //Compare first row to expected result
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).ToHaveTextAsync("12381");
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(2)")).ToHaveTextAsync("Matti");
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(3)")).ToHaveTextAsync("Karttunen");
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(4)")).ToHaveTextAsync("1981-06-04");
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("sort=PersonId")));
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("direction=desc")));
    }

    [TestMethod]
    public async Task CanColumnSortByString()
    {
        await NavigateToScenarioAsync("quickgrid-interactive");
        await Expect(Page.Locator("#grid > table").First).ToBeAttachedAsync();

        // Click to sort ascending, wait for result
        await Page.Locator("#grid > table thead > tr > th:nth-child(2) > div > a.col-title").First.ClickAsync();
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).ToHaveTextAsync("12372");
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("sort=FirstName")));
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("direction=asc")));

        // Click again to sort descending
        await Page.Locator("#grid > table thead > tr > th:nth-child(2) > div > a.col-title").First.ClickAsync();

        //Compare first row to expected result
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).ToHaveTextAsync("12379");
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(2)")).ToHaveTextAsync("Zbyszek");
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(3)")).ToHaveTextAsync("Piestrzeniewicz");
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(4)")).ToHaveTextAsync("1981-04-02");
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("sort=FirstName")));
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("direction=desc")));
    }

    [TestMethod]
    public async Task CanColumnSortByDateOnly()
    {
        await NavigateToScenarioAsync("quickgrid-interactive");
        await Expect(Page.Locator("#grid > table").First).ToBeAttachedAsync();

        // Click to sort ascending, wait for result
        await Page.Locator("#grid > table thead > tr > th:nth-child(4) > div > a").First.ClickAsync();
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).ToHaveTextAsync("11205");
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("sort=BirthDate")));
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("direction=asc")));

        // Click again to sort descending
        await Page.Locator("#grid > table thead > tr > th:nth-child(4) > div > a").First.ClickAsync();

        //Compare first row to expected result
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).ToHaveTextAsync("12364");
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(2)")).ToHaveTextAsync("Paolo");
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(3)")).ToHaveTextAsync("Accorti");
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(4)")).ToHaveTextAsync("2018-05-18");
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("sort=BirthDate")));
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("direction=desc")));
    }

    [TestMethod]
    public async Task PaginatorCorrectItemsPerPage()
    {
        await NavigateToScenarioAsync("quickgrid-interactive");
        await Expect(Page.Locator("#grid > table").First).ToBeAttachedAsync();

        await Expect(Page.Locator("#grid .quickgrid tbody tr")).ToHaveCountAsync(10);

        await Page.Locator(".first-paginator .go-next").First.ClickAsync();

        await Expect(Page.Locator(".first-paginator .paginator nav > div > strong:nth-child(1)")).ToHaveTextAsync("2");
        await Expect(Page.Locator("#grid .quickgrid tbody tr")).ToHaveCountAsync(10);
    }

    [TestMethod]
    public async Task PaginatorNavigationHasAccessibleName()
    {
        await NavigateToScenarioAsync("quickgrid-interactive");

        await Expect(Page.Locator(".first-paginator .paginator nav")).ToHaveAccessibleNameAsync("Pagination");
        await Expect(Page.Locator(".top-paginator .paginator nav")).ToHaveAccessibleNameAsync("Pagination");
        await Expect(Page.Locator(".bottom-paginator .paginator nav")).ToHaveAccessibleNameAsync("People pages");

        await Page.Locator("#toggle-paginator-labelledby").First.ClickAsync();

        await Expect(Page.Locator(".bottom-paginator .paginator nav")).ToHaveAccessibleNameAsync("More people pages");

        await Page.Locator("#toggle-paginator-labelledby").First.ClickAsync();

        await Expect(Page.Locator(".bottom-paginator .paginator nav")).ToHaveAccessibleNameAsync("People pages");
    }

    [TestMethod]
    public async Task DualPaginatorsNavigatesAndBothUpdate()
    {
        await NavigateToScenarioAsync("quickgrid-interactive");
        await Expect(Page.Locator("#grid2 > table").First).ToBeAttachedAsync();

        await Expect(Page.Locator(".top-paginator .paginator nav > div > strong:nth-child(1)")).ToHaveTextAsync("1");
        await Expect(Page.Locator(".bottom-paginator .paginator nav > div > strong:nth-child(1)")).ToHaveTextAsync("1");

        await Page.Locator(".top-paginator .go-next").First.ClickAsync();

        await Expect(Page.Locator(".top-paginator .paginator nav > div > strong:nth-child(1)")).ToHaveTextAsync("2");
        await Expect(Page.Locator(".bottom-paginator .paginator nav > div > strong:nth-child(1)")).ToHaveTextAsync("2");
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("people_page=2")));
    }

    [TestMethod]
    public async Task TwoGridsSortIndependently()
    {
        await NavigateToScenarioAsync("quickgrid-interactive");
        await Expect(Page.Locator("#grid > table").First).ToBeAttachedAsync();
        await Expect(Page.Locator("#grid2 > table").First).ToBeAttachedAsync();

        // Sort first grid by PersonId ascending
        await Page.Locator("#grid > table thead > tr > th:nth-child(1) > div > a").First.ClickAsync();
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).ToHaveTextAsync("10895");

        // Sort second grid by FirstName ascending (uses QueryParameterNameOptions with "people_" prefix)
        await Page.Locator("#grid2 > table thead > tr > th:nth-child(2) > div > a.col-title").First.ClickAsync();
        await Expect(Page.Locator("#grid2 > table tbody > tr:nth-child(1) > td:nth-child(1)")).ToHaveTextAsync("12372");

        // First grid should remain sorted
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).ToHaveTextAsync("10895");

        // Verify URL contains both unprefixed and prefixed sort parameters
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("sort=PersonId")));
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("direction=asc")));
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("people_sort=FirstName")));
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("people_direction=asc")));
    }

    [TestMethod]
    // The ErrorBoundary logs the exception that the test causes, as an error in the browser console with WebAssembly.
    [AllowErrors("Column 'Summary' expects item type")]
    public async Task SortByTypeMismatchVirtualizedShowsClearError()
    {
        await NavigateToScenarioAsync("quickgrid-typemismatch");

        await Expect(Page.Locator("#type-mismatch-error-virtualized").First).ToBeAttachedAsync();

        await Expect(Page.Locator("#error-message-virtualized")).ToContainTextAsync("Column 'Summary' expects item type");
        await Expect(Page.Locator("#error-message-virtualized")).ToContainTextAsync("Employee");
        await Expect(Page.Locator("#error-message-virtualized")).ToContainTextAsync("does not match the parent QuickGrid's item type");
    }

    [TestMethod]
    [DataRow("first-paginator", "5", "43 items")]
    [DataRow("bottom-paginator", "9", "Custom summary")]
    public async Task PaginatorExposesPageChangesWithoutMovingFocus(string paginatorClass, string pageCount, string summaryText)
    {
        await NavigateToScenarioAsync("quickgrid-interactive");
        await Expect(Page.Locator("#quickgrid-interactive-ready")).ToBeAttachedAsync();

        var paginator = Page.Locator($".{paginatorClass}");
        var status = paginator.Locator(".pagination-text");
        var summary = paginator.Locator(".summary");
        var next = paginator.Locator("a.go-next");

        await Expect(status).ToHaveTextAsync($"Page 1 of {pageCount}");
        await Expect(status).ToHaveAttributeAsync("aria-live", "polite");
        await Expect(status).ToHaveAttributeAsync("aria-atomic", "true");
        Assert.IsNull(await summary.GetAttributeAsync("aria-live"));

        await next.FocusAsync();
        await next.PressAsync("Enter");

        await Expect(status).ToHaveTextAsync($"Page 2 of {pageCount}");
        await Expect(next).ToBeFocusedAsync();
        await Expect(status).ToHaveAttributeAsync("aria-live", "polite");
        await Expect(status).ToHaveAttributeAsync("aria-atomic", "true");
        await Expect(summary).ToHaveTextAsync(summaryText);
    }
}