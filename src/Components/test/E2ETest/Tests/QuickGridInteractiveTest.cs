// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Components.TestServer.RazorComponents;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure.ServerFixtures;
using Microsoft.AspNetCore.E2ETesting;
using Microsoft.AspNetCore.InternalTesting;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;
using OpenQA.Selenium.Interactions;
using TestServer;
using Xunit.Abstractions;

namespace Microsoft.AspNetCore.Components.E2ETests.Tests;

public class QuickGridInteractiveTest : ServerTestBase<BasicTestAppServerSiteFixture<RazorComponentEndpointsStartup<App>>>
{
    public QuickGridInteractiveTest(
        BrowserFixture browserFixture,
        BasicTestAppServerSiteFixture<RazorComponentEndpointsStartup<App>> serverFixture,
        ITestOutputHelper output)
        : base(browserFixture, serverFixture, output)
    {
    }

    public override Task InitializeAsync() => InitializeAsync(BrowserFixture.StreamingContext);

    [Fact]
    public void CanColumnSortByInt()
    {
        Navigate($"{ServerPathBase}/quickgrid-interactive");
        Browser.Exists(By.CssSelector("#grid > table"));

        // Click to sort ascending, wait for result
        Browser.Click(By.CssSelector("#grid > table thead > tr > th:nth-child(1) > div > a"));
        Browser.Equal("10895", () => Browser.FindElement(By.CssSelector("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).Text);
        Assert.Contains("sort=PersonId", Browser.Url);
        Assert.Contains("direction=asc", Browser.Url);

        // Click again to sort descending
        Browser.Click(By.CssSelector("#grid > table thead > tr > th:nth-child(1) > div > a"));

        //Compare first row to expected result
        Browser.Equal("12381", () => Browser.FindElement(By.CssSelector("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).Text);
        Browser.Equal("Matti", () => Browser.FindElement(By.CssSelector("#grid > table tbody > tr:nth-child(1) > td:nth-child(2)")).Text);
        Browser.Equal("Karttunen", () => Browser.FindElement(By.CssSelector("#grid > table tbody > tr:nth-child(1) > td:nth-child(3)")).Text);
        Browser.Equal("1981-06-04", () => Browser.FindElement(By.CssSelector("#grid > table tbody > tr:nth-child(1) > td:nth-child(4)")).Text);
        Assert.Contains("sort=PersonId", Browser.Url);
        Assert.Contains("direction=desc", Browser.Url);
    }

    [Fact]
    public void CanColumnSortByString()
    {
        Navigate($"{ServerPathBase}/quickgrid-interactive");
        Browser.Exists(By.CssSelector("#grid > table"));

        // Click to sort ascending, wait for result
        Browser.Click(By.CssSelector("#grid > table thead > tr > th:nth-child(2) > div > a.col-title"));
        Browser.Equal("12372", () => Browser.FindElement(By.CssSelector("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).Text);
        Assert.Contains("sort=FirstName", Browser.Url);
        Assert.Contains("direction=asc", Browser.Url);

        // Click again to sort descending
        Browser.Click(By.CssSelector("#grid > table thead > tr > th:nth-child(2) > div > a.col-title"));

        //Compare first row to expected result
        Browser.Equal("12379", () => Browser.FindElement(By.CssSelector("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).Text);
        Browser.Equal("Zbyszek", () => Browser.FindElement(By.CssSelector("#grid > table tbody > tr:nth-child(1) > td:nth-child(2)")).Text);
        Browser.Equal("Piestrzeniewicz", () => Browser.FindElement(By.CssSelector("#grid > table tbody > tr:nth-child(1) > td:nth-child(3)")).Text);
        Browser.Equal("1981-04-02", () => Browser.FindElement(By.CssSelector("#grid > table tbody > tr:nth-child(1) > td:nth-child(4)")).Text);
        Assert.Contains("sort=FirstName", Browser.Url);
        Assert.Contains("direction=desc", Browser.Url);
    }

    [Fact]
    public void CanColumnSortByDateOnly()
    {
        Navigate($"{ServerPathBase}/quickgrid-interactive");
        Browser.Exists(By.CssSelector("#grid > table"));

        // Click to sort ascending, wait for result
        Browser.Click(By.CssSelector("#grid > table thead > tr > th:nth-child(4) > div > a"));
        Browser.Equal("11205", () => Browser.FindElement(By.CssSelector("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).Text);
        Assert.Contains("sort=BirthDate", Browser.Url);
        Assert.Contains("direction=asc", Browser.Url);

        // Click again to sort descending
        Browser.Click(By.CssSelector("#grid > table thead > tr > th:nth-child(4) > div > a"));

        //Compare first row to expected result
        Browser.Equal("12364", () => Browser.FindElement(By.CssSelector("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).Text);
        Browser.Equal("Paolo", () => Browser.FindElement(By.CssSelector("#grid > table tbody > tr:nth-child(1) > td:nth-child(2)")).Text);
        Browser.Equal("Accorti", () => Browser.FindElement(By.CssSelector("#grid > table tbody > tr:nth-child(1) > td:nth-child(3)")).Text);
        Browser.Equal("2018-05-18", () => Browser.FindElement(By.CssSelector("#grid > table tbody > tr:nth-child(1) > td:nth-child(4)")).Text);
        Assert.Contains("sort=BirthDate", Browser.Url);
        Assert.Contains("direction=desc", Browser.Url);
    }

    [Fact]
    public void PaginatorCorrectItemsPerPage()
    {
        Navigate($"{ServerPathBase}/quickgrid-interactive");
        Browser.Exists(By.CssSelector("#grid > table"));

        Browser.Equal(10, () => Browser.FindElements(By.CssSelector("#grid .quickgrid tbody tr")).Count);

        Browser.Click(By.CssSelector(".first-paginator .go-next"));

        Browser.Equal("2", () => Browser.FindElement(By.CssSelector(".first-paginator .paginator nav > div > strong:nth-child(1)")).Text);
        Browser.Equal(10, () => Browser.FindElements(By.CssSelector("#grid .quickgrid tbody tr")).Count);
    }

    [Fact]
    public void PaginatorNavigationHasAccessibleName()
    {
        Navigate($"{ServerPathBase}/quickgrid-interactive");

        Browser.Equal("Pagination", () => Assert.IsAssignableFrom<WebElement>(Browser.FindElement(By.CssSelector(".first-paginator .paginator nav"))).ComputedAccessibleLabel);
        Browser.Equal("Pagination", () => Assert.IsAssignableFrom<WebElement>(Browser.FindElement(By.CssSelector(".top-paginator .paginator nav"))).ComputedAccessibleLabel);
        Browser.Equal("People pages", () => Assert.IsAssignableFrom<WebElement>(Browser.FindElement(By.CssSelector(".bottom-paginator .paginator nav"))).ComputedAccessibleLabel);

        Browser.Click(By.Id("toggle-paginator-labelledby"));

        Browser.Equal("More people pages", () => Assert.IsAssignableFrom<WebElement>(Browser.FindElement(By.CssSelector(".bottom-paginator .paginator nav"))).ComputedAccessibleLabel);

        Browser.Click(By.Id("toggle-paginator-labelledby"));

        Browser.Equal("People pages", () => Assert.IsAssignableFrom<WebElement>(Browser.FindElement(By.CssSelector(".bottom-paginator .paginator nav"))).ComputedAccessibleLabel);
    }

    [Fact]
    public void DualPaginatorsNavigatesAndBothUpdate()
    {
        Navigate($"{ServerPathBase}/quickgrid-interactive");
        Browser.Exists(By.CssSelector("#grid2 > table"));

        Browser.Equal("1", () => Browser.FindElement(By.CssSelector(".top-paginator .paginator nav > div > strong:nth-child(1)")).Text);
        Browser.Equal("1", () => Browser.FindElement(By.CssSelector(".bottom-paginator .paginator nav > div > strong:nth-child(1)")).Text);

        Browser.Click(By.CssSelector(".top-paginator .go-next"));

        Browser.Equal("2", () => Browser.FindElement(By.CssSelector(".top-paginator .paginator nav > div > strong:nth-child(1)")).Text);
        Browser.Equal("2", () => Browser.FindElement(By.CssSelector(".bottom-paginator .paginator nav > div > strong:nth-child(1)")).Text);
        Assert.Contains("people_page=2", Browser.Url);
    }

    [Theory]
    [InlineData("first-paginator", "5", "43 items")]
    [InlineData("bottom-paginator", "9", "Custom summary")]
    public void PaginatorExposesPageChangesWithoutMovingFocus(string paginatorClass, string pageCount, string summaryText)
    {
        Navigate($"{ServerPathBase}/quickgrid-interactive");
        Browser.Exists(By.Id("quickgrid-interactive-ready"));

        var paginator = Browser.FindElement(By.ClassName(paginatorClass));
        var status = paginator.FindElement(By.ClassName("pagination-text"));
        var summary = paginator.FindElement(By.ClassName("summary"));
        var next = paginator.FindElement(By.CssSelector("a.go-next"));

        Assert.Equal($"Page 1 of {pageCount}", status.Text);
        Assert.Equal("polite", status.GetDomAttribute("aria-live"));
        Assert.Equal("true", status.GetDomAttribute("aria-atomic"));
        Assert.Null(summary.GetDomAttribute("aria-live"));

        next.SendKeys(Keys.Enter);

        Browser.Equal($"Page 2 of {pageCount}", () => status.Text);
        Browser.Equal(next, () => Browser.SwitchTo().ActiveElement());
        Assert.Equal("polite", status.GetDomAttribute("aria-live"));
        Assert.Equal("true", status.GetDomAttribute("aria-atomic"));
        Assert.Equal(summaryText, summary.Text);
    }

    [Fact]
    public void TwoGridsSortIndependently()
    {
        Navigate($"{ServerPathBase}/quickgrid-interactive");
        Browser.Exists(By.CssSelector("#grid > table"));
        Browser.Exists(By.CssSelector("#grid2 > table"));

        // Sort first grid by PersonId ascending
        Browser.Click(By.CssSelector("#grid > table thead > tr > th:nth-child(1) > div > a"));
        Browser.Equal("10895", () => Browser.FindElement(By.CssSelector("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).Text);

        // Sort second grid by FirstName ascending (uses QueryParameterNameOptions with "people_" prefix)
        Browser.Click(By.CssSelector("#grid2 > table thead > tr > th:nth-child(2) > div > a.col-title"));
        Browser.Equal("12372", () => Browser.FindElement(By.CssSelector("#grid2 > table tbody > tr:nth-child(1) > td:nth-child(1)")).Text);

        // First grid should remain sorted
        Browser.Equal("10895", () => Browser.FindElement(By.CssSelector("#grid > table tbody > tr:nth-child(1) > td:nth-child(1)")).Text);

        // Verify URL contains both unprefixed and prefixed sort parameters
        Assert.Contains("sort=PersonId", Browser.Url);
        Assert.Contains("direction=asc", Browser.Url);
        Assert.Contains("people_sort=FirstName", Browser.Url);
        Assert.Contains("people_direction=asc", Browser.Url);
    }

    [Fact]
    public void SortByTypeMismatchVirtualizedShowsClearError()
    {
        Navigate($"{ServerPathBase}/quickgrid-typemismatch");

        Browser.Exists(By.CssSelector("#type-mismatch-error-virtualized"));

        Browser.Contains("Column 'Summary' expects item type", () => Browser.FindElement(By.CssSelector("#error-message-virtualized")).Text);
        Browser.Contains("Employee", () => Browser.FindElement(By.CssSelector("#error-message-virtualized")).Text);
        Browser.Contains("does not match the parent QuickGrid's item type", () => Browser.FindElement(By.CssSelector("#error-message-virtualized")).Text);
    }
    
    [Fact]
    public void QuickGrid_EnableColumnResize()
    {
        Navigate($"{ServerPathBase}/quickgrid-interactive");
        Browser.Exists(By.CssSelector("#grid3 > table"));

        Browser.Equal(2, () => Browser.FindElement(By.CssSelector("#grid3 > table")).FindElements(By.CssSelector(".col-width-draghandle")).Count);
        Browser.Contains("col-resize", () => Browser.FindElement(By.CssSelector("#grid3 > table")).GetAttribute("class"));
    }

    [Fact]
    public void QuickGrid_ResizeHandlesExposeAccessibleWidths()
    {
        NavigateToResizeGrid(initiallyEnabled: true);
        var header = Browser.FindElement(By.CssSelector("#resize-grid > table > thead th"));
        var handle = header.FindElement(By.CssSelector(".col-width-draghandle"));

        Assert.Equal("separator", handle.GetAttribute("role"));
        Assert.Equal("vertical", handle.GetAttribute("aria-orientation"));
        Assert.Equal("Resize Name", handle.GetAttribute("aria-label"));
        Assert.Equal("0", handle.GetAttribute("aria-valuemin"));
        Assert.Equal("100", handle.GetAttribute("aria-valuemax"));
        Browser.Equal($"{header.Size.Width}px", () => handle.GetAttribute("aria-valuetext"));

        var initialWidth = header.Size.Width;
        handle.SendKeys(Keys.ArrowRight);
        Browser.True(() => header.Size.Width > initialWidth);
        Browser.Equal($"{header.Size.Width}px", () => handle.GetAttribute("aria-valuetext"));
        Browser.Equal(
            Math.Round(100.0 * header.Size.Width / Browser.FindElement(By.CssSelector("#resize-grid > table")).Size.Width).ToString(System.Globalization.CultureInfo.InvariantCulture),
            () => handle.GetAttribute("aria-valuenow"));

        var keyboardWidth = header.Size.Width;
        new Actions(Browser).MoveToElement(handle).ClickAndHold().MoveByOffset(20, 0).Release().Perform();
        Browser.True(() => header.Size.Width > keyboardWidth);
        Browser.Equal($"{header.Size.Width}px", () => handle.GetAttribute("aria-valuetext"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickGrid_CanEnableColumnResizeAfterRendering(bool rightToLeft)
    {
        NavigateToResizeGrid(rightToLeft: rightToLeft);
        Assert.Empty(Browser.FindElements(By.CssSelector("#resize-grid .col-width-draghandle")));

        Browser.Click(By.Id("toggle-resize"));
        var handle = Browser.Exists(By.CssSelector("#resize-grid .col-width-draghandle"));
        var header = Browser.FindElement(By.CssSelector("#resize-grid > table > thead th"));
        if (rightToLeft)
        {
            Assert.InRange(handle.Location.X - header.Location.X, -1, 1);
        }

        var initialWidth = header.Size.Width;
        handle.SendKeys(Keys.Shift + (rightToLeft ? Keys.ArrowLeft : Keys.ArrowRight) + Keys.Null);
        Browser.True(() => header.Size.Width > initialWidth);

        var keyboardWidth = header.Size.Width;
        new Actions(Browser).MoveToElement(handle).ClickAndHold().MoveByOffset(rightToLeft ? -20 : 20, 0).Release().Perform();
        Browser.True(() => header.Size.Width > keyboardWidth);
        Browser.Equal($"{header.Size.Width}px", () => handle.GetAttribute("aria-valuetext"));

        Browser.Click(By.Id("toggle-resize"));
        Browser.Equal(0, () => Browser.FindElements(By.CssSelector("#resize-grid .col-width-draghandle")).Count);
        Browser.Click(By.Id("toggle-resize"));
        handle = Browser.Exists(By.CssSelector("#resize-grid .col-width-draghandle"));
        var pointerWidth = header.Size.Width;
        handle.SendKeys(rightToLeft ? Keys.ArrowLeft : Keys.ArrowRight);
        Browser.True(() => header.Size.Width > pointerWidth);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickGrid_NestedResizeDoesNotResizeParent(bool usePointer)
    {
        NavigateToResizeGrid(initiallyEnabled: true, nested: true);
        var parentHeader = Browser.FindElement(By.CssSelector("#resize-grid > table > thead th"));
        var nestedHeader = Browser.FindElement(By.CssSelector("#nested-resize-grid th"));
        var handle = nestedHeader.FindElement(By.CssSelector(".col-width-draghandle"));
        var parentWidth = parentHeader.Size.Width;
        var nestedWidth = nestedHeader.Size.Width;

        if (usePointer)
        {
            new Actions(Browser).MoveToElement(handle).ClickAndHold().MoveByOffset(20, 0).Release().Perform();
        }
        else
        {
            handle.SendKeys(Keys.ArrowRight);
        }

        Browser.True(() => nestedHeader.Size.Width > nestedWidth);
        Assert.Equal(parentWidth, parentHeader.Size.Width);
        Browser.Equal($"{nestedHeader.Size.Width}px", () => handle.GetAttribute("aria-valuetext"));
    }

    [Fact]
    public void QuickGrid_OnlyTheInitiatingTouchCanResizeTheColumn()
    {
        NavigateToResizeGrid(initiallyEnabled: true);
        var header = Browser.FindElement(By.CssSelector("#resize-grid > table > thead th"));
        var handle = header.FindElement(By.CssSelector(".col-width-draghandle"));
        var initialWidth = header.Size.Width;
        var chrome = (ChromeDriver)Browser;
        var x = handle.Location.X + handle.Size.Width / 2;
        var y = handle.Location.Y + handle.Size.Height / 2;
        var primary = new { x, y, id = 1 };

        try
        {
            // End the secondary contact explicitly; WebDriver actions can release the primary contact instead.
            DispatchTouch("touchStart", primary);
            DispatchTouch("touchStart", primary, new { x = x - 40, y, id = 2 });
            var movedSecondary = new { x = x - 20, y, id = 2 };
            DispatchTouch("touchMove", primary, movedSecondary);
            DispatchTouch("touchEnd", movedSecondary);

            Assert.Equal(initialWidth, header.Size.Width);
            DispatchTouch("touchMove", new { x = x + 30, y, id = 1 });
            Browser.True(() => header.Size.Width > initialWidth);
        }
        finally
        {
            DispatchTouch("touchCancel");
        }

        void DispatchTouch(string type, params object[] touchPoints)
        {
            chrome.ExecuteCdpCommand("Input.dispatchTouchEvent", new Dictionary<string, object>
            {
                ["type"] = type,
                ["touchPoints"] = touchPoints,
            });
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void QuickGrid_CanDisposeResizeListeners(bool initiallyEnabled, bool duringDrag)
    {
        NavigateToResizeGrid(initiallyEnabled: initiallyEnabled);
        if (duringDrag)
        {
            var handle = Browser.FindElement(By.CssSelector("#resize-grid .col-width-draghandle"));
            new Actions(Browser).MoveToElement(handle).ClickAndHold().MoveByOffset(20, 0).Perform();
        }

        try
        {
            Browser.FindElement(By.Id("dispose-resize-grid")).SendKeys(Keys.Enter);
            Browser.Equal("Completed", () => Browser.FindElement(By.Id("resize-disposal-result")).Text);
        }
        finally
        {
            if (duringDrag)
            {
                new Actions(Browser).Release().Perform();
            }
        }

        var header = Browser.FindElement(By.CssSelector("#resize-grid > table > thead th"));
        var width = header.Size.Width;
        new Actions(Browser).MoveByOffset(30, 0).Perform();
        Assert.Equal(width, header.Size.Width);
        if (initiallyEnabled)
        {
            header.FindElement(By.CssSelector(".col-width-draghandle")).SendKeys(Keys.ArrowRight);
            Assert.Equal(width, header.Size.Width);
        }
    }

    private void NavigateToResizeGrid(bool initiallyEnabled = false, bool nested = false, bool rightToLeft = false)
    {
        Navigate($"{ServerPathBase}/quickgrid-resize?InitiallyEnabled={initiallyEnabled}&Nested={nested}&RightToLeft={rightToLeft}");
        Browser.True(() => Browser.FindElement(By.Id("toggle-resize")).Enabled);
    }
}
