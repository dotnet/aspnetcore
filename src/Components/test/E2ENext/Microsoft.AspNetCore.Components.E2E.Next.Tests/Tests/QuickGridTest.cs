// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[UITest]
[RequiresInteractivity]
public partial class QuickGridTest : ScenarioTest
{
    private const string FirstNameSearch = "#grid > table > thead > tr > th:nth-child(2) input[type=search]";

    private ILocator Grid => Page.Locator("#grid > table");

    [TestMethod]
    public async Task PaginatorDisplaysCorrectItemCount()
    {
        await NavigateToScenarioAsync("quickgrid/sample");

        var paginator = Page.Locator(".paginator");
        await Expect(paginator.Locator("div > strong").First).ToHaveTextAsync("43");
        await Expect(paginator.Locator("nav > div > strong:nth-child(1)")).ToHaveTextAsync("1");
        await Expect(paginator.Locator("nav > div > strong:nth-child(2)")).ToHaveTextAsync("5");
    }

    [TestMethod]
    public async Task AdditionalAttributesApplied()
    {
        await NavigateToScenarioAsync("quickgrid/sample");

        await Expect(Grid).ToHaveAttributeAsync("custom-attrib", "somevalue");
        await Expect(Grid).ToContainClassAsync("custom-class-attrib");
    }

    [TestMethod]
    public async Task RowClassApplied()
    {
        await NavigateToScenarioAsync("quickgrid/sample");

        var rows = Grid.Locator("tbody > tr");
        await Expect(rows).ToHaveCountAsync(10);
        var julieRows = 0;
        for (var i = 0; i < 10; i++)
        {
            var row = rows.Nth(i);
            if (await row.Locator("td:nth-child(2)").TextContentAsync() == "Julie")
            {
                julieRows++;
                await Expect(row).ToHaveAttributeAsync("class", "row-clickable highlight");
            }
            else
            {
                await Expect(row).ToHaveAttributeAsync("class", "row-clickable");
            }
        }

        Assert.AreEqual(1, julieRows, "Expected one row for Julie to highlight.");
    }

    [TestMethod]
    public async Task RowStyleApplied()
    {
        await NavigateToScenarioAsync("quickgrid/sample");

        await Expect(Grid.Locator("thead > tr > th:nth-child(4)")).ToContainClassAsync("col-justify-center");
        await Expect(Grid.Locator("thead > tr > th:nth-child(5)")).ToContainClassAsync("col-justify-right");
        await Expect(Grid.Locator("tbody > tr:first-child > td:nth-child(4)")).ToHaveCSSAsync("text-align", "center");
        await Expect(Grid.Locator("tbody > tr:first-child > td:nth-child(5)")).ToHaveCSSAsync("text-align", "right");
    }

