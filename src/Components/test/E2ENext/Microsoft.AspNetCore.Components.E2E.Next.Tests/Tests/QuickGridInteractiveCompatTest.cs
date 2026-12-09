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
[RequiresCircuit]
[AppContextSwitch("Microsoft.AspNetCore.Components.QuickGrid.EnableUrlBasedQuickGridNavigationAndSorting", false)]
public partial class QuickGridInteractiveCompatTest : ScenarioTest
{

    [TestMethod]
    public async Task CanColumnSortByInt()
    {
        await NavigateToScenarioAsync("quickgrid-interactive");
        await Expect(Page.Locator("#grid > table").First).ToBeAttachedAsync();

        // Click button to sort ascending
        await Page.Locator("#grid > table thead > tr > th:nth-child(1) > div > button.col-title").First.ClickAsync();
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).ToHaveTextAsync("10895");

        // URL updates in both modes; only the rendered element differs
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("sort=PersonId")));
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("direction=asc")));

        // Click again to sort descending
        await Page.Locator("#grid > table thead > tr > th:nth-child(1) > div > button.col-title").First.ClickAsync();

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

        // Click button to sort ascending
        await Page.Locator("#grid > table thead > tr > th:nth-child(2) > div > button.col-title").First.ClickAsync();
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).ToHaveTextAsync("12372");
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("sort=FirstName")));
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("direction=asc")));

        // Click again to sort descending
        await Page.Locator("#grid > table thead > tr > th:nth-child(2) > div > button.col-title").First.ClickAsync();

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

        // Click button to sort ascending
        await Page.Locator("#grid > table thead > tr > th:nth-child(4) > div > button.col-title").First.ClickAsync();
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).ToHaveTextAsync("11205");
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("sort=BirthDate")));
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("direction=asc")));

        // Click again to sort descending
        await Page.Locator("#grid > table thead > tr > th:nth-child(4) > div > button.col-title").First.ClickAsync();

        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).ToHaveTextAsync("12364");
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(2)")).ToHaveTextAsync("Paolo");
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(3)")).ToHaveTextAsync("Accorti");
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(4)")).ToHaveTextAsync("2018-05-18");
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("sort=BirthDate")));
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("direction=desc")));
    }

    [TestMethod]
    public async Task TwoGridsSortIndependently()
    {
        await NavigateToScenarioAsync("quickgrid-interactive");
        await Expect(Page.Locator("#grid > table").First).ToBeAttachedAsync();
        await Expect(Page.Locator("#grid2 > table").First).ToBeAttachedAsync();

        // Sort first grid by PersonId ascending (button, not anchor)
        await Page.Locator("#grid > table thead > tr > th:nth-child(1) > div > button.col-title").First.ClickAsync();
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).ToHaveTextAsync("10895");

        // Sort second grid by FirstName ascending (button, not anchor)
        await Page.Locator("#grid2 > table thead > tr > th:nth-child(2) > div > button.col-title").First.ClickAsync();
        await Expect(Page.Locator("#grid2 > table tbody > tr:nth-child(1) > td:nth-child(1)")).ToHaveTextAsync("12372");

        // First grid should remain sorted
        await Expect(Page.Locator("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).ToHaveTextAsync("10895");

        // URL updates in both modes
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("sort=PersonId")));
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("direction=asc")));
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
    public async Task PaginatorCorrectItemsPerPage()
    {
        await NavigateToScenarioAsync("quickgrid-interactive");
        await Expect(Page.Locator("#grid .quickgrid tbody tr")).ToHaveCountAsync(10);

        await Page.Locator(".first-paginator button.go-next").ClickAsync();

        await Expect(Page.Locator(".first-paginator .paginator nav > div > strong:nth-child(1)")).ToHaveTextAsync("2");
        await Expect(Page.Locator("#grid .quickgrid tbody tr")).ToHaveCountAsync(10);

        // URL updates in both modes
        await Expect(Page).ToHaveURLAsync(new Regex("page=2"));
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
        var next = paginator.Locator("button.go-next");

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