    [TestMethod]
    public async Task CanOpenColumnOptions()
    {
        await NavigateToScenarioAsync("quickgrid/sample");

        await Grid.Locator("thead > tr > th:nth-child(2) > div > button[title=\"Column options\"]").ClickAsync();

        await Expect(Page.Locator(FirstNameSearch)).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task CanCloseColumnOptionsByBlurring()
    {
        await NavigateToScenarioAsync("quickgrid/sample");
        await Grid.Locator("thead > tr > th:nth-child(2) > div > button[title=\"Column options\"]").ClickAsync();
        await Expect(Page.Locator(FirstNameSearch)).ToBeVisibleAsync();

        // The legacy test clicked an element of the test host's page outside the component.
        await Page.Locator("h3").ClickAsync();

        await Expect(Page.Locator(FirstNameSearch)).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task CanCloseColumnOptionsByHideColumnOptionsAsync()
    {
        await NavigateToScenarioAsync("quickgrid/sample");
        await Grid.Locator("thead > tr > th:nth-child(2) > div > button[title=\"Column options\"]").ClickAsync();

        await Grid.Locator("#close-column-options").ClickAsync();

        await Expect(Page.Locator(FirstNameSearch)).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task ColumnOptionsButtonExposesExpandedState()
    {
        await NavigateToScenarioAsync("quickgrid/sample");
        var button = Grid.Locator(".col-options-button");
        await Expect(button).ToHaveAttributeAsync("aria-expanded", "false");

        await button.ClickAsync();
        await Expect(Page.Locator("#grid .col-options")).ToBeAttachedAsync();
        await Expect(button).ToHaveAttributeAsync("aria-expanded", "true");

        await Grid.Locator("#close-column-options").ClickAsync();
        await Expect(Page.Locator("#grid .col-options")).ToHaveCountAsync(0);
        await Expect(button).ToHaveAttributeAsync("aria-expanded", "false");
    }

    [TestMethod]
    public async Task ItemsProviderCalledOnceWithVirtualize()
    {
        await NavigateToScenarioAsync("quickgrid/virtualize");

        // The provider calls StateHasChanged before it returns. The rows render after that render, so a second call
        // that the extra render caused would have happened by then.
        await Expect(Page.Locator("#grid tr[aria-rowindex='2']")).ToBeAttachedAsync();
        await Expect(Page.Locator("#items-provider-call-count")).ToHaveTextAsync("1");
    }

    [TestMethod]
    public async Task VirtualizedRowCountIncludesHeaderAfterLoading()
    {
        await NavigateToScenarioAsync("quickgrid/virtualize/no-provider-render");

        await Expect(Page.Locator("#grid tr[aria-rowindex='2']")).ToBeAttachedAsync();
        await Expect(Page.Locator("#grid table")).ToHaveAttributeAsync("aria-rowcount", "101");
    }

    [TestMethod]
    public Task FilterUsingSetCurrentPageDoesNotCauseExtraRefresh()
        => AssertFilterDoesNotCauseExtraRefreshAsync("apply-filter-reset-pagination-btn");

    [TestMethod]
    public Task FilterUsingRefreshDataDoesNotCauseExtraRefresh()
        => AssertFilterDoesNotCauseExtraRefreshAsync("apply-filter-refresh-data-btn");

    private async Task AssertFilterDoesNotCauseExtraRefreshAsync(string applyButton)
    {
        await NavigateToScenarioAsync("quickgrid/filter");
        await Expect(Page.Locator("#items-provider-calls")).ToHaveTextAsync("1");

        await Page.Locator("#filter-input").FillAsync("Item 1");
        await Page.Locator($"#{applyButton}").ClickAsync();
        await Expect(Page.Locator("#items-provider-calls")).ToHaveTextAsync("2");

        // Fence: the renderer handles the next click after any refresh that the previous one caused, so an extra
        // refresh would make the count 4 here.
        await Page.Locator($"#{applyButton}").ClickAsync();
        await Expect(Page.Locator("#items-provider-calls")).ToHaveTextAsync("3");
    }

    [TestMethod]
    public async Task OnRowClickTriggersCallback()
    {
        await NavigateToScenarioAsync("quickgrid/sample");
        await Expect(Page.Locator("#no-click")).ToBeAttachedAsync();

        await Grid.Locator("tbody > tr:nth-child(1)").ClickAsync();
        await Expect(Page.Locator("#clicked-person-id")).ToHaveTextAsync("PersonId: 11203");
        await Expect(Page.Locator("#clicked-person-name")).ToHaveTextAsync("Name: Julie Smith");
        await Expect(Page.Locator("#click-count")).ToHaveTextAsync("Click count: 1");

        await Grid.Locator("tbody > tr:nth-child(3)").ClickAsync();
        await Expect(Page.Locator("#clicked-person-id")).ToHaveTextAsync("PersonId: 11898");
        await Expect(Page.Locator("#clicked-person-name")).ToHaveTextAsync("Name: Jose Hernandez");
        await Expect(Page.Locator("#click-count")).ToHaveTextAsync("Click count: 2");
    }

    [TestMethod]
    public async Task OnRowClickAppliesCursorPointerStyle()
    {
        await NavigateToScenarioAsync("quickgrid/sample");

        await Expect(Grid.Locator("tbody > tr:nth-child(1)")).ToHaveCSSAsync("cursor", "pointer");
    }
}
