// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using BasicTestApp;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure.ServerFixtures;
using Microsoft.AspNetCore.E2ETesting;
using Microsoft.AspNetCore.InternalTesting;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;
using OpenQA.Selenium.Interactions;
using OpenQA.Selenium.Support.Extensions;
using OpenQA.Selenium.Support.UI;
using Xunit.Abstractions;

namespace Microsoft.AspNetCore.Components.E2ETest.Tests;

public class VirtualizationTest : ServerTestBase<ToggleExecutionModeServerFixture<Program>>
{
    public VirtualizationTest(
        BrowserFixture browserFixture,
        ToggleExecutionModeServerFixture<Program> serverFixture,
        ITestOutputHelper output)
        : base(browserFixture, serverFixture, output)
    {
    }

    protected override void InitializeAsyncCore()
    {
        Navigate(ServerPathBase);
    }

    private int GetElementCount(By by) => Browser.FindElements(by).Count;

    private int GetElementCount(ISearchContext container, string cssSelector)
        => container.FindElements(By.CssSelector(cssSelector)).Count;

    [Fact]
    public void DisposingConditionalVirtualize_PreservesContainerOverflowAnchor()
    {
        Browser.MountTestComponent<VirtualizationHover>();
        var container = Browser.Exists(By.Id("hover-container"));
        var js = (IJavaScriptExecutor)Browser;
        Browser.Exists(By.CssSelector("#hover-container .hover-row"));
        WaitForRenderToSettle(container, js, ".hover-row");
        Browser.Equal("auto", () => (string)js.ExecuteScript("return getComputedStyle(arguments[0]).overflowAnchor", container));

        js.ExecuteScript("""
            const originalDispose = Blazor._internal.Virtualize.dispose;
            window.__originalVirtualizeDispose = originalDispose;
            window.__virtualizeDisposed = false;
            Blazor._internal.Virtualize.dispose = (...args) => {
                const result = originalDispose(...args);
                window.__virtualizeDisposed = true;
                return result;
            };
            arguments[0].style.setProperty('overflow-anchor', 'auto', 'important');
            """, container);

        try
        {
            js.ExecuteScript("""
                const state = window.__anchoringFrames = {
                    request: window.requestAnimationFrame,
                    cancel: window.cancelAnimationFrame,
                    pending: new Set()
                };
                window.requestAnimationFrame = () => {
                    const id = state.request.call(window, () => {});
                    state.pending.add(id);
                    return id;
                };
                window.cancelAnimationFrame = id => {
                    state.pending.delete(id);
                    state.cancel.call(window, id);
                };
                """);

            var origin = new WheelInputDevice.ScrollOrigin { Element = container };
            new Actions(Browser).ScrollFromOrigin(origin, 0, 600).Perform();
            Browser.True(() => (bool)js.ExecuteScript("return window.__anchoringFrames.pending.size > 0"));
            Browser.NotEqual("0", () => container.FindElement(By.CssSelector("[data-blazor-virtualize-reserved-height]"))
                .GetDomAttribute("data-blazor-virtualize-reserved-height"));
            Assert.Equal("none", (string)js.ExecuteScript("return arguments[0].style.overflowAnchor", container));

            Browser.Exists(By.Id("remove-hover-list")).Click();
            Browser.True(() => (bool)js.ExecuteScript("return window.__virtualizeDisposed"));
            Assert.Empty(container.FindElements(By.ClassName("hover-row")));
            Assert.Equal("auto", (string)js.ExecuteScript("return arguments[0].style.overflowAnchor", container));
            Assert.Equal("important", (string)js.ExecuteScript("return arguments[0].style.getPropertyPriority('overflow-anchor')", container));

            Assert.Equal(0L, (long)js.ExecuteScript("return window.__anchoringFrames.pending.size"));
            js.ExecuteAsyncScript("""
                const done = arguments[arguments.length - 1];
                const request = window.__anchoringFrames.request;
                request.call(window, () => request.call(window, done));
                """);
            Assert.Equal("auto", (string)js.ExecuteScript("return arguments[0].style.overflowAnchor", container));
            Assert.Equal("important", (string)js.ExecuteScript("return arguments[0].style.getPropertyPriority('overflow-anchor')", container));
        }
        finally
        {
            js.ExecuteScript("""
                Blazor._internal.Virtualize.dispose = window.__originalVirtualizeDispose;
                delete window.__originalVirtualizeDispose;
                delete window.__virtualizeDisposed;
                const state = window.__anchoringFrames;
                if (state) {
                    window.requestAnimationFrame = state.request;
                    window.cancelAnimationFrame = state.cancel;
                    for (const id of state.pending) {
                        state.cancel.call(window, id);
                    }
                    delete window.__anchoringFrames;
                }
                """);
        }
    }

    [Fact]
    public void HoveredRows_AsyncScrollDoesNotJump()
    {
        Browser.MountTestComponent<VirtualizationHover>();
        var container = Browser.Exists(By.Id("hover-container"));
        var js = (IJavaScriptExecutor)Browser;

        Browser.Equal(38000L, () => (long)js.ExecuteScript("return arguments[0].scrollHeight", container));
        WaitForRenderToSettle(container, js, ".hover-row");
        Browser.Exists(By.Id("pause-hover-loads")).Click();
        Browser.Equal("Paused", () => Browser.Exists(By.Id("hover-load-status")).Text);

        var origin = new WheelInputDevice.ScrollOrigin { Element = container };
        new Actions(Browser)
            .MoveToElement(container)
            .ScrollFromOrigin(origin, 0, 200)
            .Pause(TimeSpan.FromMilliseconds(60))
            .ScrollFromOrigin(origin, 0, 200)
            .Pause(TimeSpan.FromMilliseconds(60))
            .ScrollFromOrigin(origin, 0, 200)
            .Perform();

        Browser.Exists(By.CssSelector("#hover-container .hover-placeholder"));
        WaitForRenderToSettle(container, js, ".hover-row");
        Assert.Equal(600L, (long)js.ExecuteScript("return arguments[0].scrollTop", container));

        // Keep the pointer over the rows while the pending provider renders its result.
        Browser.Exists(By.Id("release-hover-loads")).SendKeys(Keys.Enter);
        Browser.Equal("Running", () => Browser.Exists(By.Id("hover-load-status")).Text);
        Browser.Equal(0, () => GetElementCount(container, ".hover-placeholder"));
        WaitForRenderToSettle(container, js, ".hover-row");
        Assert.Equal(600L, (long)js.ExecuteScript("return arguments[0].scrollTop", container));
    }

    [Fact]
    public void AlwaysFillsVisibleCapacity_Sync()
    {
        Browser.MountTestComponent<VirtualizationComponent>();
        var topSpacer = Browser.Exists(By.Id("sync-container")).FindElement(By.TagName("div"));
        var expectedInitialSpacerHeight = "0";

        int initialItemCount = 0;

        // Wait until items have been rendered.
        Browser.True(() => (initialItemCount = GetItemCount()) > 0);
        Browser.Equal(expectedInitialSpacerHeight, () => topSpacer.GetDomAttribute("data-blazor-virtualize-reserved-height"));
        Assert.Contains("true", topSpacer.GetDomAttribute("aria-hidden"));

        // Scroll halfway.
        Browser.ExecuteJavaScript("const container = document.getElementById('sync-container');container.scrollTop = container.scrollHeight * 0.5;");

        // Validate that we get the same item count after scrolling halfway.
        Browser.Equal(initialItemCount, GetItemCount);
        Browser.NotEqual(expectedInitialSpacerHeight, () => topSpacer.GetDomAttribute("data-blazor-virtualize-reserved-height"));
        Assert.Contains("true", topSpacer.GetDomAttribute("aria-hidden"));

        // Scroll to the bottom.
        Browser.ExecuteJavaScript("const container = document.getElementById('sync-container');container.scrollTop = container.scrollHeight;");

        // Validate that we get the same item count after scrolling to the bottom.
        Browser.Equal(initialItemCount, GetItemCount);
        Browser.NotEqual(expectedInitialSpacerHeight, () => topSpacer.GetDomAttribute("data-blazor-virtualize-reserved-height"));
        Assert.Contains("true", topSpacer.GetDomAttribute("aria-hidden"));

        int GetItemCount() => Browser.FindElements(By.Id("sync-item")).Count;
    }

    [Fact]
    public void AlwaysFillsVisibleCapacity_Async()
    {
        Browser.MountTestComponent<VirtualizationComponent>();
        var finishLoadingButton = Browser.Exists(By.Id("finish-loading-button"));

        // Check that no items or placeholders are visible.
        // No data fetches have happened so we don't know how many items there are.
        Browser.Equal(0, GetItemCount);
        Browser.Equal(0, GetPlaceholderCount);

        // Load the initial set of items.
        finishLoadingButton.Click();

        var initialItemCount = 0;

        // Validate that items appear and placeholders aren't rendered.
        Browser.True(() => (initialItemCount = GetItemCount()) > 0);
        Browser.Equal(0, GetPlaceholderCount);

        // Scroll halfway.
        Browser.ExecuteJavaScript("const container = document.getElementById('async-container');container.scrollTop = container.scrollHeight * 0.5;");

        // Validate that items are replaced by the same number of placeholders.
        Browser.Equal(0, GetItemCount);
        Browser.Equal(initialItemCount, GetPlaceholderCount);

        // Load the new set of items.
        finishLoadingButton.Click();

        // Validate that the placeholders are replaced by the same number of items.
        Browser.Equal(initialItemCount, GetItemCount);
        Browser.Equal(0, GetPlaceholderCount);

        // Scroll to the bottom.
        Browser.ExecuteJavaScript("const container = document.getElementById('async-container');container.scrollTop = container.scrollHeight;");

        // Validate that items are replaced by the same number of placeholders.
        Browser.Equal(0, GetItemCount);
        Browser.Equal(initialItemCount, GetPlaceholderCount);

        // Load the new set of items.
        finishLoadingButton.Click();

        // Validate that the placeholders are replaced by the same number of items.
        Browser.Equal(initialItemCount, GetItemCount);
        Browser.Equal(0, GetPlaceholderCount);

        int GetItemCount() => Browser.FindElements(By.Id("async-item")).Count;
        int GetPlaceholderCount() => Browser.FindElements(By.Id("async-placeholder")).Count;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InitialRender_DispatchesSingleSpacerCallback(bool useItemsProvider)
    {
        const int viewportFillReason = 2;
        var js = (IJavaScriptExecutor)Browser;
        InstallSpacerCallbackRecorder();

        try
        {
            Browser.MountTestComponent<VirtualizationAnchorMode>();

            if (useItemsProvider)
            {
                Browser.Exists(By.Id("toggle-provider")).Click();
                Browser.Contains("Switched to ItemsProvider", () => Browser.Exists(By.Id("status")).Text);
            }

            ClearRecordedSpacerCallbacks();
            Browser.Exists(By.Id("load-list")).Click();
            Browser.Exists(By.CssSelector("#scroll-container .item"));
            Browser.True(() => GetRecordedSpacerCallbackCount() > 0);

            var firstBatchCallCount = GetFirstBatchSpacerCallbackCount();
            var firstBatchCall = GetFirstBatchSpacerCallback();
            var args = (ReadOnlyCollection<object>)firstBatchCall["args"];
            var reason = Convert.ToInt32(args[3], CultureInfo.InvariantCulture);

            Assert.Equal(1, firstBatchCallCount);
            Assert.Equal("OnSpacerBeforeVisible", firstBatchCall["methodName"]);
            Assert.Equal(0, Convert.ToDouble(args[0], CultureInfo.InvariantCulture));
            Assert.Equal(400, Convert.ToDouble(args[2], CultureInfo.InvariantCulture));
            Assert.Equal(viewportFillReason, reason);
        }
        finally
        {
            RestoreSpacerCallbackRecorder();
        }

        void InstallSpacerCallbackRecorder()
            => js.ExecuteScript(
                """
                (() => {
                    const nativeIntersectionObserver = window.IntersectionObserver;
                    const originalInvokeMethodAsync = DotNet.DotNetObject.prototype.invokeMethodAsync;
                    let currentBatch = 0;
                    let nextBatch = 0;
                    window.__virtualizeSpacerCalls = [];

                    window.IntersectionObserver = class extends nativeIntersectionObserver {
                        constructor(callback, options) {
                            super((entries, observer) => {
                                currentBatch = ++nextBatch;
                                try {
                                    callback(entries, observer);
                                } finally {
                                    currentBatch = 0;
                                }
                            }, options);
                        }
                    };

                    DotNet.DotNetObject.prototype.invokeMethodAsync = function(methodName, ...args) {
                        if (methodName === 'OnSpacerBeforeVisible' || methodName === 'OnSpacerAfterVisible') {
                            window.__virtualizeSpacerCalls.push({ batch: currentBatch, methodName, args });
                        }

                        return originalInvokeMethodAsync.apply(this, [methodName, ...args]);
                    };

                    window.__restoreVirtualizeSpacerRecorder = () => {
                        window.IntersectionObserver = nativeIntersectionObserver;
                        DotNet.DotNetObject.prototype.invokeMethodAsync = originalInvokeMethodAsync;
                        delete window.__restoreVirtualizeSpacerRecorder;
                        delete window.__virtualizeSpacerCalls;
                    };
                })();
                """);

        void ClearRecordedSpacerCallbacks()
            => js.ExecuteScript("window.__virtualizeSpacerCalls = [];");

        long GetRecordedSpacerCallbackCount()
            => Convert.ToInt64(js.ExecuteScript(
                "return window.__virtualizeSpacerCalls.length;"), CultureInfo.InvariantCulture);

        int GetFirstBatchSpacerCallbackCount()
            => Convert.ToInt32(js.ExecuteScript(
                """
                const calls = window.__virtualizeSpacerCalls;
                const firstBatch = Math.min(...calls.map(call => call.batch));
                return calls.filter(call => call.batch === firstBatch).length;
                """), CultureInfo.InvariantCulture);

        Dictionary<string, object> GetFirstBatchSpacerCallback()
            => (Dictionary<string, object>)js.ExecuteScript(
                """
                const calls = window.__virtualizeSpacerCalls;
                const firstBatch = Math.min(...calls.map(call => call.batch));
                return calls.find(call => call.batch === firstBatch);
                """);

        void RestoreSpacerCallbackRecorder()
            => js.ExecuteScript("window.__restoreVirtualizeSpacerRecorder?.()");
    }

    [Fact]
    public void RerendersWhenItemSizeShrinks_Sync()
    {
        Browser.MountTestComponent<VirtualizationComponent>();
        int initialItemCount = 0;

        // Wait until items have been rendered.
        Browser.True(() => (initialItemCount = GetItemCount()) > 0);

        var itemSizeInput = Browser.Exists(By.Id("item-size-input"));

        // Change the item size.
        itemSizeInput.SendKeys("\b\b\b10\n");

        // Validate that the list has been re-rendered to show more items.
        Browser.True(() => GetItemCount() > initialItemCount);

        int GetItemCount() => Browser.FindElements(By.Id("sync-item")).Count;
    }

    [Fact]
    public void RerendersWhenItemSizeShrinks_Async()
    {
        Browser.MountTestComponent<VirtualizationComponent>();
        var finishLoadingButton = Browser.Exists(By.Id("finish-loading-button"));

        // Load the initial set of items.
        finishLoadingButton.Click();

        int initialItemCount = 0;

        // Validate that items appear and placeholders aren't rendered.
        Browser.True(() => (initialItemCount = GetItemCount()) > 0);
        Browser.Equal(0, GetPlaceholderCount);

        var itemSizeInput = Browser.Exists(By.Id("item-size-input"));

        // Change the item size.
        itemSizeInput.SendKeys("\b\b\b10\n");

        // Validate that the same number of loaded items is rendered.
        Browser.Equal(initialItemCount, GetItemCount);
        Browser.True(() => GetPlaceholderCount() > 0);

        // Load the new set of items.
        finishLoadingButton.Click();

        // Validate that the placeholders have been replaced with more loaded items.
        Browser.True(() => GetItemCount() > initialItemCount);
        Browser.Equal(0, GetPlaceholderCount);

        int GetItemCount() => Browser.FindElements(By.Id("async-item")).Count;
        int GetPlaceholderCount() => Browser.FindElements(By.Id("async-placeholder")).Count;
    }

    [Fact]
    public virtual void CancelsOutdatedRefreshes_Async()
    {
        Browser.MountTestComponent<VirtualizationComponent>();
        var finishLoadingButton = Browser.Exists(By.Id("finish-loading-button"));
        var js = (IJavaScriptExecutor)Browser;

        Browser.Exists(By.CssSelector("#async-container > [data-blazor-virtualize-loading]"));
        finishLoadingButton.Click();
        Browser.Exists(By.Id("async-item"));

        Browser.Equal("0", () => Browser.FindElement(By.Id("cancellation-count")).Text);

        for (var y = 1000; y <= 5000; y += 1000)
        {
            var previousPlaceholder = Browser.FindElements(By.Id("async-placeholder")).FirstOrDefault()?.Text;
            js.ExecuteScript($"document.getElementById('async-container').scrollTo({{ top: {y} }})");
            var targetY = y;
            Browser.True(() =>
            {
                var scrollTop = (long)js.ExecuteScript("return document.getElementById('async-container').scrollTop");
                return scrollTop == targetY;
            });
            Browser.True(() =>
            {
                var placeholder = Browser.FindElements(By.Id("async-placeholder")).FirstOrDefault();
                return placeholder is not null && placeholder.Text != previousPlaceholder;
            });
        }

        Browser.True(() =>
        {
            var text = Browser.FindElement(By.Id("cancellation-count")).Text;
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
                && count > 0;
        });
    }

    [Fact]
    public void CanUseViewportAsContainer()
    {
        Browser.MountTestComponent<VirtualizationComponent>();
        var expectedInitialSpacerHeight = "0";
        var topSpacer = Browser.Exists(By.Id("viewport-as-root")).FindElement(By.TagName("div"));

        Browser.ExecuteJavaScript("const element = document.getElementById('viewport-as-root'); element.scrollIntoView();");

        // Validate that the top spacer has a height of zero.
        Browser.Equal(expectedInitialSpacerHeight, () => topSpacer.GetDomAttribute("data-blazor-virtualize-reserved-height"));
        Assert.Contains("true", topSpacer.GetDomAttribute("aria-hidden"));

        Browser.ExecuteJavaScript("window.scrollTo(0, document.body.scrollHeight);");

        // Validate that the scroll event completed successfully
        Browser.True(() => Browser.Exists(By.Id("999")).Displayed);

        // Validate that the top spacer has expanded.
        Browser.NotEqual(expectedInitialSpacerHeight, () => topSpacer.GetDomAttribute("data-blazor-virtualize-reserved-height"));
        Assert.Contains("true", topSpacer.GetDomAttribute("aria-hidden"));
    }

    [Fact]
    public async Task ToleratesIncorrectItemSize()
    {
        Browser.MountTestComponent<VirtualizationComponent>();
        var topSpacer = Browser.Exists(By.Id("incorrect-size-container")).FindElement(By.TagName("div"));
        var expectedInitialSpacerHeight = "0";

        // Wait until items have been rendered.
        Browser.True(() => GetItemCount() > 0);
        Browser.Equal(expectedInitialSpacerHeight, () => topSpacer.GetDomAttribute("data-blazor-virtualize-reserved-height"));
        Assert.Contains("true", topSpacer.GetDomAttribute("aria-hidden"));

        // Scroll slowly, in increments of 50px at a time. At one point this would trigger a bug
        // due to the incorrect item size, whereby it would not realise it's necessary to show more
        // items because the first time the spacer became visible, the size calculation said that
        // we're already showing all the items we need to show.
        for (var pos = 0; pos < 1000; pos += 50)
        {
            Browser.ExecuteJavaScript($"document.getElementById('incorrect-size-container').scrollTop = {pos};");
            await Task.Delay(200);
        }

        // Validate that the top spacer did change
        Browser.NotEqual(expectedInitialSpacerHeight, () => topSpacer.GetDomAttribute("data-blazor-virtualize-reserved-height"));
        Assert.Contains("true", topSpacer.GetDomAttribute("aria-hidden"));

        int GetItemCount() => Browser.FindElements(By.ClassName("incorrect-size-item")).Count;
    }

    [Fact]
    public virtual void CanRenderHtmlTable()
    {
        Browser.MountTestComponent<VirtualizationTable>();
        var expectedInitialSpacerHeight = "0";
        var topSpacer = Browser.Exists(By.CssSelector("#virtualized-table > tbody > :first-child"));
        var bottomSpacer = Browser.Exists(By.CssSelector("#virtualized-table > tbody > :last-child"));

        // We can override the tag name of the spacer
        Assert.Equal("tr", topSpacer.TagName.ToLowerInvariant());
        Assert.Equal("tr", bottomSpacer.TagName.ToLowerInvariant());
        Browser.True(() => topSpacer.GetDomAttribute("data-blazor-virtualize-reserved-height") == expectedInitialSpacerHeight);
        Assert.Contains("true", topSpacer.GetDomAttribute("aria-hidden"));
        Assert.Contains("true", bottomSpacer.GetDomAttribute("aria-hidden"));

        // Check scrolling document element works
        Browser.DoesNotExist(By.Id("row-999"));
        Browser.ExecuteJavaScript("window.scrollTo(0, document.body.scrollHeight);");
        Browser.True(() => Browser.Exists(By.Id("row-999")).Displayed);

        // Validate that the top spacer has expanded, and bottom one has collapsed
        Browser.False(() => topSpacer.GetDomAttribute("data-blazor-virtualize-reserved-height") == expectedInitialSpacerHeight);
        Assert.Equal(expectedInitialSpacerHeight, bottomSpacer.GetDomAttribute("data-blazor-virtualize-reserved-height"));
    }

    [Fact]
    public void VariableHeight_HtmlTable_DoesNotProduceNestedTrElements()
    {
        Browser.MountTestComponent<VirtualizationVariableHeightTable>();

        Browser.Equal("Total items: 500", () => Browser.Exists(By.Id("vht-total-items")).Text);
        Browser.True(() => Browser.Exists(By.Id("vht-row-0")).Displayed);

        var topSpacer = Browser.Exists(By.CssSelector("#variable-height-table > tbody > :first-child"));
        Assert.Equal("tr", topSpacer.TagName.ToLowerInvariant());

        var js = (IJavaScriptExecutor)Browser;

        // With comment-based approach, the template provides <tr> directly — no wrapper elements.
        // Verify no nested <tr> inside <tr> (which would indicate invalid table structure).
        var nestedTrCount = (long)js.ExecuteScript(
            "return document.querySelectorAll('#variable-height-table tr > tr').length;");
        Assert.Equal(0, nestedTrCount);

        // Verify rendered item rows exist (user template <tr> containing <td>)
        var itemRowCount = (long)js.ExecuteScript(
            "return document.querySelectorAll('#variable-height-table tbody tr td').length;");
        Assert.True(itemRowCount > 0, "Should have <tr> elements containing <td> cells");

        Browser.Exists(By.TagName("body")).SendKeys(Keys.End);
        Browser.True(() => Browser.Exists(By.Id("vht-row-499")).Displayed);

        var nestedTrCountAfterScroll = (long)js.ExecuteScript(
            "return document.querySelectorAll('#variable-height-table tr > tr').length;");
        Assert.Equal(0, nestedTrCountAfterScroll);
    }

    [Fact]
    public void FractionalRowHeights_WheelScrollWhileLoading_RendersExpectedRows()
    {
        Browser.MountTestComponent<VirtualizationComponent>();
        Browser.Exists(By.Id("show-fractional-table")).Click();
        var container = Browser.Exists(By.Id("fractional-rows-container"));
        var js = (IJavaScriptExecutor)Browser;
        Browser.Exists(By.CssSelector("#fractional-rows-container .item[data-index='0']"));
        WaitForRenderToSettle(container, js);

        // Measure rows with a fractional before spacer, then amplify any scale error with a deep scroll.
        const double rowHeight = 53.015625;
        var initialScrollTop = (int)Math.Ceiling(38 * rowHeight);
        ScrollContainerWithWheelTo(js, container, initialScrollTop);
        Browser.Equal((long)initialScrollTop, () => GetScrollTop(js, container));
        WaitForRenderToSettle(container, js);

        Browser.Exists(By.Id("pause-fractional-loads")).Click();
        Browser.Equal("Paused", () => Browser.Exists(By.Id("fractional-load-status")).Text);

        const int firstVisibleRow = 19_000;
        var targetScrollTop = (int)Math.Ceiling((firstVisibleRow + 0.25) * rowHeight);
        ScrollContainerWithWheelTo(js, container, targetScrollTop);
        Browser.Equal((long)targetScrollTop, () => GetScrollTop(js, container));

        Browser.True(() => GetElementCount(container, ".placeholder") > 0
            && GetElementCount(container, ".item") == 0
            && GetElementCount(container, "[data-blazor-virtualize-loading]") > 0);
        Browser.Exists(By.Id("release-fractional-loads")).Click();
        Browser.Equal(Enumerable.Range(firstVisibleRow, 7), () => container.FindElements(By.CssSelector(".item"))
            .Where(row => row.Location.Y + row.Size.Height > container.Location.Y
                && row.Location.Y < container.Location.Y + container.Size.Height)
            .Select(row => int.Parse(row.GetDomAttribute("data-index"), CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FilterGrowth_BackToTopShowsFirstRows(bool useTable)
    {
        if (useTable)
        {
            Browser.MountTestComponent<VirtualizationFilterGrowthTable>();
        }
        else
        {
            Browser.MountTestComponent<VirtualizationFilterGrowth>();
        }
        var js = (IJavaScriptExecutor)Browser;

        Browser.True(() => Browser.Exists(By.Id("filter-row-0")).Displayed, TimeSpan.FromSeconds(10));

        var input = Browser.Exists(By.Id("filter-input"));
        input.SendKeys("fizz");
        Browser.Contains("334 rows", () => Browser.Exists(By.Id("visible-count")).Text);

        ScrollContainerWithWheelTo(js, Browser.Exists(By.Id("filter-list")), 3000);
        Browser.True(
            () => (long)js.ExecuteScript("return Math.round(document.getElementById('filter-list').scrollTop)") >= 2900,
            TimeSpan.FromSeconds(10));

        // Wait for the observer/.NET round trip to render the scrolled window,
        // not just for the assigned scrollTop value.
        Browser.True(
            () => (bool)js.ExecuteScript(
                "return !document.getElementById('filter-row-0') && Array.from(document.querySelectorAll('[id^=\"filter-row-\"]')).some(el => parseInt(el.id.split('-').pop()) > 50);"),
            TimeSpan.FromSeconds(10),
            "The filtered window should render around row 300 before the list grows");

        // Clearing the filter grows the list. Regardless of the growth handling, a
        // scripted scroll back to the top must move the rendered window with it.
        Browser.Exists(By.Id("clear-filter")).Click();
        Browser.Contains("1000 rows", () => Browser.Exists(By.Id("visible-count")).Text);

        Browser.Exists(By.Id("back-to-top")).Click();

        Browser.True(
            () => Browser.FindElements(By.Id("filter-row-0")).Any(element => element.Displayed),
            TimeSpan.FromSeconds(10),
            "Back to top should render the first rows instead of leaving the viewport blank");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FilterGrowth_KeepsScrollPosition(bool useItemsProvider)
    {
        Browser.MountTestComponent<VirtualizationFilterGrowth>(useItemsProvider ? "items-provider" : null);
        var js = (IJavaScriptExecutor)Browser;

        Browser.True(() => Browser.Exists(By.Id("filter-row-0")).Displayed, TimeSpan.FromSeconds(10));

        Browser.Exists(By.Id("filter-input")).SendKeys("fizz");
        Browser.Contains("334 rows", () => Browser.Exists(By.Id("visible-count")).Text);

        ScrollContainerWithWheelTo(js, Browser.Exists(By.Id("filter-list")), 3000);
        Browser.True(
            () => (bool)js.ExecuteScript(
                "return !document.getElementById('filter-row-0') && Array.from(document.querySelectorAll('[id^=\"filter-row-\"]')).some(el => parseInt(el.id.split('-').pop()) > 50);"),
            TimeSpan.FromSeconds(10),
            "The filtered window should render around row 300 before the list grows");
        var scrollTopBeforeGrowth = (long)js.ExecuteScript("return Math.round(document.getElementById('filter-list').scrollTop)");

        Browser.Exists(By.Id("clear-filter")).Click();
        Browser.Contains("1000 rows", () => Browser.Exists(By.Id("visible-count")).Text);

        Browser.True(
            () => Browser.FindElements(By.Id("filter-row-100")).Any(element => element.Displayed),
            TimeSpan.FromSeconds(10),
            "Clearing the filter should keep the viewport at the same scroll offset");
        Assert.InRange(
            (long)js.ExecuteScript("return Math.round(document.getElementById('filter-list').scrollTop)"),
            scrollTopBeforeGrowth - 30,
            scrollTopBeforeGrowth + 30);
    }

    [Theory]
    [InlineData("fizz", 334)]
    [InlineData("not-tenth", 900)]
    public void FilterGrowth_AtEndKeepsLastItemVisible(string filter, int filteredCount)
    {
        Browser.MountTestComponent<VirtualizationFilterGrowth>();

        var container = Browser.Exists(By.Id("filter-list"));
        var js = (IJavaScriptExecutor)Browser;
        Browser.True(() => Browser.Exists(By.Id("filter-row-0")).Displayed, TimeSpan.FromSeconds(10));

        Browser.Exists(By.Id("filter-input")).SendKeys(filter);
        Browser.Contains($"{filteredCount} rows", () => Browser.Exists(By.Id("visible-count")).Text);

        ScrollContainerWithWheelTo(js, container, 30000);
        Browser.True(
            () => (bool)js.ExecuteScript(
                "var container = document.getElementById('filter-list'); return container.scrollTop + container.clientHeight >= container.scrollHeight - 2 && document.getElementById('filter-row-999') !== null;"),
            TimeSpan.FromSeconds(10),
            "The filtered list should be scrolled to its last item");

        Browser.Exists(By.Id("clear-filter")).Click();
        Browser.Contains("1000 rows", () => Browser.Exists(By.Id("visible-count")).Text);

        Browser.True(
            () => (bool)js.ExecuteScript(
                "var container = document.getElementById('filter-list'); var row = document.getElementById('filter-row-999'); return row !== null && row.getBoundingClientRect().bottom <= container.getBoundingClientRect().bottom && row.getBoundingClientRect().bottom > container.getBoundingClientRect().bottom - 35;"),
            TimeSpan.FromSeconds(10),
            "Clearing the filter at the end should keep the last item visible at the end");
    }

    [Fact]
    public void DynamicContent_PrependAndEditFirstLoadedItem_VisibleItemsStayInPlace()
    {
        Browser.MountTestComponent<VirtualizationPrependAndEdit>();

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;
        ScrollContainerWithWheelTo(js, container, 5000);
        Browser.True(
            () => (bool)js.ExecuteScript(
                "return !document.querySelector('#scroll-container [data-index=\"0\"]') && Array.from(document.querySelectorAll('#scroll-container .item')).some(el => parseInt(el.getAttribute('data-index')) > 50);"),
            TimeSpan.FromSeconds(10));

        var renderedItems = container.FindElements(By.CssSelector(".item"));
        var firstLoadedIndex = renderedItems.First().GetDomAttribute("data-index");
        var containerTop = container.Location.Y;
        var containerHeight = container.Size.Height;
        var firstVisibleItem = renderedItems.First(item =>
        {
            var relativeY = item.Location.Y - containerTop;
            return relativeY >= 0 && relativeY < containerHeight;
        });
        var firstVisibleIndex = firstVisibleItem.GetDomAttribute("data-index");
        var firstVisibleTopBefore = firstVisibleItem.Location.Y;

        var editItemInput = Browser.Exists(By.Id("edit-item-index"));
        editItemInput.Clear();
        editItemInput.SendKeys(firstLoadedIndex);
        Browser.Exists(By.Id("prepend-and-edit")).Click();
        Browser.Contains($"updated item {firstLoadedIndex}", () => Browser.Exists(By.Id("status")).Text);

        var updatedItem = container.FindElement(By.CssSelector($".item[data-index='{firstLoadedIndex}']"));
        Browser.Contains($"Updated {firstLoadedIndex}", () => updatedItem.Text);
        var firstVisibleTopAfter = container
            .FindElement(By.CssSelector($".item[data-index='{firstVisibleIndex}']"))
            .Location.Y;
        Assert.True(
            Math.Abs(firstVisibleTopAfter - firstVisibleTopBefore) < 5,
            $"Visible item {firstVisibleIndex} should stay in place when prepending and editing the first loaded item. " +
            $"Before Y: {firstVisibleTopBefore}, After Y: {firstVisibleTopAfter}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CanLimitMaxItemsRendered(bool useAppContext)
    {
        if (useAppContext)
        {
            // This is to test back-compat with the switch added in a .NET 8 patch.
            // Newer applications shouldn't use this technique.
            Browser.MountTestComponent<VirtualizationMaxItemCount_AppContext>();
        }
        else
        {
            Browser.MountTestComponent<VirtualizationMaxItemCount>();
        }

        // Despite having a 600px tall scroll area and 30px high items (600/30=20),
        // we only render 10 items due to the MaxItemCount setting
        var scrollArea = Browser.Exists(By.Id("virtualize-scroll-area"));
        var getItems = () => scrollArea.FindElements(By.ClassName("my-item"));
        Browser.Equal(16, () => getItems().Count);
        Browser.Equal("Id: 0; Name: Thing 0", () => getItems().First().Text);

        // Scrolling still works and loads new data, though there's no guarantee about
        // exactly how many items will show up at any one time
        Browser.ExecuteJavaScript("document.getElementById('virtualize-scroll-area').scrollTop = 300;");
        Browser.NotEqual("Id: 0; Name: Thing 0", () => getItems().First().Text);
        Browser.True(() => getItems().Count > 3 && getItems().Count <= 16);
    }

    [Fact]
    public void CanMutateDataInPlace_Sync()
    {
        Browser.MountTestComponent<VirtualizationDataChanges>();

        // Initial data
        var container = Browser.Exists(By.Id("using-items"));
        Browser.Collection(() => GetPeopleNames(container),
            name => Assert.Equal("Person 1", name),
            name => Assert.Equal("Person 2", name),
            name => Assert.Equal("Person 3", name));

        // Mutate one of them
        var itemToMutate = container.FindElements(By.ClassName("person"))[1];
        itemToMutate.FindElement(By.TagName("button")).Click();

        // See changes
        Browser.Collection(() => GetPeopleNames(container),
            name => Assert.Equal("Person 1", name),
            name => Assert.Equal("Person 2 MUTATED", name),
            name => Assert.Equal("Person 3", name));
    }

    [Fact]
    public void CanMutateDataInPlace_Async()
    {
        Browser.MountTestComponent<VirtualizationDataChanges>();

        // Initial data
        var container = Browser.Exists(By.Id("using-itemsprovider"));
        Browser.Collection(() => GetPeopleNames(container),
            name => Assert.Equal("Person 1", name),
            name => Assert.Equal("Person 2", name),
            name => Assert.Equal("Person 3", name));

        // Mutate one of them
        var itemToMutate = container.FindElements(By.ClassName("person"))[1];
        itemToMutate.FindElement(By.TagName("button")).Click();

        // See changes
        Browser.Collection(() => GetPeopleNames(container),
            name => Assert.Equal("Person 1", name),
            name => Assert.Equal("Person 2 MUTATED", name),
            name => Assert.Equal("Person 3", name));
    }

    [Fact]
    public void CanChangeDataCount_Sync()
    {
        Browser.MountTestComponent<VirtualizationDataChanges>();

        // Initial data
        var container = Browser.Exists(By.Id("using-items"));
        Browser.Collection(() => GetPeopleNames(container),
            name => Assert.Equal("Person 1", name),
            name => Assert.Equal("Person 2", name),
            name => Assert.Equal("Person 3", name));

        // Add another item
        Browser.Exists(By.Id("add-person-to-fixed-list")).Click();

        // See changes
        Browser.Collection(() => GetPeopleNames(container),
            name => Assert.Equal("Person 1", name),
            name => Assert.Equal("Person 2", name),
            name => Assert.Equal("Person 3", name),
            name => Assert.Equal("Person 4", name));
    }

    [Fact]
    public void CanChangeDataCount_Async()
    {
        Browser.MountTestComponent<VirtualizationDataChanges>();

        // Initial data
        var container = Browser.Exists(By.Id("using-itemsprovider"));
        Browser.Collection(() => GetPeopleNames(container),
            name => Assert.Equal("Person 1", name),
            name => Assert.Equal("Person 2", name),
            name => Assert.Equal("Person 3", name));

        // Add another item
        Browser.Exists(By.Id("add-person-to-itemsprovider")).Click();

        // Initially this has no effect because we don't re-query the provider until told to do so
        Browser.Collection(() => GetPeopleNames(container),
            name => Assert.Equal("Person 1", name),
            name => Assert.Equal("Person 2", name),
            name => Assert.Equal("Person 3", name));

        // Request refresh
        Browser.Exists(By.Id("refresh-itemsprovider")).Click();

        // See changes
        Browser.Collection(() => GetPeopleNames(container),
            name => Assert.Equal("Person 1", name),
            name => Assert.Equal("Person 2", name),
            name => Assert.Equal("Person 3", name),
            name => Assert.Equal("Person 4", name));
    }

    [Fact]
    public void CanRefreshItemsProviderResultsInPlace()
    {
        Browser.MountTestComponent<VirtualizationDataChanges>();

        // Mutate the data
        var container = Browser.Exists(By.Id("using-itemsprovider"));
        var itemToMutate = container.FindElements(By.ClassName("person"))[1];
        itemToMutate.FindElement(By.TagName("button")).Click();

        // Verify the mutation was applied
        Browser.Collection(() => GetPeopleNames(container),
            name => Assert.Equal("Person 1", name),
            name => Assert.Equal("Person 2 MUTATED", name),
            name => Assert.Equal("Person 3", name));

        // Refresh and verify the mutation was reverted
        Browser.Exists(By.Id("refresh-itemsprovider")).Click();
        Browser.Collection(() => GetPeopleNames(container),
            name => Assert.Equal("Person 1", name),
            name => Assert.Equal("Person 2", name),
            name => Assert.Equal("Person 3", name));
    }

    [Theory]
    [InlineData("simple-scroll-horizontal")]
    [InlineData("complex-scroll-horizontal")]
    [InlineData("simple-scroll-horizontal-on-parent")]
    [InlineData("complex-scroll-horizontal-on-parent")]
    [InlineData("complex-scroll-horizontal-on-tbody")]
    [InlineData("simple-display-table-scroll-horizontal")]
    [InlineData("complex-display-table-scroll-horizontal")]
    public void CanLoadNewDataWithHorizontalScrollToRight(string containerId)
    {
        Browser.MountTestComponent<VirtualizationDataChanges>();
        var dataSetLengthSelector = new SelectElement(Browser.Exists(By.Id("large-dataset-length")));
        var dataSetLengthLastRendered = () => int.Parse(Browser.FindElement(By.Id("large-dataset-length-lastrendered")).Text, CultureInfo.InvariantCulture);
        var container = Browser.Exists(By.Id(containerId));

        // Scroll to the end of a medium list
        dataSetLengthSelector.SelectByText("1000");
        Browser.Equal(1000, dataSetLengthLastRendered);
        Browser.True(() =>
        {
            ScrollLeftToEnd(Browser, container);
            ScrollTopToEnd(Browser, container);
            return GetPeopleNames(container).Contains("Person 1000");
        });

        Browser.True(() =>
        {
            ScrollLeftToEnd(Browser, container);
            ScrollTopToBeginning(Browser, container);
            return GetPeopleNames(container).Contains("Person 1");
        });
    }

    [Theory]
    [InlineData("simple-scroll-horizontal")]
    [InlineData("complex-scroll-horizontal")]
    [InlineData("simple-scroll-horizontal-on-parent")]
    [InlineData("complex-scroll-horizontal-on-parent")]
    [InlineData("complex-scroll-horizontal-on-tbody")]
    [InlineData("simple-display-table-scroll-horizontal")]
    [InlineData("complex-display-table-scroll-horizontal")]
    [InlineData("removing-many")]
    public void CanExpandDataSetAndRetainScrollPosition(string containerId)
    {
        Browser.MountTestComponent<VirtualizationDataChanges>();
        var dataSetLengthSelector = new SelectElement(Browser.Exists(By.Id("large-dataset-length")));
        var dataSetLengthLastRendered = () => int.Parse(Browser.FindElement(By.Id("large-dataset-length-lastrendered")).Text, CultureInfo.InvariantCulture);
        var container = Browser.Exists(By.Id(containerId));

        // Scroll to the end of a medium list
        dataSetLengthSelector.SelectByText("1000");
        Browser.Equal(1000, dataSetLengthLastRendered);
        Browser.True(() =>
        {
            ScrollTopToEnd(Browser, container);
            return GetPeopleNames(container).Contains("Person 1000");
        });

        // Expand the data set
        dataSetLengthSelector.SelectByText("100000");
        Browser.Equal(100000, dataSetLengthLastRendered);

        // See that the old data is still visible, because the scroll position is preserved as a pixel count,
        // not a scroll percentage
        Browser.True(() => GetPeopleNames(container).Contains("Person 1000"));
    }

    [Theory]
    [InlineData("simple-scroll-horizontal")]
    [InlineData("complex-scroll-horizontal")]
    [InlineData("simple-scroll-horizontal-on-parent")]
    [InlineData("complex-scroll-horizontal-on-parent")]
    [InlineData("complex-scroll-horizontal-on-tbody")]
    [InlineData("simple-display-table-scroll-horizontal")]
    [InlineData("complex-display-table-scroll-horizontal")]
    [InlineData("removing-many")]
    public void CanHandleDataSetShrinkingWithExistingOffsetAlreadyBeyondNewListEnd(string containerId)
    {
        // Represents https://github.com/dotnet/aspnetcore/issues/37245
        Browser.MountTestComponent<VirtualizationDataChanges>();
        var dataSetLengthSelector = new SelectElement(Browser.Exists(By.Id("large-dataset-length")));
        var dataSetLengthLastRendered = () => int.Parse(Browser.FindElement(By.Id("large-dataset-length-lastrendered")).Text, CultureInfo.InvariantCulture);
        var container = Browser.Exists(By.Id(containerId));

        // Scroll to the end of a very long list
        dataSetLengthSelector.SelectByText("100000");
        Browser.Equal(100000, dataSetLengthLastRendered);
        Browser.True(() =>
        {
            ScrollTopToEnd(Browser, container);
            return GetPeopleNames(container).Contains("Person 100000");
        });

        // Now make the dataset much shorter
        // We should automatically have the scroll position reduced to the new maximum
        // Because the new data set is *so much* shorter than the previous one, if bug #37245 were still here,
        // this would take over 30 minutes so the test would fail
        dataSetLengthSelector.SelectByText("25");
        Browser.Equal(25, dataSetLengthLastRendered);
        Browser.True(() => GetPeopleNames(container).Contains("Person 25"));
    }

    [Fact]
    public void ProviderShrinkAfterPrependRendersAllRemainingRowsWithoutScrolling()
    {
        Browser.MountTestComponent<VirtualizationPrependThenShrink>();
        var beforeSpacer = By.CssSelector("#shrink-scroller > :first-child");
        var rows = By.CssSelector("#shrink-scroller > .shrink-row");

        Browser.Equal("A 229", () => Browser.FindElements(rows).LastOrDefault()?.Text);
        AssertSpacerHeight(beforeSpacer, 300);
        var js = (IJavaScriptExecutor)Browser;
        var firstRowOffset = () => Convert.ToDouble(js.ExecuteScript(
            "return document.querySelector('#shrink-scroller .shrink-row').getBoundingClientRect().top - document.querySelector('#shrink-scroller').getBoundingClientRect().top;"),
            CultureInfo.InvariantCulture);
        var originalFirstRowOffset = firstRowOffset();

        // A geometry read during the synchronous restore distinguishes an applied snapshot
        // from a no-op restore call or an offset preserved by native browser anchoring alone.
        js.ExecuteScript("""
            const scroller = document.getElementById('shrink-scroller');
            const virtualize = Blazor._internal.Virtualize;
            const restoreAnchor = virtualize.restoreAnchor;
            let watchRestore = true;
            virtualize.restoreAnchor = (reference, onNextMutation) => {
                if (!watchRestore || onNextMutation) {
                    return restoreAnchor(reference, onNextMutation);
                }

                let measuredAnchor = false;
                const getBounds = scroller.getBoundingClientRect;
                scroller.getBoundingClientRect = () => {
                    measuredAnchor = true;
                    return getBounds.call(scroller);
                };
                try {
                    restoreAnchor(reference, onNextMutation);
                    if (measuredAnchor) {
                        scroller.dataset.anchorRestored = 'true';
                    }
                } finally {
                    delete scroller.getBoundingClientRect;
                }
            };
            window.restoreVirtualizeAnchorProbe = () => {
                watchRestore = false;
                virtualize.restoreAnchor = restoreAnchor;
                delete window.restoreVirtualizeAnchorProbe;
            };
            """);
        try
        {
            Browser.Exists(By.Id("prepend-item")).Click();
            Browser.Exists(By.CssSelector("#shrink-scroller[data-anchor-restored='true']"));
            AssertSpacerHeight(beforeSpacer, 320);
            Browser.True(() => Math.Abs(firstRowOffset() - originalFirstRowOffset) < 1);
        }
        finally
        {
            js.ExecuteScript("window.restoreVirtualizeAnchorProbe();");
        }

        Browser.Exists(By.Id("remove-source-a")).Click();
        var expectedRows = string.Join(", ", Enumerable.Range(0, 22).Select(i => $"B {i}"));
        Browser.Equal(expectedRows, () => string.Join(", ", Browser.FindElements(rows).Select(row => row.Text)));
    }

    [Fact]
    public void ProviderShrinkWithoutPrependRendersAllRemainingSourceBRows()
    {
        Browser.MountTestComponent<VirtualizationPrependThenShrink>();
        var rows = By.CssSelector("#shrink-scroller > .shrink-row");

        Browser.Equal("A 229", () => Browser.FindElements(rows).LastOrDefault()?.Text);
        Browser.Exists(By.Id("remove-source-a")).Click();

        // The original dataset has B 1 through B 21; B 0 is added only by the prepend.
        var expectedRows = string.Join(", ", Enumerable.Range(1, 21).Select(i => $"B {i}"));
        Browser.Equal(expectedRows, () => string.Join(", ", Browser.FindElements(rows).Select(row => row.Text)));
    }

    [Fact]
    public void ProviderShrinkPreservesWindowWhenRemainingTailFillsViewport()
    {
        Browser.MountTestComponent<VirtualizationPrependThenShrink>();
        var beforeSpacer = By.CssSelector("#shrink-scroller > :first-child");
        var rows = By.CssSelector("#shrink-scroller > .shrink-row");

        Browser.Equal("A 229", () => Browser.FindElements(rows).LastOrDefault()?.Text);
        AssertSpacerHeight(beforeSpacer, 300);

        Browser.Exists(By.Id("shrink-to-49")).Click();

        Browser.Equal("A 14", () => Browser.FindElements(rows).FirstOrDefault()?.Text);
        Browser.Equal("B 5", () => Browser.FindElements(rows).LastOrDefault()?.Text);
        AssertSpacerHeight(beforeSpacer, 300);
    }

    private void AssertSpacerHeight(By spacer, int expectedHeight)
    {
        // Allow subpixel variation without accepting a change of even one CSS pixel.
        Browser.Equal((double)expectedHeight, () =>
        {
            var height = Browser.FindElement(spacer).GetCssValue("height");
            return Math.Round(double.Parse(height.AsSpan(0, height.Length - 2), CultureInfo.InvariantCulture));
        });
    }

    [Fact]
    public void EmptyContentRendered_Sync()
    {
        Browser.MountTestComponent<VirtualizationComponent>();
        Browser.Exists(By.Id("no-data-sync"));
    }

    [Fact]
    public void EmptyContentRendered_Async()
    {
        Browser.MountTestComponent<VirtualizationComponent>();
        var finishLoadingWithItemsButton = Browser.Exists(By.Id("finish-loading-button"));
        var finishLoadingWithoutItemsButton = Browser.Exists(By.Id("finish-loading-button-empty"));
        var refreshDataAsync = Browser.Exists(By.Id("refresh-data-async"));

        // Check that no items or placeholders are visible.
        // No data fetches have happened so we don't know how many items there are.
        Browser.Equal(0, GetItemCount);
        Browser.Equal(0, GetPlaceholderCount);

        // Check that <EmptyContent> is not shown while loading
        Browser.DoesNotExist(By.Id("no-data-async"));

        // Load the initial set of items.
        finishLoadingWithItemsButton.Click();

        // Check that <EmptyContent> is still not shown (because there are items loaded)
        Browser.DoesNotExist(By.Id("no-data-async"));

        // Start loading
        refreshDataAsync.Click();

        // Check that <EmptyContent> is not shown
        Browser.DoesNotExist(By.Id("no-data-async"));

        // Simulate 0 items
        finishLoadingWithoutItemsButton.Click();

        // Check that <EmptyContent> is shown
        Browser.Exists(By.Id("no-data-async"));

        int GetItemCount() => Browser.FindElements(By.Id("async-item")).Count;
        int GetPlaceholderCount() => Browser.FindElements(By.Id("async-placeholder")).Count;
    }

    [Fact]
    public void CanElevateEffectiveMaxItemCount_WhenOverscanExceedsMax()
    {
        Browser.MountTestComponent<VirtualizationLargeOverscan>();
        var container = Browser.Exists(By.Id("virtualize-large-overscan"));
        // Wait for the elevated effective max to kick in (>= OverscanCount).
        // Re-query inside the retry loop so we see new items as they render.
        List<int> indices = null;
        Browser.True(() =>
        {
            indices = GetVisibleItemIndices();
            return indices.Count >= 200;
        });

        // Give focus so PageDown works
        container.Click();

        var js = (IJavaScriptExecutor)Browser;
        var lastMaxIndex = -1;
        var lastScrollTop = -1L;

        // Check if we've reached (or effectively reached) the bottom
        var scrollHeight = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
        var clientHeight = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
        var scrollTop = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        while (scrollTop + clientHeight < scrollHeight)
        {
            // Re-query visible items after each scroll so contiguity and
            // progress checks reflect the current DOM state.
            Browser.True(() =>
            {
                indices = GetVisibleItemIndices();
                return IsCurrentViewContiguous(indices);
            });

            // Track progress in indices
            var currentMax = indices.Max();
            Assert.True(currentMax >= lastMaxIndex, $"Unexpected backward movement: previous max {lastMaxIndex}, current max {currentMax}.");
            lastMaxIndex = currentMax;

            // Send PageDown
            container.SendKeys(Keys.PageDown);

            // Wait for scrollTop to change (progress) to avoid infinite loop
            var prevScrollTop = scrollTop;
            Browser.True(() =>
            {
                var st = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
                if (st > prevScrollTop)
                {
                    lastScrollTop = st;
                    return true;
                }
                return false;
            });
            scrollHeight = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
            clientHeight = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
            scrollTop = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        }

        // Final contiguous assertion at bottom
        Browser.True(() => IsCurrentViewContiguous());

        // Helper: check visible items contiguous with no holes
        bool IsCurrentViewContiguous(List<int> existingIndices = null)
        {
            var indices = existingIndices ?? GetVisibleItemIndices();
            if (indices.Count == 0)
            {
                return false;
            }

            if (indices[^1] - indices[0] != indices.Count - 1)
            {
                return false;
            }
            for (var i = 1; i < indices.Count; i++)
            {
                if (indices[i] - indices[i - 1] != 1)
                {
                    return false;
                }
            }
            return true;
        }

        List<int> GetVisibleItemIndices()
        {
            var elements = container.FindElements(By.CssSelector(".large-overscan-item"));
            var list = new List<int>(elements.Count);
            foreach (var el in elements)
            {
                try
                {
                    var text = el.Text;
                    if (text.StartsWith("Item ", StringComparison.Ordinal))
                    {
                        if (int.TryParse(text.AsSpan(5), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                        {
                            list.Add(value);
                        }
                    }
                }
                catch (StaleElementReferenceException)
                {
                    // With variable-height support, item heights are measured and reported back to .NET,
                    // which recalculates spacer heights. This causes more frequent re-renders during scroll,
                    // and DOM elements can be replaced mid-iteration. Skipping stale elements is fine since
                    // the test collects indices across multiple scroll positions.
                }
            }
            return list;
        }
    }

    private string[] GetPeopleNames(IWebElement container)
    {
        var peopleElements = container.FindElements(By.CssSelector(".person span"));
        return peopleElements.Select(element => element.Text).ToArray();
    }

    private static void ScrollTopToEnd(IWebDriver browser, IWebElement elem)
    {
        var js = (IJavaScriptExecutor)browser;
        js.ExecuteScript("arguments[0].scrollTop = arguments[0].scrollHeight", elem);
    }

    private static void ScrollTopToBeginning(IWebDriver browser, IWebElement elem)
    {
        var js = (IJavaScriptExecutor)browser;
        js.ExecuteScript("arguments[0].scrollTop = 0", elem);
    }

    private static void ScrollLeftToEnd(IWebDriver Browser, IWebElement elem)
    {
        var js = (IJavaScriptExecutor)Browser;
        js.ExecuteScript("arguments[0].scrollLeft = arguments[0].scrollWidth", elem);
    }

    private void ScrollToOffsetWithStabilization(
        IWebElement container,
        double targetScrollTop,
        int minFirstRenderedIndexExclusive)
    {
        ScrollToOffsetWithStabilization(container, targetScrollTop, () =>
        {
            var items = container.FindElements(By.CssSelector(".item"));
            if (items.Count == 0)
            {
                return false;
            }

            var indexText = items.First().GetDomAttribute("data-index");
            return indexText != null
                && int.TryParse(indexText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)
                && index > minFirstRenderedIndexExclusive;
        });
    }

    private void ScrollToOffsetWithStabilization(
        IWebElement container,
        double targetScrollTop,
        Func<bool> itemCheckPredicate)
    {
        var js = (IJavaScriptExecutor)Browser;

        container.Click();
        Browser.True(() =>
        {
            js.ExecuteScript("arguments[0].scrollTop = arguments[1];", container, targetScrollTop);

            var currentScrollTop = Convert.ToDouble(
                js.ExecuteScript("return arguments[0].scrollTop;", container),
                CultureInfo.InvariantCulture);
            if (currentScrollTop + 1 < targetScrollTop)
            {
                return false;
            }

            return itemCheckPredicate();
        });

        WaitForScrollStabilization(container);
    }

    /// <summary>
    /// Jumps to end using a single End key press, then waits for scroll position to stabilize.
    /// With the measurement-based scroll compensation in Virtualize, a single End press converges
    /// to the true bottom automatically. For async mode, handles loading data when placeholders appear.
    /// </summary>
    private void JumpToEndWithStabilization(
        IWebElement container,
        Func<bool> hasPlaceholders,
        Action loadData,
        int maxLoadRounds = 10)
    {
        var js = (IJavaScriptExecutor)Browser;

        // Ensure container has focus for keyboard input
        container.Click();

        // Single End key press — the scroll compensation in Virtualize should converge to the bottom
        container.SendKeys(Keys.End);

        var endPollCount = 0;
        var endDiagnostics = new System.Text.StringBuilder();
        try
        {
            Browser.True(() =>
            {
                endPollCount++;
                if (hasPlaceholders?.Invoke() == true)
                {
                    endDiagnostics.AppendLine(CultureInfo.InvariantCulture, $"  poll #{endPollCount}: placeholders visible, loading data...");
                    loadData?.Invoke();
                    return false;
                }

                // Check if spacerAfter has essentially zero height (truly at the end).
                var metrics = (IReadOnlyDictionary<string, object>)js.ExecuteScript(
                    "var c = arguments[0]; var spacers = c.querySelectorAll('[aria-hidden]');" +
                    "return { spacerAfterHeight: spacers.length >= 2 ? spacers[spacers.length - 1].offsetHeight : 999," +
                    "  spacerBeforeHeight: spacers.length >= 1 ? spacers[0].offsetHeight : -1," +
                    "  overflowAnchor: getComputedStyle(c).overflowAnchor || 'N/A'," +
                    "  scrollTop: c.scrollTop, scrollHeight: c.scrollHeight, clientHeight: c.clientHeight };",
                    container);
                var spacerAfterHeight = Convert.ToDouble(metrics["spacerAfterHeight"], CultureInfo.InvariantCulture);
                var spacerBeforeHeight = Convert.ToDouble(metrics["spacerBeforeHeight"], CultureInfo.InvariantCulture);
                var overflowAnchor = metrics["overflowAnchor"]?.ToString() ?? "N/A";
                var scrollTop = Convert.ToDouble(metrics["scrollTop"], CultureInfo.InvariantCulture);
                var scrollHeight = Convert.ToDouble(metrics["scrollHeight"], CultureInfo.InvariantCulture);
                var clientHeight = Convert.ToDouble(metrics["clientHeight"], CultureInfo.InvariantCulture);
                var remaining = scrollHeight - scrollTop - clientHeight;
                endDiagnostics.AppendLine(CultureInfo.InvariantCulture, $"  poll #{endPollCount}: spacerAfter={spacerAfterHeight:F1}, spacerBefore={spacerBeforeHeight:F1}, scrollTop={scrollTop:F1}, scrollHeight={scrollHeight:F1}, clientHeight={clientHeight:F1}, remaining={remaining:F1}, overflowAnchor={overflowAnchor}");

                return spacerAfterHeight < 1;
            });
        }
        catch (Exception ex)
        {
            throw new Exception(
                $"JumpToEnd convergence failed after {endPollCount} polls.\n{endDiagnostics}", ex);
        }

        // Wait for scroll position to stabilize (compensation convergence)
        WaitForScrollStabilization(container);
    }

    /// <summary>
    /// Jumps to start using a single Home key press, then waits for scroll to reach the top.
    /// For async mode, handles loading data when placeholders appear.
    /// </summary>
    private void JumpToStartWithStabilization(
        IWebElement container,
        Func<bool> hasPlaceholders,
        Action loadData,
        Func<bool> isFirstItemVisible,
        int maxLoadRounds = 10)
    {
        var js = (IJavaScriptExecutor)Browser;

        // Ensure container has focus for keyboard input
        container.Click();

        // Single Home key press
        container.SendKeys(Keys.Home);

        // Wait until we truly reach the start of the list
        var startPollCount = 0;
        var startDiagnostics = new System.Text.StringBuilder();
        try
        {
            Browser.True(() =>
            {
                startPollCount++;
                // Handle async loading: if placeholders are visible, load data
                if (hasPlaceholders?.Invoke() == true)
                {
                    startDiagnostics.AppendLine(CultureInfo.InvariantCulture, $"  poll #{startPollCount}: placeholders visible, loading data...");
                    loadData?.Invoke();
                    return false;
                }

                // Check if spacerBefore has essentially zero height (truly at the start).
                var metrics = (IReadOnlyDictionary<string, object>)js.ExecuteScript(
                    "var c = arguments[0]; var spacers = c.querySelectorAll('[aria-hidden]');" +
                    "return { spacerBeforeHeight: spacers.length >= 1 ? spacers[0].offsetHeight : 999," +
                    "  scrollTop: c.scrollTop, scrollHeight: c.scrollHeight, clientHeight: c.clientHeight };",
                    container);
                var spacerBeforeHeight = Convert.ToDouble(metrics["spacerBeforeHeight"], CultureInfo.InvariantCulture);
                var scrollTop = Convert.ToDouble(metrics["scrollTop"], CultureInfo.InvariantCulture);
                var scrollHeight = Convert.ToDouble(metrics["scrollHeight"], CultureInfo.InvariantCulture);
                var clientHeight = Convert.ToDouble(metrics["clientHeight"], CultureInfo.InvariantCulture);
                startDiagnostics.AppendLine(CultureInfo.InvariantCulture, $"  poll #{startPollCount}: spacerBefore={spacerBeforeHeight:F1}, scrollTop={scrollTop:F1}, scrollHeight={scrollHeight:F1}, clientHeight={clientHeight:F1}");

                return spacerBeforeHeight < 1;
            });
        }
        catch (Exception ex)
        {
            throw new Exception(
                $"JumpToStart convergence failed after {startPollCount} polls.\n{startDiagnostics}", ex);
        }

        // Wait for scroll position to stabilize
        WaitForScrollStabilization(container);
    }

    /// <summary>
    /// Waits for the scroll position to stop changing (stabilize within 1px across consecutive checks).
    /// </summary>
    private void WaitForScrollStabilization(IWebElement container)
    {
        var js = (IJavaScriptExecutor)Browser;
        double lastScrollTop = -1;
        Browser.True(() =>
        {
            var current = Convert.ToDouble(js.ExecuteScript("return arguments[0].scrollTop;", container), CultureInfo.InvariantCulture);
            if (Math.Abs(current - lastScrollTop) < 1 && lastScrollTop >= 0)
            {
                return true;
            }

            lastScrollTop = current;
            return false;
        });
    }

    [Theory]
    [InlineData(false)]  // sync
    [InlineData(true)]   // async
    public void VariableHeight_CanJumpToEndAndStart(bool useAsync)
    {
        IWebElement container;
        IWebElement finishLoadingButton = null;
        string itemClass, placeholderClass, firstItemId, lastItemId;

        if (useAsync)
        {
            Browser.MountTestComponent<VirtualizationVariableHeightAsync>();
            container = Browser.Exists(By.Id("async-variable-container"));
            finishLoadingButton = Browser.Exists(By.Id("finish-loading"));
            itemClass = ".async-variable-item";
            placeholderClass = ".async-variable-placeholder";
            firstItemId = "async-variable-item-0";
            lastItemId = "async-variable-item-999";

            finishLoadingButton.Click();
        }
        else
        {
            Browser.MountTestComponent<VirtualizationVariableHeight>();
            container = Browser.Exists(By.Id("variable-height-container"));
            itemClass = ".variable-height-item";
            placeholderClass = null;
            firstItemId = "variable-item-0";
            lastItemId = "variable-item-999";
        }

        Browser.True(() => GetElementCount(container, itemClass) > 0);

        // Jump to end
        var hasPlaceholders = useAsync ? () => GetElementCount(container, placeholderClass) > 0 : (Func<bool>)null;
        var loadData = useAsync ? () => finishLoadingButton.Click() : (Action)null;
        JumpToEndWithStabilization(container, hasPlaceholders, loadData);
        Browser.True(() => GetElementCount(container, itemClass) > 0);
        Browser.True(() => container.FindElements(By.Id(lastItemId)).Count > 0);

        // Jump back to start using shared helper
        JumpToStartWithStabilization(
            container,
            hasPlaceholders,
            loadData,
            () => container.FindElements(By.Id(firstItemId)).Count > 0);
        Browser.True(() => GetElementCount(container, itemClass) > 0);
        Browser.True(() => container.FindElements(By.Id(firstItemId)).Count > 0);
    }

    [Fact]
    public void VariableHeight_ItemsRenderWithCorrectHeights()
    {
        Browser.MountTestComponent<VirtualizationVariableHeight>();

        var container = Browser.Exists(By.Id("variable-height-container"));
        Browser.True(() => GetElementCount(container, ".variable-height-item") > 0);

        // Check that item 0 has the expected height (20px from our test data: 20 + (0*37%1981) = 20)
        var item0 = container.FindElement(By.Id("variable-item-0"));
        var style0 = item0.GetDomAttribute("style");
        Assert.Contains("height: 20px", style0);

        // Check that item 1 has the expected height (57px from our test data: 20 + (1*37%1981) = 57)
        var item1 = container.FindElement(By.Id("variable-item-1"));
        var style1 = item1.GetDomAttribute("style");
        Assert.Contains("height: 57px", style1);
    }

    [Fact]
    public void DynamicContent_ItemHeightChangesUpdateLayout()
    {
        Browser.MountTestComponent<VirtualizationDynamicContent>();

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;
        var status = Browser.Exists(By.Id("status"));

        // Wait for items to render
        Browser.True(() => GetElementCount(container, ".item") > 0);

        // Get position of item 3 before expansion
        var item3TopBefore = container.FindElement(By.CssSelector("[data-index='3']")).Location.Y;

        // Expand item 2
        Browser.Exists(By.Id("expand-item-2")).Click();
        Browser.Equal("Item 2 expanded via button", () => status.Text);

        // Verify item 2 now has expanded content
        var item2 = container.FindElement(By.CssSelector("[data-index='2']"));
        Assert.Single(item2.FindElements(By.CssSelector(".expanded-content")));

        // Verify item 3 moved down (not overlapping with expanded item 2)
        var item3TopAfter = container.FindElement(By.CssSelector("[data-index='3']")).Location.Y;
        Assert.True(item3TopAfter > item3TopBefore,
            $"Item 3 should have moved down after item 2 expanded. Before: {item3TopBefore}, After: {item3TopAfter}");

        js.ExecuteScript("arguments[0].scrollTop = 200", container);
        AssertScrollTop(js, container, st => st >= 200, "scrollTop >= 200");
        js.ExecuteScript("arguments[0].scrollTop = 0", container);
        AssertScrollTop(js, container, st => st == 0, "scrollTop == 0");

        // Item 2 should still be expanded after scrolling
        item2 = container.FindElement(By.CssSelector("[data-index='2']"));
        Assert.Single(item2.FindElements(By.CssSelector(".expanded-content")));
    }

    [Fact]
    public void DynamicContent_ExpandingOffScreenItemDoesNotAffectVisibleItems()
    {
        Browser.MountTestComponent<VirtualizationDynamicContent>();

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;
        var status = Browser.Exists(By.Id("status"));
        Browser.True(() => GetElementCount(container, ".item") > 0);

        // Scroll to the very bottom so item 2 is virtualized out of the DOM.
        // Retry since spacer recalculation may shift scrollTop as items are measured.
        Browser.True(() =>
        {
            var sh = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
            ScrollContainer(js, container, (int)sh);
            var scrollTop = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
            var clientHeight = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
            return scrollTop >= sh - clientHeight - 1;
        }, TimeSpan.FromSeconds(10));

        // Wait for virtualization to converge after scrolling to bottom
        Browser.True(() => container.FindElements(By.CssSelector("[data-index='2']")).Count == 0,
            TimeSpan.FromSeconds(10));

        // Get the position of a visible item before expanding the off-screen item
        var visibleItems = container.FindElements(By.CssSelector(".item"));
        var firstVisibleItem = visibleItems.First();
        var firstVisibleTopBefore = firstVisibleItem.Location.Y;
        var firstVisibleIndex = firstVisibleItem.GetDomAttribute("data-index");

        // Expand item 2 (which should be above the visible area)
        Browser.Exists(By.Id("expand-item-2")).Click();
        Browser.Equal("Item 2 expanded via button", () => status.Text);

        // Verify the visible item position didn't change
        var sameItem = container.FindElement(By.CssSelector($"[data-index='{firstVisibleIndex}']"));
        var firstVisibleTopAfter = sameItem.Location.Y;

        // The visible items should stay in place (or very close, allowing for minor reflow)
        Assert.True(Math.Abs(firstVisibleTopAfter - firstVisibleTopBefore) < 5,
            $"Visible item should not have moved when off-screen item expanded. Before: {firstVisibleTopBefore}, After: {firstVisibleTopAfter}");
    }

    [Fact]
    public virtual void DynamicContent_PrependItemsWhileScrolledToMiddle_VisibleItemsStayInPlace()
    {
        Browser.MountTestComponent<VirtualizationDynamicContent>();

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;
        Browser.True(() => GetElementCount(container, ".item") > 0);

        // Scroll past the overscan window to force true virtualization.
        ScrollToOffsetWithStabilization(container, targetScrollTop: 5000, minFirstRenderedIndexExclusive: 10);

        // Record the first visible item and its Y position.
        var containerRect = container.Location;
        var containerHeight = container.Size.Height;
        var visibleItems = container.FindElements(By.CssSelector(".item"));
        string firstVisibleIndex = null;
        int firstVisibleTopBefore = 0;
        foreach (var item in visibleItems)
        {
            var relativeY = item.Location.Y - containerRect.Y;
            if (relativeY >= 0 && relativeY < containerHeight)
            {
                firstVisibleIndex = item.GetDomAttribute("data-index");
                firstVisibleTopBefore = item.Location.Y;
                break;
            }
        }
        Assert.NotNull(firstVisibleIndex);

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);

        // The visible item should stay in place after prepend.
        var sameItem = container.FindElement(By.CssSelector($"[data-index='{firstVisibleIndex}']"));
        var firstVisibleTopAfter = sameItem.Location.Y;

        Assert.True(Math.Abs(firstVisibleTopAfter - firstVisibleTopBefore) < 5,
            $"Visible item {firstVisibleIndex} should not move when items are prepended above. " +
            $"Before Y: {firstVisibleTopBefore}, After Y: {firstVisibleTopAfter}");

        Browser.True(() => container.FindElements(By.CssSelector(".item")).Count > 0);

        // Verify prepended items are reachable at the top.
        ScrollUntil(js, container, () => ScrollContainerWithWheelTo(js, container, 0),
            st => st == 0, "scrollTop == 0 after wheel scroll");
        AssertScrollTop(js, container, st => st == 0, "scrollTop == 0");
        Browser.True(() => container.FindElements(By.CssSelector("[data-index='-10']")).Count > 0);
        var topItems = container.FindElements(By.CssSelector(".item"));
        Assert.True(topItems.Count > 0, "Should render items after scrolling back to top.");
    }

    [Fact]
    public void DynamicContent_AppendItemsWhileScrolledToMiddle_VisibleItemsStayInPlace()
    {
        Browser.MountTestComponent<VirtualizationDynamicContent>();

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;
        Browser.True(() => GetElementCount(container, ".item") > 0);

        // Scroll past the overscan window to force true virtualization.
        ScrollToOffsetWithStabilization(container, targetScrollTop: 5000, minFirstRenderedIndexExclusive: 10);
        var visibleItems = container.FindElements(By.CssSelector(".item"));
        var firstVisible = visibleItems.First();
        var firstVisibleIndex = firstVisible.GetDomAttribute("data-index");
        var firstVisibleTopBefore = firstVisible.Location.Y;
        var scrollTopBefore = (long)js.ExecuteScript("return arguments[0].scrollTop", container);

        Browser.Exists(By.Id("append-items")).Click();
        Browser.Contains("Appended 10 items", () => Browser.Exists(By.Id("status")).Text);

        // Appending below the viewport should not affect visible items.
        var sameItem = container.FindElement(By.CssSelector($"[data-index='{firstVisibleIndex}']"));
        var firstVisibleTopAfter = sameItem.Location.Y;
        var scrollTopAfter = (long)js.ExecuteScript("return arguments[0].scrollTop", container);

        Assert.True(Math.Abs(firstVisibleTopAfter - firstVisibleTopBefore) < 5,
            $"Visible item {firstVisibleIndex} should not move when items are appended below. " +
            $"Before: {firstVisibleTopBefore}, After: {firstVisibleTopAfter}");
        Assert.True(Math.Abs(scrollTopAfter - scrollTopBefore) < 5,
            $"scrollTop should not change when appending below viewport. " +
            $"Before: {scrollTopBefore}, After: {scrollTopAfter}");
    }

    [Fact]
    public void DynamicContent_PrependItemsWhileAtTop_NewItemsAppearAtTop()
    {
        Browser.MountTestComponent<VirtualizationDynamicContent>();

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;
        Browser.True(() => GetElementCount(container, ".item") > 0);

        // Verify we're at the top.
        Assert.Equal(0, (long)js.ExecuteScript("return arguments[0].scrollTop", container));

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);

        // At scrollTop=0, the natural floor prevents native anchoring from compensating — new items
        // appear at the top and old items shift down. This is the default AnchorMode.Start behavior.
        // In contrast, AnchorMode.None compensates scrollTop so old items stay in view.
        var scrollTopAfter = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        Assert.True(scrollTopAfter < 50,
            $"scrollTop should stay near 0 at the natural floor, but was {scrollTopAfter}");

        // The prepended items should become visible after the IO callback triggers re-render.
        Browser.True(() => container.FindElements(By.CssSelector("[data-index='-10']")).Count > 0);
    }

    [Fact]
    public void DynamicContent_AppendItemsWhileAtBottom_ViewportStaysStable()
    {
        Browser.MountTestComponent<VirtualizationDynamicContent>();

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;
        Browser.True(() => GetElementCount(container, ".item") > 0);

        // Scroll to the bottom edge.
        js.ExecuteScript("arguments[0].scrollTop = arguments[0].scrollHeight", container);
        Browser.True(() =>
        {
            var scrollTop = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
            var scrollHeight = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
            var clientHeight = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
            return scrollHeight - scrollTop - clientHeight < 2;
        });

        var scrollTopBefore = (long)js.ExecuteScript("return arguments[0].scrollTop", container);

        Browser.Exists(By.Id("append-items")).Click();
        Browser.Contains("Appended 10 items", () => Browser.Exists(By.Id("status")).Text);

        // Default AnchorMode is Beginning, which only pins the top edge.
        // The viewport should NOT converge to the new bottom. With a small
        // append (10 items × 50px = 500px), scrollTop should not increase
        // significantly. Allow tolerance for spacer recalculation settling.
        var scrollTopAfter = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        var scrollHeightAfter = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
        var clientHeightAfter = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
        var gapAfter = scrollHeightAfter - scrollTopAfter - clientHeightAfter;

        // If convergence were active, gap would be ~0 (chased to bottom).
        // Without convergence, the 500px of new items creates a visible gap.
        Assert.True(gapAfter > 50,
            $"Default Beginning mode: should not converge to bottom after small append. " +
            $"scrollTop before: {scrollTopBefore}, after: {scrollTopAfter}, " +
            $"scrollHeight: {scrollHeightAfter}, gap: {gapAfter}");
    }

    [Fact]
    public void VariableHeight_ContainerResizeWorks()
    {
        Browser.MountTestComponent<VirtualizationVariableHeight>();

        var container = Browser.Exists(By.Id("variable-height-container"));
        var resizeStatus = Browser.Exists(By.Id("resize-status"));
        var js = (IJavaScriptExecutor)Browser;
        Browser.True(() => GetElementCount(container, ".variable-height-item") > 0);

        Browser.Exists(By.Id("resize-large")).Click();
        Browser.Equal("Container resized to 400px", () => resizeStatus.Text);
        var containerHeight = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
        Assert.Equal(400, containerHeight);

        // Scroll to end and verify last item
        JumpToEndWithStabilization(container, hasPlaceholders: null, loadData: null);
        Browser.True(() => container.FindElements(By.Id("variable-item-999")).Count > 0);

        Browser.Exists(By.Id("resize-small")).Click();
        Browser.Equal("Container resized to 100px", () => resizeStatus.Text);
        containerHeight = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
        Assert.Equal(100, containerHeight);

        JumpToStartWithStabilization(
            container,
            hasPlaceholders: null,
            loadData: null,
            () => container.FindElements(By.Id("variable-item-0")).Count > 0);
        Browser.True(() => container.FindElements(By.Id("variable-item-0")).Count > 0);
    }

    [Fact]
    public void VariableHeightAsync_LoadsItemsWithCorrectHeights()
    {
        Browser.MountTestComponent<VirtualizationVariableHeightAsync>();

        var container = Browser.Exists(By.Id("async-variable-container"));
        var finishLoadingButton = Browser.Exists(By.Id("finish-loading"));

        Browser.Equal(0, () => GetElementCount(container, ".async-variable-item"));
        Browser.Equal(0, () => GetElementCount(container, ".async-variable-placeholder"));

        finishLoadingButton.Click();
        Browser.True(() => GetElementCount(container, ".async-variable-item") > 0);

        // Verify first item has correct variable height (25 + (0 * 11 % 31) = 25px)
        var item0 = container.FindElement(By.Id("async-variable-item-0"));
        Assert.Contains("height: 25px", item0.GetDomAttribute("style"));

        // Verify second item has different height (25 + (1 * 11 % 31) = 36px)
        var item1 = container.FindElement(By.Id("async-variable-item-1"));
        Assert.Contains("height: 36px", item1.GetDomAttribute("style"));
    }

    [Fact]
    public void VariableHeightAsync_RtlLayoutWorks()
    {
        Browser.MountTestComponent<VirtualizationVariableHeightAsync>();

        var container = Browser.Exists(By.Id("async-variable-container"));
        var finishLoadingButton = Browser.Exists(By.Id("finish-loading"));
        var js = (IJavaScriptExecutor)Browser;

        Browser.Exists(By.Id("toggle-rtl")).Click();
        Browser.Equal("Direction: RTL", () => Browser.Exists(By.Id("direction-status")).Text);

        finishLoadingButton.Click();
        Browser.True(() => GetElementCount(container, ".async-variable-item") > 0);
        JumpToEndWithStabilization(
            container,
            () => GetElementCount(container, ".async-variable-placeholder") > 0,
            () => finishLoadingButton.Click());
        Browser.True(() => container.FindElements(By.Id("async-variable-item-999")).Count > 0);
        JumpToStartWithStabilization(
            container,
            () => GetElementCount(container, ".async-variable-placeholder") > 0,
            () => finishLoadingButton.Click(),
            () => container.FindElements(By.Id("async-variable-item-0")).Count > 0);
        Browser.True(() => container.FindElements(By.Id("async-variable-item-0")).Count > 0);
    }

    [Fact]
    public void VariableHeightAsync_CollectionMutationWorks()
    {
        Browser.MountTestComponent<VirtualizationVariableHeightAsync>();

        var container = Browser.Exists(By.Id("async-variable-container"));
        var finishLoadingButton = Browser.Exists(By.Id("finish-loading"));
        var addItemStartButton = Browser.Exists(By.Id("add-item-start"));
        var removeItemMiddleButton = Browser.Exists(By.Id("remove-item-middle"));
        var refreshButton = Browser.Exists(By.Id("refresh-data"));
        var totalItemCount = Browser.Exists(By.Id("total-item-count"));
        var js = (IJavaScriptExecutor)Browser;

        finishLoadingButton.Click();
        Browser.True(() => GetElementCount(container, ".async-variable-item") > 0);
        Browser.Equal("Total: 1000", () => totalItemCount.Text);
        var firstItem = container.FindElement(By.Id("async-variable-item-0"));
        Assert.Contains("height: 25px", firstItem.GetDomAttribute("style")); // 25 + 0*11%31 = 25px

        // Add item at START with distinctive 100px height
        addItemStartButton.Click();
        Browser.Equal("Total: 1001", () => totalItemCount.Text);

        refreshButton.Click();
        Browser.True(() =>
        {
            finishLoadingButton.Click();
            return container.FindElements(By.Id("async-variable-item-0")).Count > 0;
        }, TimeSpan.FromSeconds(5), "New item-0 should render at top after prepend");

        firstItem = container.FindElement(By.Id("async-variable-item-0"));
        Assert.Contains("height: 100px", firstItem.GetDomAttribute("style"));
        var secondItem = container.FindElement(By.Id("async-variable-item-1"));
        Assert.Contains("height: 25px", secondItem.GetDomAttribute("style"));

        removeItemMiddleButton.Click();
        Browser.Equal("Total: 1000", () => totalItemCount.Text);

        refreshButton.Click();
        finishLoadingButton.Click();
        JumpToEndWithStabilization(
            container,
            () => GetElementCount(container, ".async-variable-placeholder") > 0,
            () => finishLoadingButton.Click());
        Browser.True(() => container.FindElements(By.Id("async-variable-item-999")).Count > 0);

        JumpToStartWithStabilization(
            container,
            () => GetElementCount(container, ".async-variable-placeholder") > 0,
            () => finishLoadingButton.Click(),
            () => container.FindElements(By.Id("async-variable-item-0")).Count > 0);

        firstItem = container.FindElement(By.Id("async-variable-item-0"));
        Assert.Contains("height: 100px", firstItem.GetDomAttribute("style"));
    }

    [Fact]
    public void VariableHeightAsync_SmallItemCountsWork()
    {
        Browser.MountTestComponent<VirtualizationVariableHeightAsync>();

        var container = Browser.Exists(By.Id("async-variable-container"));
        var finishLoadingButton = Browser.Exists(By.Id("finish-loading"));
        var setCount0Button = Browser.Exists(By.Id("set-count-0"));
        var setCount1Button = Browser.Exists(By.Id("set-count-1"));
        var setCount5Button = Browser.Exists(By.Id("set-count-5"));
        var refreshButton = Browser.Exists(By.Id("refresh-data"));
        var totalItemCount = Browser.Exists(By.Id("total-item-count"));

        finishLoadingButton.Click();
        Browser.True(() => GetElementCount(container, ".async-variable-item") > 0);
        Browser.Equal("Total: 1000", () => totalItemCount.Text);

        // Empty list (0 items) - should show EmptyContent
        setCount0Button.Click();
        Browser.Equal("Total: 0", () => totalItemCount.Text);
        refreshButton.Click();
        finishLoadingButton.Click();
        Browser.Equal(0, () => GetElementCount(container, ".async-variable-item"));
        Browser.Exists(By.Id("no-data"));

        // Single item
        setCount1Button.Click();
        Browser.Equal("Total: 1", () => totalItemCount.Text);
        refreshButton.Click();
        finishLoadingButton.Click();
        Browser.Equal(1, () => GetElementCount(container, ".async-variable-item"));
        Browser.DoesNotExist(By.Id("no-data"));
        var singleItem = container.FindElement(By.Id("async-variable-item-0"));
        Assert.Contains("height: 30px", singleItem.GetDomAttribute("style")); // 30 + 0*17%41 = 30px

        // 5 items
        setCount5Button.Click();
        Browser.Equal("Total: 5", () => totalItemCount.Text);
        refreshButton.Click();
        finishLoadingButton.Click();
        Browser.Equal(5, () => GetElementCount(container, ".async-variable-item"));
        Browser.DoesNotExist(By.Id("no-data"));

        var item0 = container.FindElement(By.Id("async-variable-item-0"));
        var item1 = container.FindElement(By.Id("async-variable-item-1"));
        var item2 = container.FindElement(By.Id("async-variable-item-2"));
        var item3 = container.FindElement(By.Id("async-variable-item-3"));
        var item4 = container.FindElement(By.Id("async-variable-item-4"));

        Assert.Contains("height: 30px", item0.GetDomAttribute("style")); // 30 + 0*17%41 = 30
        Assert.Contains("height: 47px", item1.GetDomAttribute("style")); // 30 + 1*17%41 = 47
        Assert.Contains("height: 64px", item2.GetDomAttribute("style")); // 30 + 2*34%41 = 64 (34%41=34)
        Assert.Contains("height: 40px", item3.GetDomAttribute("style")); // 30 + 3*51%41 = 30 + 10 = 40
        Assert.Contains("height: 57px", item4.GetDomAttribute("style")); // 30 + 4*68%41 = 30 + 27 = 57
    }

    [Theory]
    [InlineData(100, 100, 100)]  // baseline - no scaling
    [InlineData(50, 100, 100)]   // transform: scale(0.5)
    [InlineData(100, 50, 100)]   // CSS zoom: 0.5
    [InlineData(100, 100, 50)]   // CSS scale: 0.5
    [InlineData(200, 100, 100)]  // transform: scale(2)
    [InlineData(100, 200, 100)]  // CSS zoom: 2
    [InlineData(100, 100, 200)]  // CSS scale: 2
    [InlineData(75, 75, 75)]     // combined downscale: 0.75^3 ≈ 0.42x
    [InlineData(150, 150, 150)]  // combined upscale: 1.5^3 = 3.375x
    public virtual void VariableHeightAsync_CanScrollWithoutFlashing(int transformScalePercent, int cssZoomPercent, int cssScalePercent)
    {
        Browser.MountTestComponent<VirtualizationVariableHeightAsync>();

        var container = Browser.Exists(By.Id("async-variable-container"));
        Browser.Exists(By.Id("toggle-autoload")).Click();

        if (transformScalePercent != 100)
        {
            Browser.Exists(By.Id($"scale-{transformScalePercent}")).Click();
        }
        if (cssZoomPercent != 100)
        {
            Browser.Exists(By.Id($"zoom-{cssZoomPercent}")).Click();
        }
        if (cssScalePercent != 100)
        {
            Browser.Exists(By.Id($"cssscale-{cssScalePercent}")).Click();
        }
        Browser.Equal($"Transform Scale: {transformScalePercent}%, CSS Zoom: {cssZoomPercent}%, CSS Scale: {cssScalePercent}%",
            () => Browser.Exists(By.Id("zoom-status")).Text);

        var setCount200Button = Browser.Exists(By.Id("set-count-200"));
        setCount200Button.Click();
        Browser.Exists(By.Id("refresh-data")).Click();

        Browser.True(() => GetElementCount(container, ".async-variable-item") > 0);

        var result = ExecuteDetectFlashingScript(
            "async-variable-container", ".async-variable-item");
        var success = (bool)result["success"];
        if (!success)
        {
            Assert.Fail((string)result["error"]);
        }
        var maxIndexSeen = Convert.ToInt32(result["maxIndexSeen"], CultureInfo.InvariantCulture);
        Assert.True(maxIndexSeen >= 199, $"Should have scrolled to the last item (saw up to index {maxIndexSeen})");
    }

    [Fact]
    public void DisplayModes_BlockLayout_SupportsVariableHeights()
    {
        Browser.MountTestComponent<VirtualizationDisplayModes>();

        var container = Browser.Exists(By.Id("block-container"));
        var itemCount = Browser.Exists(By.Id("block-count"));

        Browser.Equal("50", () => itemCount.Text);
        Browser.True(() => GetElementCount(container, ".block-item") > 0);
        var firstItem = container.FindElement(By.Id("block-item-0"));
        Assert.Contains("height: 30px", firstItem.GetDomAttribute("style")); // 30 + 0*17%51 = 30

        var secondItem = container.FindElement(By.Id("block-item-1"));
        Assert.Contains("height: 47px", secondItem.GetDomAttribute("style")); // 30 + 1*17%51 = 47

        Browser.ExecuteJavaScript("document.getElementById('block-container').scrollTop = document.getElementById('block-container').scrollHeight;");
        Browser.True(() => GetElementCount(container, ".block-item") > 0);
    }

    [Fact]
    public void DisplayModes_GridLayout_SupportsVariableHeights()
    {
        Browser.MountTestComponent<VirtualizationDisplayModes>();

        var container = Browser.Exists(By.Id("grid-container"));
        var itemCount = Browser.Exists(By.Id("grid-count"));

        Browser.Equal("50", () => itemCount.Text);
        Browser.True(() => GetElementCount(container, ".grid-item") > 0);

        var firstItem = container.FindElement(By.Id("grid-item-0"));
        Assert.Contains("height: 30px", firstItem.GetDomAttribute("style"));

        Browser.ExecuteJavaScript("document.getElementById('grid-container').scrollTop = document.getElementById('grid-container').scrollHeight * 0.5;");
        Browser.True(() => GetElementCount(container, ".grid-item") > 0);

        Browser.ExecuteJavaScript("document.getElementById('grid-container').scrollTop = document.getElementById('grid-container').scrollHeight;");
        Browser.True(() => GetElementCount(container, ".grid-item") > 0);
    }

    [Fact]
    public void DisplayModes_SubgridLayout_SupportsVariableHeights()
    {
        Browser.MountTestComponent<VirtualizationDisplayModes>();

        var container = Browser.Exists(By.Id("subgrid-container"));
        var itemCount = Browser.Exists(By.Id("subgrid-count"));

        Browser.Equal("50", () => itemCount.Text);
        Browser.True(() => GetElementCount(container, ".subgrid-item") > 0);

        var firstItem = container.FindElement(By.Id("subgrid-item-0"));
        Assert.Contains("height: 30px", firstItem.GetDomAttribute("style"));

        Browser.ExecuteJavaScript("document.getElementById('subgrid-container').scrollTop = document.getElementById('subgrid-container').scrollHeight;");
        Browser.True(() => GetElementCount(container, ".subgrid-item") > 0);
    }

    [Fact]
    public void BimodalHeightDistribution_CanScrollThroughItems()
    {
        Browser.MountTestComponent<VirtualizationBimodal>();

        var container = Browser.Exists(By.Id("bimodal-container"));
        Browser.Equal("200", () => Browser.Exists(By.Id("bimodal-count")).Text);
        Browser.True(() => GetElementCount(container, ".bimodal-item") > 0);

        var item0 = container.FindElement(By.Id("bimodal-item-0"));
        Assert.Contains("height: 30px", item0.GetDomAttribute("style"));
        var item1 = container.FindElement(By.Id("bimodal-item-1"));
        Assert.Contains("height: 300px", item1.GetDomAttribute("style"));

        JumpToEndWithStabilization(container, hasPlaceholders: null, loadData: null);
        Browser.True(() => container.FindElements(By.Id("bimodal-item-199")).Count > 0);

        JumpToStartWithStabilization(
            container,
            hasPlaceholders: null,
            loadData: null,
            () => container.FindElements(By.Id("bimodal-item-0")).Count > 0);
        Browser.True(() => container.FindElements(By.Id("bimodal-item-0")).Count > 0);
    }

    [Fact]
    public void NestedVirtualize_BothRenderIndependently()
    {
        Browser.MountTestComponent<VirtualizationBimodal>();

        var outerContainer = Browser.Exists(By.Id("nested-outer-container"));
        Browser.Equal("50", () => Browser.Exists(By.Id("nested-outer-count")).Text);
        Browser.Equal("100", () => Browser.Exists(By.Id("nested-inner-count")).Text);

        Browser.True(() => GetElementCount(outerContainer, ".nested-outer-item") > 0);

        var outerItemCount = GetElementCount(outerContainer, ".nested-outer-item");
        Assert.True(outerItemCount < 50, $"Outer rendered all {outerItemCount}/50 items — measurement may be polluted by inner item heights");

        var innerContainer = Browser.Exists(By.Id("nested-inner-container"));
        Browser.True(() => GetElementCount(innerContainer, ".nested-inner-item") > 0);

        var outerItem0 = outerContainer.FindElement(By.Id("nested-outer-item-0"));
        Assert.Contains("height: 120px", outerItem0.GetDomAttribute("style"));

        var innerItem0 = innerContainer.FindElement(By.Id("nested-inner-item-0"));
        Assert.Contains("height: 15px", innerItem0.GetDomAttribute("style"));

        Browser.ExecuteJavaScript("document.getElementById('nested-outer-container').scrollTop = 500;");
        Browser.True(() => GetElementCount(outerContainer, ".nested-outer-item") > 0);

        Browser.ExecuteJavaScript("document.getElementById('nested-outer-container').scrollTop = 0;");
        Browser.True(() =>
        {
            try
            {
                var inner = Browser.FindElement(By.Id("nested-inner-container"));
                return GetElementCount(inner, ".nested-inner-item") > 0;
            }
            catch
            {
                return false;
            }
        });
    }

    [Fact]
    public void LargeDataset_CanScrollWithoutErrors()
    {
        Browser.MountTestComponent<VirtualizationBimodal>();

        var loadButton = Browser.Exists(By.Id("load-large"));
        loadButton.Click();
        Browser.Equal("Loaded 100000 items", () => Browser.Exists(By.Id("large-dataset-status")).Text);

        var container = Browser.Exists(By.Id("large-dataset-container"));
        var js = (IJavaScriptExecutor)Browser;

        Browser.True(() => GetElementCount(container, ".large-dataset-item") > 0);

        js.ExecuteScript("arguments[0].scrollTop = arguments[0].scrollHeight * 0.01", container);
        Browser.True(() => GetElementCount(container, ".large-dataset-item") > 0);

        js.ExecuteScript("arguments[0].scrollTop = arguments[0].scrollHeight * 0.5", container);
        Browser.True(() => GetElementCount(container, ".large-dataset-item") > 0);

        js.ExecuteScript("arguments[0].scrollTop = arguments[0].scrollHeight * 0.99", container);
        Browser.True(() => GetElementCount(container, ".large-dataset-item") > 0);

        JumpToEndWithStabilization(container, hasPlaceholders: null, loadData: null);
        Browser.True(() => GetElementCount(container, ".large-dataset-item") > 0);

        Browser.True(() =>
        {
            var items = container.FindElements(By.CssSelector(".large-dataset-item .item-index"));
            return items.Any(item =>
            {
                if (int.TryParse(item.Text, out var idx))
                {
                    return idx > 99900;
                }
                return false;
            });
        });

        JumpToStartWithStabilization(
            container,
            hasPlaceholders: null,
            loadData: null,
            () => container.FindElements(By.Id("large-item-0")).Count > 0);
        Browser.True(() => container.FindElements(By.Id("large-item-0")).Count > 0);
    }

    [Fact]
    public void RapidScrollReversals_DoNotCauseErrors()
    {
        Browser.MountTestComponent<VirtualizationScrollBehavior>();

        var container = Browser.Exists(By.Id("scroll-behavior-container"));
        Browser.True(() => GetElementCount(container, ".scroll-behavior-item") > 0);

        var result = ExecuteRapidScrollReversalScript(
            "scroll-behavior-container", ".scroll-behavior-item");

        var itemCount = Convert.ToInt32(result["itemCount"], CultureInfo.InvariantCulture);
        Assert.True(itemCount > 0, "Items should still be visible after rapid scroll reversals");
    }

    [Fact]
    public void ProgrammaticScrollToBottom_ReachesLastItems()
    {
        Browser.MountTestComponent<VirtualizationScrollBehavior>();

        var container = Browser.Exists(By.Id("scroll-behavior-container"));
        var js = (IJavaScriptExecutor)Browser;
        Browser.True(() => GetElementCount(container, ".scroll-behavior-item") > 0);
        Browser.True(() => container.FindElements(By.Id("scroll-item-0")).Count > 0);

        js.ExecuteScript("arguments[0].scrollTop = arguments[0].scrollHeight", container);
        WaitForScrollStabilization(container);

        Browser.True(() =>
        {
            var items = container.FindElements(By.CssSelector(".scroll-behavior-item .item-index"));
            return items.Any(item =>
            {
                if (int.TryParse(item.Text, out var idx))
                {
                    return idx > 480;
                }
                return false;
            });
        });
    }

    [Fact]
    public virtual void NonZeroStartIndex_ScrollToMiddleThenMeasure()
    {
        Browser.MountTestComponent<VirtualizationScrollBehavior>();

        var container = Browser.Exists(By.Id("scroll-behavior-container"));
        var js = (IJavaScriptExecutor)Browser;
        Browser.True(() => GetElementCount(container, ".scroll-behavior-item") > 0);

        // Scroll to middle and wait for Blazor's DOM update to land via MutationObserver.
        // This sets scrollTop once and waits for the virtualization render to complete,
        // rather than retrying the scroll which could mask bugs.
        js.ExecuteAsyncScript(@"
            var container = arguments[0];
            var callback = arguments[1];
            var targetTop = container.scrollHeight / 2;
            container.scrollTop = targetTop;
            var timer;
            var observer = new MutationObserver(function() {
                clearTimeout(timer);
                timer = setTimeout(function() { observer.disconnect(); callback(); }, 200);
            });
            observer.observe(container, { childList: true, subtree: true });
            // Fallback in case scroll didn't trigger any DOM mutations (e.g., already at target)
            timer = setTimeout(function() { observer.disconnect(); callback(); }, 2000);
        ", container);

        WaitForScrollStabilization(container);

        // Verify that scrolling to the middle actually rendered middle items
        var items = container.FindElements(By.CssSelector(".scroll-behavior-item .item-index"));
        Assert.True(
            items.Any(item => int.TryParse(item.Text, out var idx) && idx > 50),
            "After scrolling to middle, expected items with index > 50 to be visible");

        var visibleItems = container.FindElements(By.CssSelector(".scroll-behavior-item"));
        Assert.True(visibleItems.Count > 0, "Should have visible items at non-zero start");

        foreach (var item in visibleItems)
        {
            var style = item.GetDomAttribute("style");
            Assert.Contains("height:", style);
            Assert.DoesNotContain("height: 0px", style);
        }
    }

    [Fact]
    public void VariableHeight_VisualStability_NoBackwardJumps()
    {
        Browser.MountTestComponent<VirtualizationVariableHeightAsync>();

        var container = Browser.Exists(By.Id("async-variable-container"));
        Browser.Exists(By.Id("toggle-autoload")).Click();

        var setCount200Button = Browser.Exists(By.Id("set-count-200"));
        setCount200Button.Click();
        Browser.Exists(By.Id("refresh-data")).Click();
        Browser.True(() => GetElementCount(container, ".async-variable-item") > 0);

        var result = ExecuteScrollStabilityScript(
            "async-variable-container", ".async-variable-item");

        var backwardJumps = Convert.ToInt32(result["backwardJumps"], CultureInfo.InvariantCulture);
        var totalEvents = Convert.ToInt32(result["totalEvents"], CultureInfo.InvariantCulture);
        var finalItemCount = Convert.ToInt32(result["finalItemCount"], CultureInfo.InvariantCulture);

        Assert.True(finalItemCount > 0, "Should have items after scrolling");
        Assert.True(totalEvents > 0, "Should have recorded scroll events");
        Assert.True(backwardJumps <= 3,
            $"Too many backward scroll jumps detected: {backwardJumps} out of {totalEvents} events " +
            $"(max jump: {result["maxBackwardJump"]}px). This indicates visual instability.");
    }

    [Fact]
    public void ChatList_CanJumpToHomeFromEnd()
    {
        Browser.MountTestComponent<VirtualizationChatListAsync>();

        var container = Browser.Exists(By.Id("async-chat-container"));
        var finishLoadingButton = Browser.Exists(By.Id("async-chat-finish-loading"));
        Func<bool> hasPlaceholders = () => GetElementCount(container, ".async-chat-placeholder") > 0;
        Action loadData = () => finishLoadingButton.Click();

        finishLoadingButton.Click();
        Browser.True(() => GetElementCount(container, ".async-chat-message") > 0);

        JumpToEndWithStabilization(container, hasPlaceholders, loadData);
        Browser.True(() => container.FindElements(By.Id("async-chat-msg-499")).Count > 0);

        JumpToStartWithStabilization(
            container,
            hasPlaceholders,
            loadData,
            () => container.FindElements(By.Id("async-chat-msg-0")).Count > 0);
        Browser.True(() => container.FindElements(By.Id("async-chat-msg-0")).Count > 0);
    }

    [Fact]
    public void QuickGrid_CanJumpToEndAndStart()
    {
        Browser.MountTestComponent<BasicTestApp.QuickGridTest.QuickGridVariableHeightComponent>();

        Browser.Exists(By.Id("qg-vh-toggle-delay")).Click();
        Browser.Contains("Provider delay for QuickGrid: 150ms", () => Browser.Exists(By.Id("qg-vh-status")).Text);

        var container = Browser.Exists(By.Id("grid-variable-height"));
        var totalItems = Browser.Exists(By.Id("total-items"));
        var providerCallCount = Browser.Exists(By.Id("items-provider-call-count"));
        var dataLoaded = Browser.Exists(By.Id("data-loaded"));

        Browser.Equal("Total items: 1000", () => totalItems.Text);
        Browser.Equal("Data loaded: True", () => dataLoaded.Text);
        Browser.True(() => int.Parse(providerCallCount.Text.Replace("ItemsProvider calls: ", ""), CultureInfo.InvariantCulture) > 0);

        WaitForQuickGridDataRows(container);
        Func<bool> isFirstRowId1 = () => CheckQuickGridFirstRow(container, text => text == "1");

        JumpToStartWithStabilization(
            container,
            hasPlaceholders: null,  // QuickGrid handles its own async loading
            loadData: null,
            isFirstItemVisible: isFirstRowId1);
        Browser.True(isFirstRowId1);

        JumpToEndWithStabilization(container, hasPlaceholders: null, loadData: null);
        WaitForQuickGridDataRows(container);

        Browser.True(() => CheckQuickGridFirstRow(container, text => int.TryParse(text, out var id) && id > 950));

        JumpToStartWithStabilization(
            container,
            hasPlaceholders: null,
            loadData: null,
            isFirstItemVisible: isFirstRowId1);
        Browser.True(isFirstRowId1);
    }

    [Theory]
    [InlineData("qg-mode-fixed", "qg-capacity")]
    [InlineData("qg-mode-variable", "qg-variable-capacity")]
    public void QuickGrid_Virtualize_ToleratesIncorrectItemSize_UnderFastScroll(
        string modeButtonId, string containerId)
    {
        const int scrollStep = 1500;

        Browser.MountTestComponent<BasicTestApp.QuickGridTest.QuickGridVirtualizeCapacityComponent>();
        Browser.Exists(By.Id(modeButtonId)).Click();

        var container = Browser.Exists(By.Id(containerId));

        WaitForQuickGridDataRows(container);
        var topSpacer = container.FindElements(By.CssSelector("[data-blazor-virtualize-reserved-height]"))[0];
        Assert.Equal("0", topSpacer.GetDomAttribute("data-blazor-virtualize-reserved-height"));

        var positions = Enumerable.Range(1, 40).Select(k => (long)k * scrollStep).ToList();
        // Jitter around a deep offset to provoke placeholder oscillation.
        positions.AddRange(new long[] { 58000, 57700, 58200, 57900 });
        FastScroll(containerId, positions.ToArray(), deltaY: scrollStep);

        Browser.NotEqual("0", () => topSpacer.GetDomAttribute("data-blazor-virtualize-reserved-height"));
        Browser.True(() => ViewportCenterShowsRealData(containerId));
    }

    private void FastScroll(string containerId, long[] positions, int deltaY)
    {
        var js = (IJavaScriptExecutor)Browser;
        js.ExecuteAsyncScript(@"
            const done = arguments[arguments.length - 1];
            const el = document.getElementById(arguments[0]);
            const positions = arguments[1];
            const deltaY = arguments[2];
            let i = 0;
            const tick = () => {
                el.dispatchEvent(new WheelEvent('wheel', { deltaY: deltaY, bubbles: true }));
                el.scrollTop = positions[i];
                i++;
                if (i < positions.length) {
                    setTimeout(tick, 40);
                } else {
                    done();
                }
            };
            tick();
        ", containerId, positions, deltaY);
    }

    private bool ViewportCenterShowsRealData(string containerId)
    {
        var js = (IJavaScriptExecutor)Browser;
        return (bool)js.ExecuteScript(@"
            const el = document.getElementById(arguments[0]);
            const r = el.getBoundingClientRect();
            const centerY = r.height / 2;
            const rows = el.querySelectorAll('tbody tr:not([aria-hidden])');
            for (const row of rows) {
                if (row.querySelector('td.grid-cell-placeholder')) { continue; }
                const cell = row.querySelector('td');
                if (!cell || !cell.textContent || !cell.textContent.trim()) { continue; }
                const rr = row.getBoundingClientRect();
                const top = rr.top - r.top;
                const bottom = rr.bottom - r.top;
                if (top <= centerY && bottom >= centerY) { return true; }
            }
            return false;
        ", containerId);
    }

    private void WaitForQuickGridDataRows(IWebElement container)
        => Browser.True(() => CheckQuickGridFirstRow(container, text => int.TryParse(text, out _)));

    private static bool CheckQuickGridFirstRow(IWebElement container, Func<string, bool> predicate)
    {
        try
        {
            var rows = container.FindElements(By.CssSelector("tbody tr:not([aria-hidden])"));
            if (rows.Count == 0)
            {
                return false;
            }
            var firstCell = rows[0].FindElements(By.CssSelector("td:not(.grid-cell-placeholder)")).FirstOrDefault();
            return firstCell != null && predicate(firstCell.Text);
        }
        catch (StaleElementReferenceException)
        {
            return false;
        }
    }

    private void MountQuickGridAnchorModeComponent(string anchorMode, bool useItemsProvider, bool delay = false)
    {
        if (delay && !useItemsProvider)
        {
            throw new ArgumentException($"{nameof(delay)} only applies to the ItemsProvider path; it has no effect when {nameof(useItemsProvider)} is false.", nameof(delay));
        }

        Browser.MountTestComponent<BasicTestApp.QuickGridTest.QuickGridAnchorModeComponent>();
        var container = Browser.Exists(By.Id("qg-anchor-container"));
        Browser.True(() => GetElementCount(container, ".item[data-index]") > 0);

        if (useItemsProvider)
        {
            if (delay)
            {
                // Real life providers come with at least a small delay
                Browser.Exists(By.Id("qg-toggle-delay")).Click();
                Browser.Contains("Provider delay for QuickGrid on", () => Browser.Exists(By.Id("qg-status")).Text);
            }

            Browser.Exists(By.Id("qg-toggle-provider")).Click();
            Browser.Contains("Switched to ItemsProvider", () => Browser.Exists(By.Id("qg-status")).Text);
            Browser.True(() => GetElementCount(container, ".item[data-index]") > 0);
            WaitForRenderToSettle(container, (IJavaScriptExecutor)Browser);
        }

        var select = new SelectElement(Browser.Exists(By.Id("qg-anchor-mode-select")));
        select.SelectByValue(anchorMode);
        Browser.True(() => Browser.Exists(By.Id("qg-current-mode")).Text == anchorMode);
        Browser.True(() => GetElementCount(container, ".item[data-index]") > 0);
    }

    private void EnableQuickGridDefaultComparer()
    {
        Browser.Exists(By.Id("qg-toggle-comparer")).Click();
        Browser.Contains("Comparer: Default", () => Browser.Exists(By.Id("qg-status")).Text);
    }

    private void QuickGridMutate(IJavaScriptExecutor js, string mutationButtonId, string statusText, bool useItemsProvider)
    {
        if (useItemsProvider)
        {
            GatedQuickGridProviderMutation(js, mutationButtonId);
        }
        else
        {
            Browser.Exists(By.Id(mutationButtonId)).Click();
        }

        Browser.Contains(statusText, () => Browser.Exists(By.Id("qg-status")).Text);
    }

    private void GatedQuickGridProviderMutation(IJavaScriptExecutor js, string mutationButtonId)
    {
        var entersBefore = CountProviderEnters(js);

        Browser.Exists(By.Id("qg-toggle-provider-gate")).Click();
        Browser.Exists(By.Id(mutationButtonId)).Click();
        Browser.True(() => CountProviderEnters(js) > entersBefore,
            TimeSpan.FromSeconds(10), "Gated provider call did not park at the gate");

        Browser.Exists(By.Id("qg-toggle-provider-gate")).Click();
        Browser.Exists(By.Id("qg-release-provider-gate")).Click();
    }

    private static int CountProviderEnters(IJavaScriptExecutor js)
    {
        var events = (string)js.ExecuteScript(
            "return document.getElementById('qg-provider-events')?.getAttribute('data-value') ?? '';");
        return events.Split("-enter").Length - 1;
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("2", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("2", true)]
    public void QuickGrid_AnchorMode_NearTop_PrependKeepsViewportStable(string anchorMode, bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent(anchorMode, useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollNearTopAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("qg-prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("qg-status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("qg-anchor-container"),
            ".item",
            indexBefore,
            relTopBefore,
            $"QuickGrid AnchorMode {anchorMode} near top: viewport should stay stable after prepend",
            driftTolerance: 2);
    }

    // When ItemComparer is not set, QuickGrid falls back to EqualityComparer<T>.Default. In Items mode the
    // backing list keeps stable instances between renders, so reference-equality default detection correctly
    // recognizes a prepend and keeps the viewport anchored without the user supplying a custom comparer.
    [Fact]
    public void QuickGrid_AnchorMode_DefaultComparer_Items_PrependKeepsViewportStable()
    {
        MountQuickGridAnchorModeComponent("1", useItemsProvider: false);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        EnableQuickGridDefaultComparer();

        ScrollNearTopAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("qg-prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("qg-status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("qg-anchor-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "QuickGrid default comparer (Items): viewport should stay stable after prepend",
            driftTolerance: 2);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("2", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("2", true)]
    [QuarantinedTest("https://github.com/dotnet/aspnetcore/issues/68726")]
    public void QuickGrid_AnchorMode_NearTop_AppendKeepsViewportStable(string anchorMode, bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent(anchorMode, useItemsProvider);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollNearTopAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        QuickGridMutate(js, "qg-append-items", "Appended 10 items", useItemsProvider);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("qg-anchor-container"),
            ".item",
            indexBefore,
            relTopBefore,
            $"QuickGrid AnchorMode {anchorMode} near top: viewport should stay stable after append",
            driftTolerance: 2);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("2", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("2", true)]
    public virtual void QuickGrid_AnchorMode_Top_AppendKeepsViewportStable(string anchorMode, bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent(anchorMode, useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        VerifyInitialPosition(anchorMode, container, js, "QuickGrid");
        if (anchorMode == "2")
        {
            ScrollToTopAndWaitForRender(container, js);
        }

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        QuickGridMutate(js, "qg-append-items", "Appended 10 items", useItemsProvider);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("qg-anchor-container"),
            ".item",
            indexBefore,
            relTopBefore,
            $"QuickGrid AnchorMode {anchorMode} at top: viewport should stay stable after append",
            driftTolerance: 2);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("2", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("2", true)]
    public void QuickGrid_AnchorMode_Bottom_PrependKeepsViewportStable(string anchorMode, bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent(anchorMode, useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollToBottomAndWait(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("qg-prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("qg-status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("qg-anchor-container"),
            ".item",
            indexBefore,
            relTopBefore,
            $"QuickGrid AnchorMode {anchorMode} at bottom: viewport should stay stable after prepend",
            driftTolerance: 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickGrid_AnchorMode_None_PrependAtTop_ViewportStaysStable(bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent("0", useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        AssertScrollTop(js, container, st => st < 2, "QuickGrid should start at the top");

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("qg-prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("qg-status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("qg-anchor-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "QuickGrid None mode at top: same item should stay at same position after prepend",
            driftTolerance: 2);

        // Scroll up and verify prepended items are actually reachable.
        ScrollUntil(js, container, () => ScrollContainerWithWheelTo(js, container, 0),
            st => st == 0, "scrollTop == 0 after wheel scroll");
        Browser.True(() => container.FindElements(By.CssSelector("[data-index='-10']")).Count > 0,
            TimeSpan.FromSeconds(5), "QuickGrid None mode: prepended items should be reachable after scrolling up");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickGrid_AnchorMode_Start_PrependAtTop_NewItemsVisible(bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent("1", useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        AssertScrollTop(js, container, st => st < 2, "QuickGrid should start at the top");

        Browser.Exists(By.Id("qg-prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("qg-status")).Text);

        WaitForRenderToSettle(container, js);
        var scrollTopAfter = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        Assert.True(scrollTopAfter < 50,
            $"QuickGrid Start mode: should stay near top after prepend, but scrollTop was {scrollTopAfter}");

        Browser.True(() => container.FindElements(By.CssSelector("[data-index='-10']")).Count > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickGrid_AnchorMode_End_PrependAtTop_ViewportStaysStable(bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent("2", useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        VerifyInitialPosition("2", container, js, "QuickGrid");
        ScrollToTopAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("qg-prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("qg-status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("qg-anchor-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "QuickGrid End mode at top: viewport should stay stable after prepend",
            driftTolerance: 2);
    }

    [Fact]
    public void QuickGrid_AnchorMode_None_AsyncProvider_PrependKeepsViewportStable()
    {
        MountQuickGridAnchorModeComponent("0", useItemsProvider: true);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        // Enable provider delay to simulate network latency.
        Browser.Exists(By.Id("qg-toggle-delay")).Click();
        Browser.Contains("Provider delay for QuickGrid on", () => Browser.Exists(By.Id("qg-status")).Text);

        ScrollMidListAndWaitForRender(container, js);
        WaitForRenderToSettle(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("qg-prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("qg-status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("qg-anchor-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "QuickGrid async provider: viewport should stay stable after prepend despite placeholder transition",
            driftTolerance: 5);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickGrid_AnchorMode_Start_PrependAfterLeavingTop_DoesNotReengage(bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent("1", useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        AssertScrollTop(js, container, st => st < 2, "QuickGrid should start at the top");

        Browser.Exists(By.Id("qg-prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("qg-status")).Text);
        Browser.True(() => container.FindElements(By.CssSelector("[data-index='-10']")).Count > 0);
        WaitForRenderToSettle(container, js);

        ScrollUntil(js, container, () => ScrollContainerWithWheelTo(js, container, 500),
            st => st > 200, "scrollTop > 200 after wheel scroll");
        WaitForRenderToSettle(container, js);

        var scrollTopBefore = (long)js.ExecuteScript("return arguments[0].scrollTop", container);

        Browser.Exists(By.Id("qg-prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("qg-status")).Text);

        WaitForRenderToSettle(container, js);
        var scrollTopAfter = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        Assert.True(scrollTopAfter > 200,
            $"QuickGrid Start mode: should not pull user back to top after leaving. " +
            $"scrollTop before: {scrollTopBefore}, after: {scrollTopAfter} (expected >200, not near 0)");
    }

    // Mirrors AnchorMode_End_AppendAfterLeavingBottom_DoesNotReengage for QuickGrid.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickGrid_AnchorMode_End_AppendAfterLeavingBottom_DoesNotReengage(bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent("2", useItemsProvider);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollToBottomAndWait(container, js);

        QuickGridMutate(js, "qg-append-items", "Appended 10 items", useItemsProvider);
        Browser.True(() =>
        {
            var st = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
            var sh = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
            var ch = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
            return sh - st - ch < 2;
        }, "QuickGrid End mode: first append should follow to bottom");

        var currentScrollTop = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        var targetScrollTop = (int)(currentScrollTop - 500);
        ScrollUntil(js, container, () => ScrollContainerWithWheelTo(js, container, targetScrollTop),
            st => st < currentScrollTop - 100,
            $"scrollTop < {currentScrollTop - 100} after scrolling away from bottom");
        WaitForRenderToSettle(container, js);

        var scrollTopBeforeSecondAppend = (long)js.ExecuteScript("return arguments[0].scrollTop", container);

        QuickGridMutate(js, "qg-append-items", "Appended 10 items", useItemsProvider);
        WaitForRenderToSettle(container, js);

        var scrollTopAfterSecondAppend = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        Assert.True(Math.Abs(scrollTopAfterSecondAppend - scrollTopBeforeSecondAppend) < 2,
            $"QuickGrid End mode: should not re-engage after leaving bottom. " +
            $"scrollTop before: {scrollTopBeforeSecondAppend}, after: {scrollTopAfterSecondAppend}");
    }

    [Fact]
    public void QuickGrid_AnchorMode_None_AsyncProvider_ScrollDoesNotFlash()
    {
        MountQuickGridAnchorModeComponent("0", useItemsProvider: true);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        // Enable provider delay to simulate network latency.
        Browser.Exists(By.Id("qg-toggle-delay")).Click();
        Browser.Contains("Provider delay for QuickGrid on", () => Browser.Exists(By.Id("qg-status")).Text);

        // Scroll through items incrementally, checking for backward index jumps (flashing).
        var result = js.ExecuteAsyncScript(@"
            var done = arguments[arguments.length - 1];
            var container = arguments[0];
            (async () => {
                const SCROLL_INCREMENT = 200;
                const MAX_ITERATIONS = 50;
                const SETTLE_MS = 100; // Short settle — we're testing for flashing, not waiting for full load

                let prevTopIndex = -1;
                let flashCount = 0;
                let maxIndexSeen = -1;

                for (let i = 0; i < MAX_ITERATIONS; i++) {
                    container.scrollTop += SCROLL_INCREMENT;
                    await new Promise(r => setTimeout(r, SETTLE_MS));

                    var items = container.querySelectorAll('.item[data-index]');
                    var containerRect = container.getBoundingClientRect();
                    let topIndex = -1;
                    let topIsPlaceholder = false;

                    // Detect whether the topmost-visible row is a placeholder (no data-index)
                    var topCandidates = container.querySelectorAll('.item[data-index], .loading-placeholder');
                    for (var k = 0; k < topCandidates.length; k++) {
                        var rk = topCandidates[k].getBoundingClientRect();
                        if (rk.bottom > containerRect.top + 2 && rk.top < containerRect.bottom - 2) {
                            topIsPlaceholder = !topCandidates[k].hasAttribute('data-index');
                            break;
                        }
                    }

                    // If the viewport is all placeholders, the async provider's in-flight fetch
                    // is being repeatedly cancelled by our fast scroll loop. Pause briefly so
                    // it can complete — this preserves the flash assertion (prevTopIndex carries
                    // across the gap) and keeps forward-progress on slow CI agents.
                    let waited = 0;
                    while ((items.length === 0 || topIsPlaceholder) && waited < 1500) {
                        await new Promise(r => setTimeout(r, 100));
                        waited += 100;
                        items = container.querySelectorAll('.item[data-index]');
                        containerRect = container.getBoundingClientRect();
                        topIsPlaceholder = false;
                        topCandidates = container.querySelectorAll('.item[data-index], .loading-placeholder');
                        for (var k = 0; k < topCandidates.length; k++) {
                            var rk = topCandidates[k].getBoundingClientRect();
                            if (rk.bottom > containerRect.top + 2 && rk.top < containerRect.bottom - 2) {
                                topIsPlaceholder = !topCandidates[k].hasAttribute('data-index');
                                break;
                            }
                        }
                    }

                    for (var j = 0; j < items.length; j++) {
                        var rect = items[j].getBoundingClientRect();
                        if (rect.bottom > containerRect.top + 2 && rect.top < containerRect.bottom - 2) {
                            topIndex = parseInt(items[j].getAttribute('data-index'), 10);
                            break;
                        }
                    }

                    if (topIndex >= 0) {
                        if (topIndex > maxIndexSeen) maxIndexSeen = topIndex;
                        if (prevTopIndex >= 0 && topIndex < prevTopIndex - 3) {
                            flashCount++;
                        }
                        prevTopIndex = topIndex;
                    }

                    // Stop if we've reached near the end.
                    if (container.scrollHeight - container.scrollTop - container.clientHeight < 2) break;
                }

                done({
                    flashCount: flashCount,
                    maxIndexSeen: maxIndexSeen
                });
            })();
        ", container) as Dictionary<string, object>;

        int Int(string k) => Convert.ToInt32(result[k], CultureInfo.InvariantCulture);
        var flashCount = Int("flashCount");
        var maxIndexSeen = Int("maxIndexSeen");

        Assert.True(flashCount == 0,
            $"QuickGrid async provider: scrolling should not flash/jump backward. " +
            $"Detected {flashCount} backward jumps, max index seen: {maxIndexSeen}.");
        Assert.True(maxIndexSeen >= 50,
            $"QuickGrid: should have scrolled through some items but only reached index {maxIndexSeen}.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickGrid_AnchorMode_None_MidList_ViewportStable(bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent("0", useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollMidListAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("qg-prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("qg-status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("qg-anchor-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "QuickGrid None mode mid-list: viewport should stay visually stable after prepend",
            driftTolerance: 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickGrid_AnchorMode_Start_MidList_ViewportStable(bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent("1", useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollMidListAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("qg-prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("qg-status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("qg-anchor-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "QuickGrid Start mode mid-list: viewport should stay stable after prepend",
            driftTolerance: 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickGrid_AnchorMode_End_MidList_ViewportStable(bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent("2", useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollMidListAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("qg-prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("qg-status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("qg-anchor-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "QuickGrid End mode mid-list: viewport should stay stable after prepend",
            driftTolerance: 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickGrid_AnchorMode_End_LargeAppendAtBottom_StillFollows(bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent("2", useItemsProvider);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollToBottomAndWait(container, js);

        QuickGridMutate(js, "qg-append-many-items", "Appended 100 items", useItemsProvider);

        Browser.True(() =>
        {
            js.ExecuteScript("arguments[0].scrollTop = arguments[0].scrollHeight", container);
            var st = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
            var sh = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
            var ch = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
            return sh - st - ch < 2;
        }, TimeSpan.FromSeconds(30), "QuickGrid End mode: large append should still follow to bottom");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickGrid_AnchorMode_Start_LargeAppendAtBottom_DoesNotFollowToBottom(bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent("1", useItemsProvider);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollToBottomAndWait(container, js);
        var scrollTopBefore = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        var scrollHeightBefore = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);

        QuickGridMutate(js, "qg-append-many-items", "Appended 100 items", useItemsProvider);

        long scrollHeightAfter = 0;
        Browser.True(() =>
        {
            scrollHeightAfter = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
            return scrollHeightAfter - scrollHeightBefore > 2000;
        }, TimeSpan.FromSeconds(10),
            $"QuickGrid should reflect the appended rows in its scroll geometry. " +
            $"scrollHeight before: {scrollHeightBefore}, after: {scrollHeightAfter}");

        WaitForRenderToSettle(container, js, trackScrollHeight: true);

        var scrollTopAfter = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        scrollHeightAfter = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
        var clientHeight = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
        var gap = scrollHeightAfter - scrollTopAfter - clientHeight;
        Assert.True(Math.Abs(scrollTopAfter - scrollTopBefore) < 5 && gap > 2000,
            $"QuickGrid Start mode should preserve the viewport instead of converging to the new bottom. " +
            $"scrollTop before: {scrollTopBefore}, after: {scrollTopAfter}, " +
            $"scrollHeight before: {scrollHeightBefore}, after: {scrollHeightAfter}, clientHeight: {clientHeight}");
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    public void QuickGrid_AnchorMode_MidList_AppendKeepsViewportStable(string anchorMode, bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent(anchorMode, useItemsProvider);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollMidListAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        QuickGridMutate(js, "qg-append-items", "Appended 10 items", useItemsProvider);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("qg-anchor-container"),
            ".item",
            indexBefore,
            relTopBefore,
            $"QuickGrid AnchorMode {anchorMode} mid-list: viewport should stay stable after append",
            driftTolerance: 2);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    public void QuickGrid_AnchorMode_Bottom_AppendKeepsViewportStable(string anchorMode, bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent(anchorMode, useItemsProvider);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollToBottomAndWait(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        QuickGridMutate(js, "qg-append-items", "Appended 10 items", useItemsProvider);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("qg-anchor-container"),
            ".item",
            indexBefore,
            relTopBefore,
            $"QuickGrid AnchorMode {anchorMode} at bottom: viewport should stay stable after append",
            driftTolerance: 2);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("2", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("2", true)]
    public void QuickGrid_AnchorMode_HomeKeyJumpsToTop(string anchorMode, bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent(anchorMode, useItemsProvider, delay: useItemsProvider);
        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollMidListAndWaitForRender(container, js);

        container.SendKeys(Keys.Home);

        Browser.True(() =>
        {
            var scrollTop = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
            return scrollTop < 2;
        }, TimeSpan.FromSeconds(10), $"QuickGrid AnchorMode {anchorMode}: Home key should jump to the top of the list");

        Browser.True(() => container.FindElements(By.CssSelector("[data-index='0']")).Count > 0,
            $"QuickGrid AnchorMode {anchorMode}: item 0 should be visible after Home key");
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("2", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("2", true)]
    public void QuickGrid_AnchorMode_EndKeyJumpsToBottom(string anchorMode, bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent(anchorMode, useItemsProvider, delay: useItemsProvider);
        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        VerifyInitialPosition(anchorMode, container, js, "QuickGrid");
        if (anchorMode == "2")
        {
            ScrollToTopAndWaitForRender(container, js);
        }

        container.SendKeys(Keys.End);

        Browser.True(() =>
        {
            var scrollTop = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
            var scrollHeight = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
            var clientHeight = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
            return scrollHeight - scrollTop - clientHeight < 2;
        }, TimeSpan.FromSeconds(10), $"QuickGrid AnchorMode {anchorMode}: End key should jump to the bottom of the list");
    }

    // None mode: a large append at the bottom must not converge the viewport to the very bottom
    // of the grown list (contrast with End mode's follow behavior).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickGrid_AnchorMode_None_LargeAppendAtBottom_DoesNotFollowToBottom(bool useItemsProvider)
    {
        MountQuickGridAnchorModeComponent("0", useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("qg-anchor-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollToBottomAndWait(container, js);

        Browser.Exists(By.Id("qg-append-many-items")).Click();
        Browser.Contains("Appended 100 items", () => Browser.Exists(By.Id("qg-status")).Text);
        WaitForRenderToSettle(container, js);

        var st = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        var sh = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
        var ch = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
        var gap = sh - st - ch;
        Assert.True(gap > 2000,
            $"QuickGrid None mode: viewport should not converge to bottom after large append. " +
            $"scrollTop: {st}, scrollHeight: {sh}, gap: {gap}");
    }

    [Fact]
    public void NestedVariableHeight_OuterMeasurementsNotPollutedByInner()
    {
        Browser.MountTestComponent<VirtualizationNestedVariableHeight>();

        var outerContainer = Browser.Exists(By.Id("nested-vh-outer-container"));
        Browser.Equal("Outer: 40", () => Browser.Exists(By.Id("nested-vh-outer-count")).Text);

        Browser.True(() => GetElementCount(outerContainer, ".nested-vh-outer") > 0);

        // Outer container is 400px with 100-300px items (~200px average).
        // Should render a small subset of 40 total items.
        // If outer measurement is polluted by inner items (15-45px), the average
        // drops dramatically, causing it to think it can fit many more items.
        var outerItemCount = GetElementCount(outerContainer, ".nested-vh-outer");
        Assert.True(outerItemCount < 40,
            $"Outer rendered all {outerItemCount}/40 items — measurement likely polluted by inner item heights (15-45px vs 100-300px outer)");

        Browser.True(() => GetElementCount(outerContainer, ".nested-vh-inner") > 0);
    }

    [Fact]
    public void VirtualizeWorksInsideHorizontalOverflowContainer()
    {
        Browser.MountTestComponent<VirtualizationHorizontalOverflow>();

        Browser.True(() => Browser.FindElements(By.CssSelector("#horizontal-overflow-table tbody tr[id^='horizontal-overflow-row-']")).Count > 0);
        Browser.DoesNotExist(By.Id("horizontal-overflow-row-999"));

        Browser.ExecuteJavaScript("window.scrollTo(0, document.body.scrollHeight);");

        var lastElement = Browser.Exists(By.Id("horizontal-overflow-row-999"));
        Browser.True(() => lastElement.Displayed);
    }

    [Fact]
    public void ViewportAnchoring_ExpandAboveViewport_VisibleItemStaysInPlace()
    {
        Browser.MountTestComponent<VirtualizationDynamicContent>();

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;
        Browser.True(() => GetElementCount(container, ".item") > 0);

        // Scroll down so item 5 is above the viewport but still in DOM and verify its position
        js.ExecuteScript("arguments[0].scrollTop = 500", container);
        AssertScrollTop(js, container, st => st >= 500, "scrollTop >= 500");
        Browser.True(() => container.FindElements(By.CssSelector("[data-index='5']")).Count > 0);

        // Record the first visible item and its position relative to the container.
        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        var scrollTopBefore = (long)js.ExecuteScript("return arguments[0].scrollTop", container);

        Browser.Exists(By.Id("expand-item-5")).Click();
        Browser.Contains("Item 5 expanded via button", () => Browser.Exists(By.Id("status")).Text);

        // Wait for the expanded content for item 5 to appear in the DOM
        Browser.True(() => container.FindElements(By.CssSelector("[data-index='5'] .expanded-content")).Count > 0);

        var (_, relTopAfter, scrollTopAfter) = GetItemPositionInContainer(js, container, ".item", indexBefore);

        Assert.True(Math.Abs(relTopAfter - relTopBefore) < 5,
            $"Visible item '{indexBefore}' should not have moved when off-screen item expanded. " +
            $"RelTop Before: {relTopBefore:F1}, After: {relTopAfter:F1}, Delta: {relTopAfter - relTopBefore:F1}px. " +
            $"scrollTop: {scrollTopBefore}->{scrollTopAfter}.");
    }

    [Fact]
    public void ViewportAnchoring_CollapseAboveViewport_VisibleItemStaysInPlace()
    {
        Browser.MountTestComponent<VirtualizationDynamicContent>();

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;
        Browser.True(() => GetElementCount(container, ".item") > 0);

        // Expand item 5 while it's visible (at the top)
        Browser.Exists(By.Id("expand-item-5")).Click();
        Browser.Contains("Item 5 expanded via button", () => Browser.Exists(By.Id("status")).Text);

        // Scroll down past item 5 so it's in overscan above viewport
        js.ExecuteScript("arguments[0].scrollTop = 600", container);
        AssertScrollTop(js, container, st => st >= 600, "scrollTop >= 600");

        // Record first visible item position relative to container
        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("collapse-all")).Click();
        Browser.Contains("All items collapsed", () => Browser.Exists(By.Id("status")).Text);

        var (_, relTopAfter, _) = GetItemPositionInContainer(js, container, ".item", indexBefore);

        Assert.True(Math.Abs(relTopAfter - relTopBefore) < 5,
            $"Visible item '{indexBefore}' should not have moved when off-screen item collapsed. " +
            $"RelTop Before: {relTopBefore:F1}, After: {relTopAfter:F1}, Delta: {relTopAfter - relTopBefore:F1}px");
    }

    [Fact]
    public void ViewportAnchoring_RenderlessAboveViewportResize_AfterScroll_VisibleItemStaysInPlace()
    {
        Browser.MountTestComponent<VirtualizationComponent>();

        var container = Browser.Exists(By.Id("incorrect-size-container"));
        var js = (IJavaScriptExecutor)Browser;
        Browser.True(() => GetElementCount(container, ".incorrect-size-item") > 0);

        // Scroll down in increments so spacer redistribution runs, then let it settle.
        // No further interaction happens after this, so there is no trailing Blazor render
        // and the scroll-triggered suppression of overflow-anchor is the last state written.
        for (var pos = 0; pos <= 1000; pos += 100)
        {
            ScrollContainer(js, container, pos);
        }
        AssertScrollTop(js, container, st => st >= 1000, "scrollTop >= 1000");

        Browser.True(
            () => (string)js.ExecuteScript(
                "return getComputedStyle(arguments[0]).overflowAnchor", container) != "none",
            TimeSpan.FromSeconds(5),
            "overflow-anchor was not restored after scrolling settled");

        WaitForRenderToSettle(container, js, ".incorrect-size-item");

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".incorrect-size-item");

        // Grow the item immediately ABOVE the viewport by mutating its style directly.
        // This is a browser-only reflow: it does NOT trigger a Blazor render, so the only
        // thing that can keep the visible content stable is native scroll anchoring.
        var growResult = js.ExecuteScript(@"
            var container = arguments[0];
            var grow = arguments[1];
            var cRect = container.getBoundingClientRect();
            var items = container.querySelectorAll('.incorrect-size-item');
            for (var i = items.length - 1; i >= 0; i--) {
                var r = items[i].getBoundingClientRect();
                if (r.bottom <= cRect.top + 1) {
                    items[i].style.height = (r.height + grow) + 'px';
                    return { grew: true, text: items[i].textContent, anchor: getComputedStyle(container).overflowAnchor };
                }
            }
            return { grew: false, anchor: getComputedStyle(container).overflowAnchor };
        ", container, 200L) as Dictionary<string, object>;

        Assert.NotNull(growResult);
        Assert.True((bool)growResult["grew"], "Expected at least one rendered item above the viewport to grow.");

        // Poll until the tracked item's position stops changing, so we measure the
        // browser's settled response to the reflow (with or without scroll anchoring)
        // deterministically instead of waiting a fixed amount of time.
        var relTopAfter = relTopBefore;
        var lastRelTop = double.NaN;
        var stableReads = 0;
        Browser.True(() =>
        {
            var (_, relTop, _) = GetItemPositionInContainer(js, container, ".incorrect-size-item", indexBefore);
            stableReads = Math.Abs(relTop - lastRelTop) < 0.5 ? stableReads + 1 : 0;
            lastRelTop = relTop;
            relTopAfter = relTop;

            // Require a few consecutive stable reads to be sure the reflow has settled.
            return stableReads >= 3;
        }, TimeSpan.FromSeconds(10), "Tracked item position did not settle after the render-less resize");

        Assert.True(Math.Abs(relTopAfter - relTopBefore) < 5,
            $"Item '{indexBefore}' should not have moved when an off-screen item grew via a " +
            $"render-less browser reflow (overflow-anchor='{growResult["anchor"]}', grew item '{growResult["text"]}'). " +
            $"RelTop Before: {relTopBefore:F1}, After: {relTopAfter:F1}, Delta: {relTopAfter - relTopBefore:F1}px");
    }

    [Fact]
    public void Table_VariableHeight_IncrementalScrollDoesNotCauseWildJumps()
    {
        // Guards against a browser-level CSS Scroll Anchoring bug with <table> layout.
        // When overflow-anchor is allowed on <tr> elements, the anchoring algorithm
        // miscalculates row positions causing 3000-8000px jumps per 300px scroll.
        // The fix disables browser anchoring for tables and uses manual JS compensation.
        Browser.MountTestComponent<VirtualizationVariableHeightTable>();

        var js = (IJavaScriptExecutor)Browser;
        Browser.Equal("Total items: 500", () => Browser.Exists(By.Id("vht-total-items")).Text);
        Browser.True(() => Browser.Exists(By.Id("vht-row-0")).Displayed);

        // Scroll to initial offset and wait deterministically for re-render
        js.ExecuteScript("window.scrollTo(0, 1000)");
        Browser.True(() => Browser.FindElements(By.Id("vht-row-10")).Count > 0);

        var result = ExecuteViewportScrollJumpDetectionScript("variable-height-table");

        var maxJump = Convert.ToInt64(result["maxJump"], CultureInfo.InvariantCulture);
        var totalDelta = Convert.ToInt64(result["totalDelta"], CultureInfo.InvariantCulture);
        var expectedDelta = Convert.ToInt64(result["expected"], CultureInfo.InvariantCulture);

        // Without the fix: individual jumps of 3000-8000px, total drift 30,000+.
        // With the fix: ~300px per step, total ~4500px.
        Assert.True(maxJump < 1500,
            $"Table scroll should not produce wild jumps. " +
            $"Max single jump was {maxJump}px (expected ~300px each). " +
            $"Total: {result["startY"]}->{result["endY"]} = {totalDelta}px (expected ~{expectedDelta}px). " +
            $"Jumps: [{result["jumps"]}]. " +
            $"Large jumps indicate CSS scroll anchoring is miscalculating on <tr> elements.");
    }

    [Fact]
    public void Table_EndAnchor_AsyncProvider_AppendDuringRapidUserScroll_DoesNotReverseScrollDirection()
    {
        Browser.MountTestComponent<VirtualizationTableScrollWithAppend>();

        var container = Browser.Exists(By.Id("table-scroll-container"));
        var js = (IJavaScriptExecutor)Browser;
        Browser.Equal("Total items: 500", () => Browser.Exists(By.Id("table-scroll-total-items")).Text);
        Browser.True(() => GetElementCount(container, ".table-scroll-item") > 0);

        ScrollToBottomAndWait(container, js, ".table-scroll-item");

        var initialScrollHeight = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
        var result = ExecuteRapidUpwardScrollWithConcurrentAppends(container, js);
        var maxBackwardJump = Convert.ToInt64(result["maxBackwardJump"], CultureInfo.InvariantCulture);
        var backwardJumps = Convert.ToInt64(result["backwardJumps"], CultureInfo.InvariantCulture);
        var placeholderFrames = Convert.ToInt64(result["placeholderFrames"], CultureInfo.InvariantCulture);
        var minScrollHeight = Convert.ToInt64(result["minScrollHeight"], CultureInfo.InvariantCulture);
        var sampleCount = Convert.ToInt64(result["sampleCount"], CultureInfo.InvariantCulture);

        Assert.True(placeholderFrames > 0,
            "Precondition failed: rapid scrolling should overlap an async provider request and render placeholders.");
        Assert.True(backwardJumps == 0,
            $"Upward wheel scrolling must not jump backward. " +
            $"Backward jumps: {backwardJumps}, maximum: {maxBackwardJump}px. " +
            $"Samples: [{result["backwardJumpSamples"]}]. Frames: {sampleCount}, placeholders: {placeholderFrames}, " +
            $"initial scroll height: {initialScrollHeight}px, minimum scroll height: {minScrollHeight}px.");
    }

    [Fact]
    public void Table_EndAnchor_AsyncProvider_ContinuousAppend_MaterializesNewTailBeforeUpdatesStop()
    {
        Browser.MountTestComponent<VirtualizationTableScrollWithAppend>();

        var container = Browser.Exists(By.Id("table-scroll-container"));
        var js = (IJavaScriptExecutor)Browser;
        Browser.Equal("Total items: 500", () => Browser.Exists(By.Id("table-scroll-total-items")).Text);
        Browser.True(() => GetElementCount(container, ".table-scroll-item") > 0);

        ScrollToBottomAndWait(container, js, ".table-scroll-item");
        WaitForRenderToSettle(container, js, ".table-scroll-item", trackScrollHeight: true);

        var result = ExecuteContinuousTailAppendProbe(container, js);
        var totalItems = Convert.ToInt64(result["totalItems"], CultureInfo.InvariantCulture);
        var lastVisibleIndex = Convert.ToInt64(result["lastVisibleIndex"], CultureInfo.InvariantCulture);
        var bottomGap = Convert.ToInt64(result["bottomGap"], CultureInfo.InvariantCulture);
        var firstVisibleBackwardJumps = Convert.ToInt64(result["firstVisibleBackwardJumps"], CultureInfo.InvariantCulture);
        var lastVisibleBackwardJumps = Convert.ToInt64(result["lastVisibleBackwardJumps"], CultureInfo.InvariantCulture);
        var maximumLastVisibleAdvance = Convert.ToInt64(result["maximumLastVisibleAdvance"], CultureInfo.InvariantCulture);

        WaitForRenderToSettle(container, js, ".table-scroll-item", trackScrollHeight: true);

        Assert.Equal(510, totalItems);
        Assert.True(lastVisibleIndex > 499,
            $"End anchoring should materialize appended tail items while updates are still arriving. " +
            $"Total items: {totalItems}, last visible index: {lastVisibleIndex}, bottom gap: {bottomGap}px.");
        Assert.True(firstVisibleBackwardJumps == 0,
            $"The first visible item index must not move backward while following appended items. " +
            $"Backward index changes: {firstVisibleBackwardJumps}.");
        Assert.True(lastVisibleBackwardJumps == 0,
            $"The last visible item index must not move backward while following appended items. " +
            $"Backward index changes: {lastVisibleBackwardJumps}.");
        Assert.True(maximumLastVisibleAdvance <= 1,
            $"Following the tail should display each appended item instead of skipping intermediate indexes. " +
            $"Maximum last-visible index advance: {maximumLastVisibleAdvance}.");
        Assert.True(bottomGap <= 1,
            $"End anchoring should remain at the bottom while appending. Bottom gap: {bottomGap}px.");
    }

    [Fact]
    public void AnchorMode_End_AutomaticSortedHistory_DoesNotUndoBottomPin()
    {
        var js = (IJavaScriptExecutor)Browser;
        InstallEndAnchorCorrectionProbe(js);

        try
        {
            Browser.MountTestComponent<VirtualizationEndAnchorHistory>();
            var container = Browser.Exists(By.Id("scroll-container"));
            Browser.Equal("2696", () => Browser.Exists(By.Id("item-count")).Text);
            Browser.Equal("1", () => Browser.Exists(By.Id("initial-history-count")).Text);
            Browser.True(
                () => (bool)js.ExecuteScript("return window.__endAnchorCorrectionProbe.reachedBottom;"),
                TimeSpan.FromSeconds(10),
                "The loaded history must receive a real bottom pin before checking for rollback.");

            WaitForRenderToSettle(container, js, trackScrollHeight: true);

            AssertNoEndAnchorRollback(js, "automatic sorted history");
            Browser.True(() => GetBottomRenderedIndex(js) == 0 && IsScrolledToBottom(js, container));
        }
        finally
        {
            js.ExecuteScript("window.__endAnchorCorrectionProbe.restore();");
        }
    }

    [Fact]
    public void Table_StartAnchor_AsyncProvider_ContinuousPrepend_MaterializesNewHeadWithoutIndexReversal()
    {
        Browser.MountTestComponent<VirtualizationTableScrollWithAppend>();

        var container = Browser.Exists(By.Id("table-scroll-container"));
        var js = (IJavaScriptExecutor)Browser;
        EnableTableStartAnchor();

        var result = ExecuteContinuousHeadPrependProbe(container, js);
        var totalItems = Convert.ToInt64(result["totalItems"], CultureInfo.InvariantCulture);
        var firstVisibleIndex = Convert.ToInt64(result["firstVisibleIndex"], CultureInfo.InvariantCulture);
        var topGap = Convert.ToInt64(result["topGap"], CultureInfo.InvariantCulture);
        var firstVisibleBackwardJumps = Convert.ToInt64(result["firstVisibleBackwardJumps"], CultureInfo.InvariantCulture);
        var lastVisibleBackwardJumps = Convert.ToInt64(result["lastVisibleBackwardJumps"], CultureInfo.InvariantCulture);
        var maximumFirstVisibleAdvance = Convert.ToInt64(result["maximumFirstVisibleAdvance"], CultureInfo.InvariantCulture);

        WaitForRenderToSettle(container, js, ".table-scroll-item", trackScrollHeight: true);

        Assert.Equal(510, totalItems);
        Assert.True(firstVisibleIndex < 0,
            $"Start anchoring should materialize prepended head items while updates are still arriving. " +
            $"Total items: {totalItems}, first visible index: {firstVisibleIndex}, top gap: {topGap}px.");
        Assert.True(firstVisibleBackwardJumps == 0,
            $"The first visible item index must not move backward toward older items while following prepends. " +
            $"Backward index changes: {firstVisibleBackwardJumps}.");
        Assert.True(lastVisibleBackwardJumps == 0,
            $"The last visible item index must not move backward toward older items while following prepends. " +
            $"Backward index changes: {lastVisibleBackwardJumps}.");
        Assert.True(maximumFirstVisibleAdvance <= 1,
            $"Following the head should display each prepended item instead of skipping intermediate indexes. " +
            $"Maximum first-visible index advance: {maximumFirstVisibleAdvance}.");
        Assert.True(topGap <= 1,
            $"Start anchoring should remain at the top while prepending. Top gap: {topGap}px.");
    }

    [Fact]
    public void Table_StartAnchor_AsyncProvider_ContinuousPrependAfterLeavingHead_KeepsViewportStable()
    {
        Browser.MountTestComponent<VirtualizationTableScrollWithAppend>();

        var container = Browser.Exists(By.Id("table-scroll-container"));
        var js = (IJavaScriptExecutor)Browser;
        EnableTableStartAnchor();

        ScrollUntil(
            js,
            container,
            () => ScrollContainerWithWheelTo(js, container, 300),
            scrollTop => scrollTop > 200,
            "scrollTop > 200 after leaving the head");
        WaitForRenderToSettle(container, js, ".table-scroll-item", trackScrollHeight: true);

        var (anchorIndex, anchorOffset, _) = GetItemPositionInContainer(js, container, ".table-scroll-item td[data-index]");
        var result = ExecuteContinuousPrependAnchorStabilityProbe(container, js, anchorIndex, anchorOffset);
        var totalItems = Convert.ToInt64(result["totalItems"], CultureInfo.InvariantCulture);
        var missingAnchorFrames = Convert.ToInt64(result["missingAnchorFrames"], CultureInfo.InvariantCulture);
        var maximumAnchorDrift = Convert.ToDouble(result["maximumAnchorDrift"], CultureInfo.InvariantCulture);

        WaitForRenderToSettle(container, js, ".table-scroll-item", trackScrollHeight: true);

        Assert.Equal(510, totalItems);
        Assert.True(missingAnchorFrames == 0,
            $"The anchored item {anchorIndex} disappeared for {missingAnchorFrames} frames during continuous prepends.");
        Assert.True(maximumAnchorDrift <= 2,
            $"The anchored item {anchorIndex} moved by up to {maximumAnchorDrift}px during continuous prepends. " +
            $"Expected viewport offset: {anchorOffset}px.");
    }

    [Fact]
    public void ItemsIncrementalScroll_DoesNotJumpToStartOrEnd()
    {
        // Before the fix, each ~100px scroll produced large jumps in both directions.
        Browser.MountTestComponent<VirtualizationComponent>();

        Browser.True(() => GetElementCount(By.ClassName("incorrect-size-item")) > 0);

        var result = ExecuteContainerScrollJumpDetectionScript("incorrect-size-container");

        var maxJump = Convert.ToInt64(result["maxJump"], CultureInfo.InvariantCulture);
        var scrollDelta = Convert.ToInt64(result["scrollDelta"], CultureInfo.InvariantCulture);

        // Healthy behaviour: every step moves ~scrollDelta (100px)
        Assert.True(maxJump < scrollDelta * 4,
            $"Incremental scrolling should not cause the viewport to jump to the start/end of the list. " +
            $"Largest single-step jump was {maxJump}px (each step requested {scrollDelta}px). " +
            $"Down jumps: [{result["downJumps"]}]. Up jumps: [{result["upJumps"]}]. " +
            $"Large jumps indicate the Virtualize reserved-height compensation is over-shifting (issue #67729).");
    }

    private void MountAnchorModeComponent(string anchorMode, bool variableHeight = false, bool useItemsProvider = false, bool useDefaultComparer = false, bool delay = false)
    {
        if (delay && !useItemsProvider)
        {
            throw new ArgumentException($"{nameof(delay)} only applies to the ItemsProvider path; it has no effect when {nameof(useItemsProvider)} is false.", nameof(delay));
        }

        var configuration = $"{anchorMode}|{variableHeight}|{useItemsProvider}|{useDefaultComparer}|{delay}";
        Browser.MountTestComponent<VirtualizationAnchorMode>(configuration);
        var container = Browser.Exists(By.Id("scroll-container"));
        Browser.True(() =>
        {
            _ = GetItemPositionInContainer((IJavaScriptExecutor)Browser, container, ".item[data-index]");
            return true;
        }, TimeSpan.FromSeconds(15), "No rendered item appeared in the viewport");
    }

    private static void ScrollContainer(IJavaScriptExecutor js, IWebElement container, int scrollTop)
    {
        js.ExecuteScript(@"
            var el = arguments[0];
            el.scrollTop = arguments[1];
            el.dispatchEvent(new Event('scroll'));
        ", container, scrollTop);
    }

    private void ScrollContainerWithWheelTo(IJavaScriptExecutor js, IWebElement container, int scrollTop)
    {
        var deltaY = scrollTop - (int)GetScrollTop(js, container);
        var scrollOrigin = new WheelInputDevice.ScrollOrigin { Element = container };
        new Actions(Browser).ScrollFromOrigin(scrollOrigin, 0, deltaY).Perform();
    }

    private void AssertScrollTop(IJavaScriptExecutor js, IWebElement container, Func<long, bool> condition, string expectation)
    {
        long st = 0, sh = 0, ch = 0;
        try
        {
            Browser.True(() =>
            {
                st = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
                sh = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
                ch = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
                return condition(st);
            });
        }
        catch (Exception ex)
        {
            throw new Exception(
                $"Scroll assertion failed: expected {expectation}, " +
                $"but scrollTop={st}, scrollHeight={sh}, clientHeight={ch}, maxScrollTop={sh - ch}", ex);
        }
    }

    private void VerifyInitialPosition(
        string anchorMode,
        IWebElement container,
        IJavaScriptExecutor js,
        string listDescription)
    {
        if (anchorMode == "2")
        {
            AssertAtBottom(js, container, $"{listDescription} should initially start at the bottom in End mode");
        }
        else
        {
            AssertScrollTop(js, container, st => st < 2, $"{listDescription} should initially start at the top");
        }
    }

    private void AssertAtBottom(IJavaScriptExecutor js, IWebElement container, string expectation)
    {
        long st = 0, sh = 0, ch = 0;
        try
        {
            Browser.True(() =>
            {
                st = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
                sh = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
                ch = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
                return sh - st - ch < 2;
            }, TimeSpan.FromSeconds(10));
        }
        catch (Exception ex)
        {
            throw new Exception(
                $"Scroll assertion failed: expected {expectation}, " +
                $"but scrollTop={st}, scrollHeight={sh}, clientHeight={ch}, maxScrollTop={sh - ch}", ex);
        }
    }

    // Repeatedly issues `scroll` until the resulting scrollTop satisfies `condition`.
    // Used for test setup where the browser may silently clamp scrollTop (e.g. before
    // Virtualize has sized the spacer to make the target reachable). Do NOT use this
    // when the test's purpose is to verify that a single scroll command took effect —
    // use AssertScrollTop instead, which polls the position without re-issuing scrolls.
    private void ScrollUntil(IJavaScriptExecutor js, IWebElement container, Action scroll, Func<long, bool> condition, string expectation)
    {
        long st = 0, sh = 0, ch = 0;
        try
        {
            Browser.True(() =>
            {
                scroll();
                st = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
                sh = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
                ch = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
                return condition(st);
            });
        }
        catch (Exception ex)
        {
            throw new Exception(
                $"Scroll assertion failed: expected {expectation}, " +
                $"but scrollTop={st}, scrollHeight={sh}, clientHeight={ch}, maxScrollTop={sh - ch}", ex);
        }
    }

    private void ScrollToBottomAndWait(
        IWebElement container,
        IJavaScriptExecutor js,
        string visibleItemSelector = ".item[data-index]")
    {
        Browser.True(() =>
        {
            var sh = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
            ScrollContainer(js, container, (int)sh);
            var st = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
            var ch = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
            return sh - st - ch < 2;
        }, TimeSpan.FromSeconds(10));

        // Wait for Virtualize to render actual items visible in the viewport.
        // On Blazor Server, items may not appear immediately after scroll
        // convergence due to SignalR round-trip latency.
        Browser.True(() =>
        {
            var found = js.ExecuteScript(@"
                var c = arguments[0];
                var cr = c.getBoundingClientRect();
                var items = c.querySelectorAll(arguments[1]);
                for (var i = 0; i < items.length; i++) {
                    var ir = items[i].getBoundingClientRect();
                    if (ir.bottom > cr.top + 1 && ir.top < cr.bottom - 1) return true;
                }
                return false;
            ", container, visibleItemSelector);
            return found is bool b && b;
        }, TimeSpan.FromSeconds(5), "Visible items should be rendered after scrolling to bottom");
    }

    private void ScrollToTopAndWaitForRender(IWebElement container, IJavaScriptExecutor js)
    {
        ScrollUntil(js, container, () => ScrollContainer(js, container, 0),
            st => st < 2, "scrollTop < 2 after ScrollContainer(0)");

        Browser.True(() =>
        {
            ScrollContainer(js, container, 0);
            var itemZeroIsVisible = js.ExecuteScript(@"
                var c = arguments[0];
                var item = c.querySelector('.item[data-index=""0""]');
                if (!item || c.scrollTop >= 2) return false;
                var cr = c.getBoundingClientRect();
                var ir = item.getBoundingClientRect();
                return ir.bottom > cr.top + 1 && ir.top < cr.bottom - 1;
            ", container);
            return itemZeroIsVisible is bool visible && visible;
        }, TimeSpan.FromSeconds(10), "Item 0 should be visible after scrolling to the top");

        WaitForRenderToSettle(container, js);
        AssertScrollTop(js, container, st => st < 2, "list should remain at the top after rendering settles");
    }

    private void ScrollMidListAndWaitForRender(IWebElement container, IJavaScriptExecutor js)
    {
        ScrollUntil(js, container, () => ScrollContainer(js, container, 5000),
            st => st is > 4000 and < 6000, "4000 < scrollTop < 6000 after ScrollContainer(5000)");
        // Wait for Virtualize to render items at the new scroll position.
        Browser.True(() =>
        {
            var scrollTop = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
            if (scrollTop is <= 4000 or >= 6000)
            {
                ScrollContainer(js, container, 5000);
                return false;
            }

            var result = js.ExecuteScript(@"
                var container = arguments[0];
                var containerRect = container.getBoundingClientRect();
                var items = container.querySelectorAll('.item[data-index]');

                for (var i = 0; i < items.length; i++) {
                    var item = items[i];
                    var idx = parseInt(item.getAttribute('data-index'), 10);
                    var itemRect = item.getBoundingClientRect();

                    if (!Number.isNaN(idx)
                        && idx > 20
                        && itemRect.bottom > containerRect.top + 1
                        && itemRect.top < containerRect.bottom - 1) {
                        return true;
                    }
                }

                return false;
            ", container);

            return result is bool isVisible && isVisible;
        });
    }
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnchorMode_None_PrependAtTop_ViewportStaysStable(bool variableHeight, bool useItemsProvider)
    {
        MountAnchorModeComponent("0", variableHeight, useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        Assert.Equal(0, (long)js.ExecuteScript("return arguments[0].scrollTop", container));

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "None mode at top: same item should stay at same position after prepend",
            driftTolerance: 2);

        // Scroll up and verify prepended items are actually reachable.
        ScrollUntil(js, container, () => ScrollContainerWithWheelTo(js, container, 0),
            st => st == 0, "scrollTop == 0 after wheel scroll");
        Browser.True(() =>
        {
            return container.FindElements(By.CssSelector("[data-index='-10']")).Count > 0;
        }, TimeSpan.FromSeconds(5), "None mode: prepended items should be reachable after scrolling up");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnchorMode_None_LargeAppendAtBottom_DoesNotFollowToBottom(bool variableHeight, bool useItemsProvider)
    {
        MountAnchorModeComponent("0", variableHeight, useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollToBottomAndWait(container, js);

        Browser.Exists(By.Id("append-many-items")).Click();
        Browser.Contains("Appended 100 items", () => Browser.Exists(By.Id("status")).Text);
        // The viewport should NOT end up at the very bottom of 600 items.
        var st2 = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        var sh2 = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
        var ch2 = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
        var gap = sh2 - st2 - ch2;
        Assert.True(gap > 2000,
            $"None mode: should not converge to bottom after large append. " +
            $"scrollTop: {st2}, scrollHeight: {sh2}, gap: {gap}");
    }

    // Append at bottom in None mode: the viewport should not auto-scroll to follow
    // appended content. Pixel-perfect stability requires height cache (Option B);
    // for now we verify the viewport doesn't jump to the very bottom.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnchorMode_None_AppendAtBottom_NoAutoScroll(bool useItemsProvider)
    {
        MountAnchorModeComponent("0", useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollToBottomAndWait(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("append-items")).Click();
        Browser.Contains("Appended 10 items", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "None mode at bottom: same item should stay at same position after small append",
            driftTolerance: 2);

        js.ExecuteScript("arguments[0].scrollTop = 0;", container);
        Browser.True(
            () => container.FindElements(By.CssSelector(".item[data-index='0']")).Any(item => item.Displayed),
            TimeSpan.FromSeconds(10),
            "Scripted scroll after append should render the first item");
    }

    private void ScrollNearTopAndWaitForRender(IWebElement container, IJavaScriptExecutor js)
    {
        ScrollToTopAndWaitForRender(container, js);
        ScrollContainer(js, container, 200);
        AssertScrollTop(js, container, st => st >= 150, "scrollTop >= 150 after ScrollContainer(200)");
        Browser.True(() =>
        {
            var items = container.FindElements(By.CssSelector(".item[data-index]"));
            return items.Count > 0;
        });
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("2", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("2", true)]
    [InlineData("0", true, true)]
    [InlineData("1", true, true)]
    public void AnchorMode_NearTop_PrependKeepsViewportStable(string anchorMode, bool useItemsProvider, bool useDefaultComparer = false)
    {
        MountAnchorModeComponent(anchorMode, useItemsProvider: useItemsProvider, useDefaultComparer: useDefaultComparer, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollNearTopAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            $"AnchorMode {anchorMode} near top (defaultComparer={useDefaultComparer}): viewport should stay stable after prepend",
            driftTolerance: 2);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("2", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("2", true)]
    public void AnchorMode_NearTop_AppendKeepsViewportStable(string anchorMode, bool useItemsProvider)
    {
        MountAnchorModeComponent(anchorMode, useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollNearTopAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("append-items")).Click();
        Browser.Contains("Appended 10 items", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            $"AnchorMode {anchorMode} near top: viewport should stay stable after append",
            driftTolerance: 2);
    }
    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("2", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("2", true)]
    public void AnchorMode_Top_AppendKeepsViewportStable(string anchorMode, bool useItemsProvider)
    {
        MountAnchorModeComponent(anchorMode, useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        VerifyInitialPosition(anchorMode, container, js, "list");
        if (anchorMode == "2")
        {
            ScrollToTopAndWaitForRender(container, js);
        }

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("append-items")).Click();
        Browser.Contains("Appended 10 items", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            $"AnchorMode {anchorMode} at top: viewport should stay stable after append",
            driftTolerance: 2);
    }
    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("2", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("2", true)]
    public void AnchorMode_Bottom_PrependKeepsViewportStable(string anchorMode, bool useItemsProvider)
    {
        MountAnchorModeComponent(anchorMode, useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollToBottomAndWait(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            $"AnchorMode {anchorMode} at bottom: viewport should stay stable after prepend",
            driftTolerance: 2);
    }
    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("0", true, true)]
    [InlineData("1", true, true)]
    public void AnchorMode_MidList_AppendKeepsViewportStable(string anchorMode, bool useItemsProvider, bool useDefaultComparer = false)
    {
        MountAnchorModeComponent(anchorMode, useItemsProvider: useItemsProvider, useDefaultComparer: useDefaultComparer, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollMidListAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("append-items")).Click();
        Browser.Contains("Appended 10 items", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            $"AnchorMode {anchorMode} mid-list (defaultComparer={useDefaultComparer}): viewport should stay stable after append",
            driftTolerance: 2);
    }
    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("2", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("2", true)]
    public void AnchorMode_EndKeyJumpsToBottom(string anchorMode, bool useItemsProvider)
    {
        MountAnchorModeComponent(anchorMode, useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        VerifyInitialPosition(anchorMode, container, js, "list");
        if (anchorMode == "2")
        {
            ScrollToTopAndWaitForRender(container, js);
        }

        // End key should always work regardless of anchor mode.
        container.SendKeys(Keys.End);

        Browser.True(() =>
        {
            var scrollTop = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
            var scrollHeight = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
            var clientHeight = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
            return scrollHeight - scrollTop - clientHeight < 2;
        }, TimeSpan.FromSeconds(10), $"AnchorMode {anchorMode}: End key should jump to the bottom of the list");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    public void AnchorMode_VariableHeight_EndKeyFromTop_JumpsToBottom(string anchorMode)
    {
        MountAnchorModeComponent(anchorMode, variableHeight: true, useItemsProvider: true, delay: true);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        AssertScrollTop(js, container, st => st < 50, "list should start near the top");

        container.SendKeys(Keys.End);

        long lastSh = -1;
        Browser.True(() =>
        {
            var placeholdersInViewport = (long)js.ExecuteScript(@"
                var c = arguments[0], cr = c.getBoundingClientRect(), n = 0;
                var els = c.querySelectorAll('.loading-placeholder');
                for (var i = 0; i < els.length; i++) {
                    var r = els[i].getBoundingClientRect();
                    if (r.bottom > cr.top + 1 && r.top < cr.bottom - 1) n++;
                }
                return n;", container);
            var sh = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
            var settled = placeholdersInViewport == 0 && sh == lastSh;
            lastSh = sh;
            return settled;
        }, TimeSpan.FromSeconds(10), $"AnchorMode {anchorMode}: list should settle with real (non-placeholder) rows after End");

        var stEnd = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        var shEnd = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
        var chEnd = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
        var gap = shEnd - stEnd - chEnd;
        Assert.True(gap <= 1,
            $"AnchorMode {anchorMode}: after a single End press and the provider resolving real rows, the viewport " +
            $"should rest at the very bottom, but it is {gap}px short (scrollTop={stEnd}, scrollHeight={shEnd}, clientHeight={chEnd}).");
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("2", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("2", true)]
    public void AnchorMode_HomeKeyJumpsToTop(string anchorMode, bool useItemsProvider)
    {
        MountAnchorModeComponent(anchorMode, useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        // Scroll to mid-list first.
        ScrollMidListAndWaitForRender(container, js);

        // Home key should always work regardless of anchor mode.
        container.SendKeys(Keys.Home);

        Browser.True(() =>
        {
            var scrollTop = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
            return scrollTop < 2;
        }, TimeSpan.FromSeconds(10), $"AnchorMode {anchorMode}: Home key should jump to the top of the list");

        Browser.True(() => container.FindElements(By.CssSelector("[data-index='0']")).Count > 0,
            $"AnchorMode {anchorMode}: item 0 should be visible after Home key");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnchorMode_End_HomeKeyFromBottom_JumpsToTop(bool variableHeight)
    {
        MountAnchorModeComponent("2", variableHeight, useItemsProvider: true, delay: true);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollToBottomAndWait(container, js);

        container.SendKeys(Keys.Home);

        long stHome = 0;
        Browser.True(() =>
        {
            stHome = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
            return stHome < 2;
        }, TimeSpan.FromSeconds(10), $"End mode (variableHeight={variableHeight}): Home key from the bottom should jump to the top of the list (scrollTop={stHome})");

        Browser.True(() => container.FindElements(By.CssSelector("[data-index='0']")).Count > 0,
            "End mode: item 0 should be visible after Home key from the bottom");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnchorMode_None_MidList_ViewportStable(bool useItemsProvider)
    {
        MountAnchorModeComponent("0", useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollMidListAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "None mode mid-list: viewport should stay visually stable after prepend",
            compareWholePixels: true);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnchorMode_None_ItemExpansionAfterPrepend_NoGap(bool variableHeight, bool useItemsProvider)
    {
        MountAnchorModeComponent("0", variableHeight, useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollMidListAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        // Wait for anchor restore to settle before expanding an item.
        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "None mode: viewport should stay stable after prepend",
            driftTolerance: 5);

        Browser.Exists(By.Id("expand-item")).Click();
        Browser.Contains("Expanded item", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "None mode: viewport should stay stable after prepend + item expansion",
            driftTolerance: 5);

        // No visible gaps between rendered items
        var hasGap = js.ExecuteScript(@"
            var c = arguments[0];
            var items = c.querySelectorAll('.item[data-index]');
            var cr = c.getBoundingClientRect();
            for (var i = 0; i < items.length - 1; i++) {
                var bottom = items[i].getBoundingClientRect().bottom;
                var nextTop = items[i + 1].getBoundingClientRect().top;
                if (nextTop - bottom > 2 &&
                    bottom > cr.top && nextTop < cr.bottom) {
                    return true;
                }
            }
            return false;
        ", container);
        Assert.False(hasGap is bool g && g,
            "No visible gaps should exist between rendered items");
    }

    [Fact]
    public void AnchorMode_None_AsyncProvider_PrependKeepsViewportStable()
    {
        MountAnchorModeComponent("0", variableHeight: true, useItemsProvider: true, delay: true);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollMidListAndWaitForRender(container, js);
        // With provider delay, wait for the visible items to fully settle
        // (provider round-trips complete and _itemsBefore stabilizes).
        WaitForRenderToSettle(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("prepend-items")).Click();
        // Wait for all provider calls to complete (RefreshDataAsync finishes).
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);
        // Wait for the final render + restore to settle.
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "Async provider: viewport should stay stable after prepend despite placeholder transition",
            driftTolerance: 5);
    }

    [Fact]
    public void AnchorMode_None_AsyncProvider_ScrollDoesNotFlash()
    {
        MountAnchorModeComponent("0", variableHeight: true, useItemsProvider: true, delay: true);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        // Scroll through items incrementally, checking for backward index jumps (flashing).
        var result = js.ExecuteAsyncScript(@"
            var done = arguments[arguments.length - 1];
            var container = arguments[0];
            (async () => {
                const SCROLL_INCREMENT = 200;
                const MAX_ITERATIONS = 50;
                const SETTLE_MS = 100; // Short settle — we're testing for flashing, not waiting for full load

                let prevTopIndex = -1;
                let flashCount = 0;
                let maxIndexSeen = -1;

                for (let i = 0; i < MAX_ITERATIONS; i++) {
                    container.scrollTop += SCROLL_INCREMENT;
                    await new Promise(r => setTimeout(r, SETTLE_MS));

                    var items = container.querySelectorAll('.item[data-index]');
                    var containerRect = container.getBoundingClientRect();
                    let topIndex = -1;
                    let topIsPlaceholder = false;

                    // Detect whether the topmost-visible row is a placeholder (no data-index)
                    var topCandidates = container.querySelectorAll('.item[data-index], .loading-placeholder');
                    for (var k = 0; k < topCandidates.length; k++) {
                        var rk = topCandidates[k].getBoundingClientRect();
                        if (rk.bottom > containerRect.top + 2 && rk.top < containerRect.bottom - 2) {
                            topIsPlaceholder = !topCandidates[k].hasAttribute('data-index');
                            break;
                        }
                    }

                    // If the viewport is all placeholders, the async provider's in-flight fetch
                    // is being repeatedly cancelled by our fast scroll loop. Pause briefly so
                    // it can complete — this preserves the flash assertion (prevTopIndex carries
                    // across the gap) and keeps forward-progress on slow CI agents.
                    let waited = 0;
                    while ((items.length === 0 || topIsPlaceholder) && waited < 1500) {
                        await new Promise(r => setTimeout(r, 100));
                        waited += 100;
                        items = container.querySelectorAll('.item[data-index]');
                        containerRect = container.getBoundingClientRect();
                        topIsPlaceholder = false;
                        topCandidates = container.querySelectorAll('.item[data-index], .loading-placeholder');
                        for (var k = 0; k < topCandidates.length; k++) {
                            var rk = topCandidates[k].getBoundingClientRect();
                            if (rk.bottom > containerRect.top + 2 && rk.top < containerRect.bottom - 2) {
                                topIsPlaceholder = !topCandidates[k].hasAttribute('data-index');
                                break;
                            }
                        }
                    }

                    for (var j = 0; j < items.length; j++) {
                        var rect = items[j].getBoundingClientRect();
                        if (rect.bottom > containerRect.top + 2 && rect.top < containerRect.bottom - 2) {
                            topIndex = parseInt(items[j].getAttribute('data-index'), 10);
                            break;
                        }
                    }

                    if (topIndex >= 0) {
                        if (topIndex > maxIndexSeen) maxIndexSeen = topIndex;
                        if (prevTopIndex >= 0 && topIndex < prevTopIndex - 3) {
                            flashCount++;
                        }
                        prevTopIndex = topIndex;
                    }

                    // Stop if we've reached near the end.
                    if (container.scrollHeight - container.scrollTop - container.clientHeight < 2) break;
                }

                done({
                    flashCount: flashCount,
                    maxIndexSeen: maxIndexSeen
                });
            })();
        ", container) as Dictionary<string, object>;

        int Int(string k) => Convert.ToInt32(result[k], CultureInfo.InvariantCulture);
        var flashCount = Int("flashCount");
        var maxIndexSeen = Int("maxIndexSeen");

        Assert.True(flashCount == 0,
            $"Async provider: scrolling should not flash/jump backward. " +
            $"Detected {flashCount} backward jumps, max index seen: {maxIndexSeen}.");
        Assert.True(maxIndexSeen >= 50,
            $"Should have scrolled through some items but only reached index {maxIndexSeen}.");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnchorMode_Start_PrependAtTop_NewItemsVisible(bool variableHeight, bool useItemsProvider)
    {
        MountAnchorModeComponent("1", variableHeight, useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        Assert.Equal(0, (long)js.ExecuteScript("return arguments[0].scrollTop", container));

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);

        WaitForRenderToSettle(container, js);
        var scrollTopAfter = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        Assert.True(scrollTopAfter < 50,
            $"Beginning mode: should stay near top after prepend, but scrollTop was {scrollTopAfter}");

        Browser.True(() => container.FindElements(By.CssSelector("[data-index='-10']")).Count > 0);
    }

    // Append at bottom in Beginning mode: the viewport should not auto-scroll.
    // Beginning only pins the top edge. Pixel-perfect stability requires height
    // cache (Option B); for now we verify it doesn't jump to the new bottom.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnchorMode_Start_AppendAtBottom_ViewportStable(bool useItemsProvider)
    {
        MountAnchorModeComponent("1", useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollToBottomAndWait(container, js);

        Browser.Exists(By.Id("append-many-items")).Click();
        Browser.Contains("Appended 100 items", () => Browser.Exists(By.Id("status")).Text);

        // Beginning mode: no convergence to chase the new bottom.
        var st = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        var sh = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
        var ch = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
        var gap = sh - st - ch;
        Assert.True(gap > 2000,
            $"Beginning mode: should not follow to bottom after append. " +
            $"scrollTop: {st}, scrollHeight: {sh}, gap: {gap}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnchorMode_Start_SmallAppendAtBottom_ViewportStable(bool useItemsProvider)
    {
        MountAnchorModeComponent("1", useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollToBottomAndWait(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("append-items")).Click();
        Browser.Contains("Appended 10 items", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "Beginning mode at bottom: same item should stay at same position after small append",
            driftTolerance: 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnchorMode_Start_MidList_ViewportStable(bool useItemsProvider)
    {
        MountAnchorModeComponent("1", useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollMidListAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "Beginning mode mid-list: viewport should stay stable after prepend");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnchorMode_End_PrependAtTop_ViewportStaysStable(bool variableHeight, bool useItemsProvider)
    {
        MountAnchorModeComponent("2", variableHeight, useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        VerifyInitialPosition("2", container, js, "list");
        ScrollToTopAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        // End mode at the top: viewport should stay stable — the same items
        // stay visible. scrollTop may increase to compensate for prepended items.
        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "End mode at top: viewport should stay stable after prepend",
            driftTolerance: variableHeight ? 5 : 2);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnchorMode_End_AppendAtBottom_ViewportFollows(bool variableHeight, bool useItemsProvider)
    {
        MountAnchorModeComponent("2", variableHeight, useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollToBottomAndWait(container, js);

        Browser.Exists(By.Id("append-items")).Click();
        Browser.Contains("Appended 10 items", () => Browser.Exists(By.Id("status")).Text);

        Browser.True(() =>
        {
            var st = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
            var sh = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
            var ch = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
            return sh - st - ch < 2;
        }, "End mode: viewport should follow new content to the bottom after append");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnchorMode_End_MidList_ViewportStable(bool useItemsProvider)
    {
        MountAnchorModeComponent("2", useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollMidListAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "End mode mid-list: viewport should stay stable after prepend");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnchorMode_End_AppendAtMidList_DoesNotAutoScroll(bool useItemsProvider)
    {
        MountAnchorModeComponent("2", useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollMidListAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, scrollTopBefore) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("append-items")).Click();
        Browser.Contains("Appended 10 items", () => Browser.Exists(By.Id("status")).Text);

        WaitForRenderToSettle(container, js);
        var (_, relTopAfter, scrollTopAfter) = GetItemPositionInContainer(js, container, ".item", indexBefore);
        Assert.True(Math.Abs(scrollTopAfter - scrollTopBefore) < 2,
            $"End mode mid-list: scrollTop should not change on append. Before: {scrollTopBefore}, After: {scrollTopAfter}");
        Assert.True(Math.Abs(relTopAfter - relTopBefore) < 2,
            $"End mode mid-list: visible item should not shift on append. " +
            $"relTop before: {relTopBefore}, after: {relTopAfter}");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnchorMode_End_LargeAppendAtBottom_StillFollows(bool variableHeight, bool useItemsProvider)
    {
        MountAnchorModeComponent("2", variableHeight, useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollToBottomAndWait(container, js);

        Browser.Exists(By.Id("append-many-items")).Click();
        Browser.Contains("Appended 100 items", () => Browser.Exists(By.Id("status")).Text);

        const string maxIndexScript =
            "var els = arguments[0].querySelectorAll('.item[data-index]');" +
            " var m = -1; for (var i = 0; i < els.length; i++) {" +
            " var v = parseInt(els[i].getAttribute('data-index'), 10); if (v > m) { m = v; } } return m;";

        long st = 0, sh = 0, ch = 0, maxIndex = -1;
        var pinnedToBottom = false;
        var tailMaterialized = false;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(30))
        {
            st = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
            sh = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
            ch = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
            maxIndex = (long)js.ExecuteScript(maxIndexScript, container);

            pinnedToBottom = sh - st - ch < 2;
            tailMaterialized = maxIndex >= 1099;
            if (pinnedToBottom && tailMaterialized)
            {
                break;
            }

            System.Threading.Thread.Sleep(500);
        }

        Assert.True(pinnedToBottom,
            $"End mode: large append should auto-follow to the new bottom without manual scrolling. " +
            $"Final: scrollTop={st}, scrollHeight={sh}, clientHeight={ch}, gap={sh - st - ch} (want <2), " +
            $"maxRenderedIndex={maxIndex} (want 1099). variableHeight={variableHeight}, useItemsProvider={useItemsProvider}. " +
            $"A gap far above 0 with scrollTop near the OLD bottom means the viewport was stranded (auto-follow pin skipped).");

        // The rows at the new bottom must materialize as real items (not async placeholders)
        Assert.True(tailMaterialized,
            $"End mode: the last real row (index 1099) must be visible at the bottom. " +
            $"maxRenderedIndex={maxIndex}, scrollTop={st}, scrollHeight={sh}, clientHeight={ch}, gap={sh - st - ch}.");
    }

    [Fact]
    public void AnchorMode_End_SmallDataset_AppendFollowsToBottom()
    {
        MountAnchorModeComponent("2");

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        // Reduce to 5 items — all fit in viewport, spacerAfter height should be 0.
        Browser.Exists(By.Id("set-small-count")).Click();
        Browser.Contains("Set to 5 items", () => Browser.Exists(By.Id("status")).Text);
        Browser.True(() => GetElementCount(container, ".item") > 0);

        // Scroll to bottom (may already be there if content fits).
        ScrollToBottomAndWait(container, js);

        // Append 10 items — now there's more content than viewport.
        Browser.Exists(By.Id("append-items")).Click();
        Browser.Contains("Appended 10 items", () => Browser.Exists(By.Id("status")).Text);

        // End mode should auto-follow to bottom even though spacerAfter was 0 before append.
        Browser.True(() =>
        {
            var st = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
            var sh = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
            var ch = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
            return st > 0 && sh - st - ch < 2;
        }, TimeSpan.FromSeconds(10), "End mode: small dataset append should follow to bottom");
    }

    [Fact]
    public void AnchorMode_End_GrowingDataset_AppendFollowsToBottom()
    {
        MountAnchorModeComponent("2");

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        // Reduce to 5 items — all fit in viewport, no scrollbar needed.
        Browser.Exists(By.Id("set-small-count")).Click();
        Browser.Contains("Set to 5 items", () => Browser.Exists(By.Id("status")).Text);
        Browser.True(() => GetElementCount(container, ".item") > 0);

        // Add items one at a time. End mode should keep following to bottom
        // even before a scrollbar appears (spacerAfter is 0).
        for (var i = 0; i < 20; i++)
        {
            Browser.Exists(By.Id("append-one-item")).Click();
            Browser.Contains("Appended 1 item", () => Browser.Exists(By.Id("status")).Text);
        }

        // After adding 20 items (total 25), a scrollbar should exist
        // and End mode should have followed to the bottom.
        Browser.True(() =>
        {
            var st = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
            var sh = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
            var ch = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
            return st > 0 && sh - st - ch < 2;
        }, TimeSpan.FromSeconds(10),
            "End mode: growing dataset (one at a time) should follow to bottom");
    }

    [Theory(Skip = "https://github.com/dotnet/aspnetcore/issues/66509")]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("2", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("2", true)]
    public void AnchorMode_DeleteAboveViewport_ViewportStaysStable(string anchorMode, bool useItemsProvider)
    {
        MountAnchorModeComponent(anchorMode, useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollMidListAndWaitForRender(container, js);
        WaitForRenderToSettle(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("delete-above")).Click();
        Browser.Contains("Deleted 10 items from above", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            $"AnchorMode {anchorMode} (provider={useItemsProvider}): viewport should stay stable after deleting items above",
            driftTolerance: 5);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("2", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("2", true)]
    public void AnchorMode_DeleteBelowViewport_ViewportStaysStable(string anchorMode, bool useItemsProvider)
    {
        MountAnchorModeComponent(anchorMode, useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollMidListAndWaitForRender(container, js);
        WaitForRenderToSettle(container, js);

        var (indexBefore, relTopBefore, scrollTopBefore) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("delete-below")).Click();
        Browser.Contains("Deleted 10 items from below", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        var (indexAfter, relTopAfter, scrollTopAfter) = GetItemPositionInContainer(js, container, ".item");
        Assert.Equal(indexBefore, indexAfter);
        Assert.True(Math.Abs(scrollTopAfter - scrollTopBefore) < 5,
            $"AnchorMode {anchorMode} (provider={useItemsProvider}): scrollTop should not change after deleting items below. " +
            $"Before: {scrollTopBefore}, After: {scrollTopAfter}");
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", false)]
    [InlineData("2", false)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("2", true)]
    public void AnchorMode_DeleteAtViewportTop_FirstSurvivingItemJumpsToTheTop(string anchorMode, bool useItemsProvider)
    {
        MountAnchorModeComponent(anchorMode, useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        // Scroll down a small amount so the anchor item (around index 4-5) is
        // within the range of "Delete 10 from top" (items 0-9).
        ScrollUntil(js, container, () => ScrollContainer(js, container, 200),
            st => st > 100, "scrollTop > 100 after ScrollContainer(200)");
        WaitForRenderToSettle(container, js);

        // Delete 10 from the top — this removes items 0-9, including the anchor.
        Browser.Exists(By.Id("delete-above")).Click();
        Browser.Contains("Deleted 10 items from above", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        // Items should still be rendered.
        Browser.True(() => GetElementCount(container, ".item") > 0,
            "Items should still be rendered after deletion at viewport");

        // The first visible item should be the first surviving item (index 10),
        // since items 0-9 were deleted and the viewport shifts up naturally.
        var (firstVisibleIndex, _, _) = GetItemPositionInContainer(js, container, ".item");
        var firstVisibleIdx = int.Parse(firstVisibleIndex, CultureInfo.InvariantCulture);
        Assert.True(firstVisibleIdx >= 10,
            $"After deleting items 0-9, the first visible item should be >= 10, but was {firstVisibleIdx}");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnchorMode_Start_LargePrependAtTop_StillShowsNewItems(bool variableHeight, bool useItemsProvider)
    {
        MountAnchorModeComponent("1", variableHeight, useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        Assert.Equal(0, (long)js.ExecuteScript("return arguments[0].scrollTop", container));

        Browser.Exists(By.Id("prepend-many-items")).Click();
        Browser.Contains("Prepended 100 items", () => Browser.Exists(By.Id("status")).Text);

        WaitForRenderToSettle(container, js);
        var scrollTopAfter = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        Assert.True(scrollTopAfter < 50,
            $"Beginning mode: large prepend should still pin to top, but scrollTop was {scrollTopAfter}");

        Browser.True(() => container.FindElements(By.CssSelector("[data-index='-100']")).Count > 0);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnchorMode_None_LargePrependAtTop_ViewportStaysStable(bool variableHeight, bool useItemsProvider)
    {
        MountAnchorModeComponent("0", variableHeight, useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        Assert.Equal(0, (long)js.ExecuteScript("return arguments[0].scrollTop", container));

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("prepend-many-items")).Click();
        Browser.Contains("Prepended 100 items", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        // None mode at the top: viewport should stay stable — the same item
        // stays at the same position regardless of how many items were prepended.
        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "None mode at top: viewport should stay stable after large prepend",
            driftTolerance: variableHeight ? 5 : 2);

        // Scroll up and verify the prepended items are actually reachable.
        ScrollUntil(js, container, () => ScrollContainerWithWheelTo(js, container, 0),
            st => st == 0, "scrollTop == 0 after wheel scroll");
        Browser.True(() =>
        {
            return container.FindElements(By.CssSelector("[data-index='-100']")).Count > 0;
        }, TimeSpan.FromSeconds(5), "None mode: prepended items should be reachable after scrolling up");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnchorMode_End_LargePrependAtTop_ViewportStaysStable(bool variableHeight, bool useItemsProvider)
    {
        MountAnchorModeComponent("2", variableHeight, useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        VerifyInitialPosition("2", container, js, "list");
        ScrollToTopAndWaitForRender(container, js);

        var (indexBefore, relTopBefore, _) = GetItemPositionInContainer(js, container, ".item");

        Browser.Exists(By.Id("prepend-many-items")).Click();
        Browser.Contains("Prepended 100 items", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        // End mode at the top: viewport should stay stable — the same items
        // stay visible. scrollTop may increase to compensate for prepended items.
        AssertViewportStaysStable(
            js,
            By.Id("scroll-container"),
            ".item",
            indexBefore,
            relTopBefore,
            "End mode at top: viewport should stay stable after large prepend",
            driftTolerance: variableHeight ? 5 : 2);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public virtual void AnchorMode_End_AppendAfterLeavingBottom_DoesNotReengage(bool variableHeight, bool useItemsProvider)
    {
        MountAnchorModeComponent("2", variableHeight, useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollToBottomAndWait(container, js);

        Browser.Exists(By.Id("append-items")).Click();
        Browser.Contains("Appended 10 items", () => Browser.Exists(By.Id("status")).Text);
        Browser.True(() =>
        {
            var st = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
            var sh = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
            var ch = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
            return sh - st - ch < 2;
        }, "End mode: first append should follow to bottom");

        var currentScrollTop = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        var targetScrollTop = (int)(currentScrollTop - 500);
        ScrollUntil(js, container, () => ScrollContainerWithWheelTo(js, container, targetScrollTop),
            st => st < currentScrollTop - 100,
            $"scrollTop < {currentScrollTop - 100} after scrolling away from bottom");
        WaitForRenderToSettle(container, js);

        var scrollTopBeforeSecondAppend = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        var scrollHeightBeforeSecondAppend = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
        var clientHeightBeforeSecondAppend = (long)js.ExecuteScript("return arguments[0].clientHeight", container);

        Browser.Exists(By.Id("append-items")).Click();
        Browser.Contains("Appended 10 items", () => Browser.Exists(By.Id("status")).Text);

        WaitForRenderToSettle(container, js);
        var scrollTopAfterSecondAppend = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        var scrollHeightAfterSecondAppend = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
        Assert.True(Math.Abs(scrollTopAfterSecondAppend - scrollTopBeforeSecondAppend) < 2,
            $"End mode: should not re-engage after leaving bottom. " +
            $"scrollTop before: {scrollTopBeforeSecondAppend}, after: {scrollTopAfterSecondAppend}, " +
            $"scrollHeight before: {scrollHeightBeforeSecondAppend}, after: {scrollHeightAfterSecondAppend}, " +
            $"clientHeight: {clientHeightBeforeSecondAppend}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnchorMode_End_SmallDataset_AppendAfterScrollingUpAFewRows_DoesNotReengage(bool useItemsProvider)
    {
        MountAnchorModeComponent("2", useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        // Enter the console-logs regime: large overscan + dataset taller than the viewport but
        // with fewer total items than the visible capacity.
        Browser.Exists(By.Id("set-console-scenario")).Click();
        Browser.Contains("Console scenario", () => Browser.Exists(By.Id("status")).Text);
        Browser.True(() => GetElementCount(container, ".item") > 6);
        WaitForRenderToSettle(container, js);

        // Start pinned at the bottom (End mode), then scroll UP just a few rows (~3 * 50px).
        ScrollToBottomAndWait(container, js);
        var bottomScrollTop = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        var targetScrollTop = (int)(bottomScrollTop - 150);
        ScrollUntil(js, container, () => ScrollContainerWithWheelTo(js, container, targetScrollTop),
            st => st <= bottomScrollTop - 100,
            $"scrolled up a few rows from the bottom (target {targetScrollTop})");
        WaitForRenderToSettle(container, js);

        var scrollTopBefore = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        var scrollHeightBefore = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
        var clientHeight = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
        Assert.True(scrollHeightBefore - scrollTopBefore - clientHeight > 50,
            "Precondition: the user should be scrolled up away from the bottom before the append.");

        Browser.Exists(By.Id("append-items")).Click();
        Browser.Contains("Appended 10 items", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        var scrollTopAfter = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        var scrollHeightAfter = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
        Assert.True(Math.Abs(scrollTopAfter - scrollTopBefore) < 5,
            $"End mode (small dataset): after the user scrolled up only a few rows, an append must NOT " +
            $"re-engage and pull the viewport back to the bottom. " +
            $"scrollTop before: {scrollTopBefore}, after: {scrollTopAfter}, " +
            $"scrollHeight before: {scrollHeightBefore}, after: {scrollHeightAfter}, clientHeight: {clientHeight}");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnchorMode_Start_PrependAfterLeavingTop_DoesNotReengage(bool variableHeight, bool useItemsProvider)
    {
        MountAnchorModeComponent("1", variableHeight, useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        Assert.Equal(0, (long)js.ExecuteScript("return arguments[0].scrollTop", container));

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);
        Browser.True(() => container.FindElements(By.CssSelector("[data-index='-10']")).Count > 0);
        WaitForRenderToSettle(container, js);

        ScrollUntil(js, container, () => ScrollContainerWithWheelTo(js, container, 500),
            st => st > 200, "scrollTop > 200 after wheel scroll");
        WaitForRenderToSettle(container, js);

        var scrollTopBefore = (long)js.ExecuteScript("return arguments[0].scrollTop", container);

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);

        WaitForRenderToSettle(container, js);
        var scrollTopAfter = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        Assert.True(scrollTopAfter > 200,
            $"Beginning mode: should not pull user back to top after leaving. " +
            $"scrollTop before: {scrollTopBefore}, after: {scrollTopAfter} (expected >200, not near 0)");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnchorMode_Start_SmallDataset_PrependAfterScrollingDownAFewRows_DoesNotReengage(bool useItemsProvider)
    {
        MountAnchorModeComponent("1", useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        // Enter the console-logs regime: large overscan + dataset taller than the viewport but
        // with fewer total items than the visible capacity.
        Browser.Exists(By.Id("set-console-scenario")).Click();
        Browser.Contains("Console scenario", () => Browser.Exists(By.Id("status")).Text);
        Browser.True(() => GetElementCount(container, ".item") > 6);
        WaitForRenderToSettle(container, js);

        // Start pinned at the top (Start mode), then scroll DOWN just a few rows (~3 * 50px).
        Assert.Equal(0, (long)js.ExecuteScript("return arguments[0].scrollTop", container));
        ScrollUntil(js, container, () => ScrollContainerWithWheelTo(js, container, 150),
            st => st >= 100,
            "scrolled down a few rows from the top (target 150)");
        WaitForRenderToSettle(container, js);

        var scrollTopBefore = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        Assert.True(scrollTopBefore >= 100,
            "Precondition: the user should be scrolled down away from the top before the prepend.");

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);
        WaitForRenderToSettle(container, js);

        // A stable viewport keeps scrollTop at (or below, once the prepended rows push content down)
        // where the user left it. The bug would instead snap scrollTop back toward 0.
        var scrollTopAfter = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        Assert.True(scrollTopAfter >= 100,
            $"Start mode (small dataset): after the user scrolled down a few rows, a prepend must NOT " +
            $"re-engage and pull the viewport back to the top. " +
            $"scrollTop before: {scrollTopBefore}, after: {scrollTopAfter} (expected >=100, not near 0)");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnchorMode_Start_LargeAppendAtBottom_DoesNotFollowToBottom(bool variableHeight, bool useItemsProvider)
    {
        MountAnchorModeComponent("1", variableHeight, useItemsProvider, delay: useItemsProvider);

        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        ScrollToBottomAndWait(container, js);

        Browser.Exists(By.Id("append-many-items")).Click();
        Browser.Contains("Appended 100 items", () => Browser.Exists(By.Id("status")).Text);
        // Beginning mode: no convergence to chase the new bottom.
        var st2 = (long)js.ExecuteScript("return arguments[0].scrollTop", container);
        var sh2 = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
        var ch2 = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
        var gap = sh2 - st2 - ch2;
        Assert.True(gap > 2000,
            $"Beginning mode: should not converge to bottom after large append. " +
            $"scrollTop: {st2}, scrollHeight: {sh2}, gap: {gap}");
    }

    private void MountWindowScrollAnchorModeComponent(string anchorMode, bool variableHeight = false, bool useItemsProvider = false, bool delay = false)
    {
        if (delay && !useItemsProvider)
        {
            throw new ArgumentException($"{nameof(delay)} only applies to the ItemsProvider path; it has no effect when {nameof(useItemsProvider)} is false.", nameof(delay));
        }

        var configuration = $"{anchorMode}|{variableHeight}|{useItemsProvider}|{delay}";
        Browser.MountTestComponent<VirtualizationAnchorModeWindowScroll>(configuration);
        var root = Browser.Exists(By.Id("virtualize-root"));
        Browser.True(() =>
        {
            _ = GetItemPositionInViewport((IJavaScriptExecutor)Browser, root, ".item[data-index]");
            return true;
        }, TimeSpan.FromSeconds(15), "No rendered item appeared in the viewport");
    }

    private void WindowScrollToBottomAndWait(IJavaScriptExecutor js)
    {
        Browser.True(() =>
        {
            js.ExecuteScript("window.scrollTo(0, document.documentElement.scrollHeight)");
            var scrollY = (long)js.ExecuteScript("return Math.round(window.scrollY)");
            var scrollHeight = (long)js.ExecuteScript("return document.documentElement.scrollHeight");
            var innerHeight = (long)js.ExecuteScript("return window.innerHeight");
            return scrollHeight - scrollY - innerHeight < 2;
        }, TimeSpan.FromSeconds(10));

        Browser.True(() =>
        {
            var found = js.ExecuteScript(@"
                var items = document.querySelectorAll('.item[data-index]');
                for (var i = 0; i < items.length; i++) {
                    var ir = items[i].getBoundingClientRect();
                    if (ir.bottom > 1 && ir.top < window.innerHeight - 1) return true;
                }
                return false;
            ");
            return found is bool visible && visible;
        });
    }

    private void WindowScrollMidListAndWaitForRender(IJavaScriptExecutor js)
    {
        Browser.True(() =>
        {
            js.ExecuteScript("window.scrollTo(0, 5000)");

            var scrollY = (long)js.ExecuteScript("return Math.round(window.scrollY)");
            return scrollY > 4000;
        }, TimeSpan.FromSeconds(5));

        // Wait for Virtualize to render items visible in the viewport.
        Browser.True(() =>
        {
            var found = js.ExecuteScript(@"
                var items = document.querySelectorAll('.item[data-index]');
                for (var i = 0; i < items.length; i++) {
                    var ir = items[i].getBoundingClientRect();
                    if (ir.bottom > 1 && ir.top < window.innerHeight - 1) return true;
                }
                return false;
            ");
            return found is bool visible && visible;
        }, TimeSpan.FromSeconds(10));
    }

    private void AssertWindowScrollViewportStaysStable(
        IJavaScriptExecutor js,
        IWebElement root,
        string indexBefore,
        double topBefore,
        string message,
        double driftTolerance = 5)
    {
        Browser.True(() =>
        {
            try
            {
                var (_, currentTop) = GetItemPositionInViewport(js, root, ".item[data-index]", indexBefore);
                return Math.Abs(currentTop - topBefore) <= driftTolerance;
            }
            catch
            {
                return false;
            }
        }, TimeSpan.FromSeconds(10));

        var (_, topAfter) = GetItemPositionInViewport(js, root, ".item[data-index]", indexBefore);
        Assert.True(Math.Abs(topAfter - topBefore) <= driftTolerance,
            $"{message} (item {indexBefore} moved from {topBefore} to {topAfter})");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnchorMode_WindowScroll_None_PrependAtTop_ViewportStaysStable(bool variableHeight, bool useItemsProvider)
    {
        MountWindowScrollAnchorModeComponent("0", variableHeight, useItemsProvider, delay: useItemsProvider);

        var js = (IJavaScriptExecutor)Browser;
        var root = Browser.Exists(By.Id("virtualize-root"));

        var (indexBefore, topBefore) = GetItemPositionInViewport(js, root, ".item[data-index]");

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);

        // Wait for anchor restore to compensate scrollY.
        Browser.True(() => (long)js.ExecuteScript("return Math.round(window.scrollY)") > 50,
            TimeSpan.FromSeconds(10));

        AssertWindowScrollViewportStaysStable(js, root, indexBefore, topBefore,
            "Window None mode at top: same item should stay at same position after prepend");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnchorMode_WindowScroll_None_LargeAppendAtBottom_DoesNotFollowToBottom(bool variableHeight, bool useItemsProvider)
    {
        MountWindowScrollAnchorModeComponent("0", variableHeight, useItemsProvider, delay: useItemsProvider);

        var js = (IJavaScriptExecutor)Browser;

        WindowScrollToBottomAndWait(js);

        var scrollHeightBefore = (long)js.ExecuteScript("return document.documentElement.scrollHeight");

        Browser.Exists(By.Id("append-many-items")).Click();
        Browser.Contains("Appended 100 items", () => Browser.Exists(By.Id("status")).Text);

        Browser.True(() => (long)js.ExecuteScript("return document.documentElement.scrollHeight") > scrollHeightBefore + 2000,
            TimeSpan.FromSeconds(10),
            "Large append should grow the scrollable height before the viewport position is checked");

        var scrollY = (long)js.ExecuteScript("return Math.round(window.scrollY)");
        var scrollHeight = (long)js.ExecuteScript("return document.documentElement.scrollHeight");
        var innerHeight = (long)js.ExecuteScript("return window.innerHeight");
        var gap = scrollHeight - scrollY - innerHeight;
        Assert.True(gap > 2000,
            $"Window None mode: should not converge to bottom after large append. scrollY: {scrollY}, gap: {gap}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnchorMode_WindowScroll_None_MidList_ViewportStable(bool useItemsProvider)
    {
        MountWindowScrollAnchorModeComponent("0", useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var js = (IJavaScriptExecutor)Browser;
        var root = Browser.Exists(By.Id("virtualize-root"));

        WindowScrollMidListAndWaitForRender(js);

        var (indexBefore, topBefore) = GetItemPositionInViewport(js, root, ".item[data-index]");

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);

        AssertWindowScrollViewportStaysStable(js, root, indexBefore, topBefore,
            "Window None mode mid-list: viewport should stay stable after prepend");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnchorMode_WindowScroll_Start_PrependAtTop_NewItemsVisible(bool variableHeight, bool useItemsProvider)
    {
        MountWindowScrollAnchorModeComponent("1", variableHeight, useItemsProvider, delay: useItemsProvider);

        var js = (IJavaScriptExecutor)Browser;
        var root = Browser.Exists(By.Id("virtualize-root"));

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);

        Browser.True(() =>
        {
            var (idx, _) = GetItemPositionInViewport(js, root, ".item[data-index]");
            return int.TryParse(idx, out var parsed) && parsed < 0;
        }, TimeSpan.FromSeconds(10),
            "Window Beginning mode: prepended items should be visible at top");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnchorMode_WindowScroll_Start_AppendAtBottom_ViewportStable(bool useItemsProvider)
    {
        MountWindowScrollAnchorModeComponent("1", useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var js = (IJavaScriptExecutor)Browser;
        var root = Browser.Exists(By.Id("virtualize-root"));

        WindowScrollToBottomAndWait(js);

        var (indexBefore, topBefore) = GetItemPositionInViewport(js, root, ".item[data-index]");

        Browser.Exists(By.Id("append-items")).Click();
        Browser.Contains("Appended 10 items", () => Browser.Exists(By.Id("status")).Text);

        AssertWindowScrollViewportStaysStable(js, root, indexBefore, topBefore,
            "Window Beginning mode at bottom: viewport should stay stable after append");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnchorMode_WindowScroll_Start_MidList_ViewportStable(bool useItemsProvider)
    {
        MountWindowScrollAnchorModeComponent("1", useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var js = (IJavaScriptExecutor)Browser;
        var root = Browser.Exists(By.Id("virtualize-root"));

        WindowScrollMidListAndWaitForRender(js);

        var (indexBefore, topBefore) = GetItemPositionInViewport(js, root, ".item[data-index]");

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);

        AssertWindowScrollViewportStaysStable(js, root, indexBefore, topBefore,
            "Window Beginning mode mid-list: viewport should stay stable after prepend");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnchorMode_WindowScroll_End_PrependAtTop_ViewportStaysStable(bool variableHeight, bool useItemsProvider)
    {
        MountWindowScrollAnchorModeComponent("2", variableHeight, useItemsProvider, delay: useItemsProvider);

        var js = (IJavaScriptExecutor)Browser;
        var root = Browser.Exists(By.Id("virtualize-root"));

        var (indexBefore, topBefore) = GetItemPositionInViewport(js, root, ".item[data-index]");

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);

        Browser.True(() => (long)js.ExecuteScript("return Math.round(window.scrollY)") > 50,
            TimeSpan.FromSeconds(10));

        AssertWindowScrollViewportStaysStable(js, root, indexBefore, topBefore,
            "Window End mode at top: same item should stay at same position after prepend");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnchorMode_WindowScroll_End_AppendAtBottom_ViewportFollows(bool variableHeight, bool useItemsProvider)
    {
        MountWindowScrollAnchorModeComponent("2", variableHeight, useItemsProvider, delay: useItemsProvider);

        var js = (IJavaScriptExecutor)Browser;

        WindowScrollToBottomAndWait(js);

        Browser.Exists(By.Id("append-items")).Click();
        Browser.Contains("Appended 10 items", () => Browser.Exists(By.Id("status")).Text);

        Browser.True(() =>
        {
            var scrollY = (long)js.ExecuteScript("return Math.round(window.scrollY)");
            var scrollHeight = (long)js.ExecuteScript("return document.documentElement.scrollHeight");
            var innerHeight = (long)js.ExecuteScript("return window.innerHeight");
            return scrollHeight - scrollY - innerHeight < 2;
        }, TimeSpan.FromSeconds(10),
            "Window End mode: viewport should follow new content to the bottom after append");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnchorMode_WindowScroll_End_MidList_ViewportStable(bool useItemsProvider)
    {
        MountWindowScrollAnchorModeComponent("2", useItemsProvider: useItemsProvider, delay: useItemsProvider);

        var js = (IJavaScriptExecutor)Browser;
        var root = Browser.Exists(By.Id("virtualize-root"));

        WindowScrollMidListAndWaitForRender(js);

        var (indexBefore, topBefore) = GetItemPositionInViewport(js, root, ".item[data-index]");

        Browser.Exists(By.Id("prepend-items")).Click();
        Browser.Contains("Prepended 10 items", () => Browser.Exists(By.Id("status")).Text);

        AssertWindowScrollViewportStaysStable(js, root, indexBefore, topBefore,
            "Window End mode mid-list: viewport should stay stable after prepend");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("2")]
    public void AnchorMode_WindowScroll_EndKeyJumpsToBottom(string anchorMode)
    {
        MountWindowScrollAnchorModeComponent(anchorMode);

        var js = (IJavaScriptExecutor)Browser;

        // Press End via keyboard — window scroll uses document keydown
        var body = Browser.Exists(By.TagName("body"));
        body.SendKeys(Keys.End);

        Browser.True(() =>
        {
            var scrollY = (long)js.ExecuteScript("return Math.round(window.scrollY)");
            var scrollHeight = (long)js.ExecuteScript("return document.documentElement.scrollHeight");
            var innerHeight = (long)js.ExecuteScript("return window.innerHeight");
            return scrollHeight - scrollY - innerHeight < 2;
        }, TimeSpan.FromSeconds(10),
            $"Window AnchorMode {anchorMode}: End key should jump to the bottom");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("2")]
    public void AnchorMode_WindowScroll_HomeKeyJumpsToTop(string anchorMode)
    {
        MountWindowScrollAnchorModeComponent(anchorMode);

        var js = (IJavaScriptExecutor)Browser;

        // Scroll to mid-list first.
        WindowScrollMidListAndWaitForRender(js);

        var body = Browser.Exists(By.TagName("body"));
        body.SendKeys(Keys.Home);

        Browser.True(() =>
        {
            var scrollY = (long)js.ExecuteScript("return Math.round(window.scrollY)");
            return scrollY < 2;
        }, TimeSpan.FromSeconds(10),
            $"Window AnchorMode {anchorMode}: Home key should jump to the top");
    }

    [Theory]
    [InlineData("0", "End")]
    [InlineData("1", "End")]
    public void AnchorMode_WindowScroll_JumpKeyInInputDoesNotJump(string anchorMode, string key)
    {
        MountWindowScrollAnchorModeComponent(anchorMode);

        var js = (IJavaScriptExecutor)Browser;

        WindowScrollMidListAndWaitForRender(js);

        var input = Browser.Exists(By.Id("scroll-target-text"));
        input.Click();
        var expectedPosition = key == "End" ? 6L : 0L;
        js.ExecuteScript("arguments[0].setSelectionRange(arguments[1], arguments[1]);", input, 6L - expectedPosition);
        var scrollYBefore = (long)js.ExecuteScript("return Math.round(window.scrollY)");
        input.SendKeys(key == "End" ? Keys.End : Keys.Home);
        Assert.Equal(expectedPosition, (long)js.ExecuteScript("return arguments[0].selectionStart;", input));
        Assert.Equal(expectedPosition, (long)js.ExecuteScript("return arguments[0].selectionEnd;", input));

        // Give an incorrectly started convergence time to move the viewport.
        try
        {
            new WebDriverWait(Browser, TimeSpan.FromSeconds(2)).Until(_ =>
            {
                var scrollY = (long)js.ExecuteScript("return Math.round(window.scrollY)");
                return Math.Abs(scrollY - scrollYBefore) > 2;
            });

            Assert.Fail($"Window AnchorMode {anchorMode}: {key} in a text input should not move the list");
        }
        catch (WebDriverTimeoutException)
        {
            // Expected: the list stays where it was.
        }

        var scrollYAfter = (long)js.ExecuteScript("return Math.round(window.scrollY)");
        Assert.True(Math.Abs(scrollYAfter - scrollYBefore) <= 2,
            $"Window AnchorMode {anchorMode}: {key} in a text input should not move the list (moved {scrollYAfter - scrollYBefore}px)");
    }

    private static (string index, double relTop, long scrollTop) GetItemPositionInContainer(
        IJavaScriptExecutor js, IWebElement container, string itemSelector, string dataIndex = null)
    {
        var result = js.ExecuteScript(@"
            var container = arguments[0];
            var selector = arguments[1];
            var targetIndex = arguments[2];
            var containerRect = container.getBoundingClientRect();
            var items = container.querySelectorAll(selector);
            for (var i = 0; i < items.length; i++) {
                var item = items[i];
                var itemRect = item.getBoundingClientRect();
                if (targetIndex != null) {
                    if (item.getAttribute('data-index') === targetIndex) {
                        return { index: targetIndex, relTop: itemRect.top - containerRect.top, scrollTop: container.scrollTop };
                    }
                } else if (itemRect.bottom > containerRect.top + 1 && itemRect.top < containerRect.bottom - 1) {
                    return { index: item.getAttribute('data-index'), relTop: itemRect.top - containerRect.top, scrollTop: container.scrollTop };
                }
            }
            return null;
        ", container, itemSelector, dataIndex) as Dictionary<string, object>;

        Assert.NotNull(result);
        return (
            result["index"].ToString(),
            Convert.ToDouble(result["relTop"], CultureInfo.InvariantCulture),
            Convert.ToInt64(result["scrollTop"], CultureInfo.InvariantCulture));
    }

    private void AssertViewportStaysStable(
        IJavaScriptExecutor js,
        By containerSelector,
        string itemSelector,
        string indexBefore,
        double relTopBefore,
        string message,
        double driftTolerance = 0,
        bool compareWholePixels = false)
    {
        (string index, double relTop, long scrollTop) lastPos = default;

        var container = Browser.Exists(containerSelector);
        lastPos = GetItemPositionInContainer(js, container, itemSelector);

        var indexMatch = lastPos.index == indexBefore;
        var drift = compareWholePixels
            ? Math.Abs((int)Math.Round(lastPos.relTop) - (int)Math.Round(relTopBefore))
            : Math.Abs(lastPos.relTop - relTopBefore);

        Assert.True(indexMatch && drift <= driftTolerance,
            $"{message} (index before: {indexBefore}, after: {lastPos.index}, relTop before: {relTopBefore}, after: {lastPos.relTop}, scrollTop: {lastPos.scrollTop}, tolerance: {driftTolerance})");
    }

    private static void InstallEndAnchorCorrectionProbe(IJavaScriptExecutor js)
    {
        // WebDriver polling cannot observe both scrollTop assignments within one synchronous refresh.
        js.ExecuteScript(
            """
            const descriptor = Object.getOwnPropertyDescriptor(Element.prototype, 'scrollTop');
            const probe = {
                reachedBottom: false,
                rollbacks: [],
                restore() {
                    Object.defineProperty(Element.prototype, 'scrollTop', descriptor);
                    delete window.__endAnchorCorrectionProbe;
                }
            };
            window.__endAnchorCorrectionProbe = probe;
            Object.defineProperty(Element.prototype, 'scrollTop', {
                configurable: true,
                get() {
                    return descriptor.get.call(this);
                },
                set(value) {
                    const before = descriptor.get.call(this);
                    descriptor.set.call(this, value);
                    if (this.id !== 'scroll-container') {
                        return;
                    }
                    const after = descriptor.get.call(this);
                    const gap = this.scrollHeight - this.clientHeight - after;
                    if (probe.reachedBottom && before - after > 1) {
                        probe.rollbacks.push({ from: before, to: after, gap });
                    }
                    if (this.scrollHeight > this.clientHeight && Math.abs(gap) < 2) {
                        probe.reachedBottom = true;
                    }
                }
            });
            """);
    }

    private static void AssertNoEndAnchorRollback(IJavaScriptExecutor js, string scenario)
    {
        var rollbackCount = Convert.ToInt64(js.ExecuteScript(
            "return window.__endAnchorCorrectionProbe.rollbacks.length;"), CultureInfo.InvariantCulture);
        var rollbacks = js.ExecuteScript("return JSON.stringify(window.__endAnchorCorrectionProbe.rollbacks);");
        Assert.True(rollbackCount == 0,
            $"End following must not undo a bottom pin after {scenario}. Recorded viewport rollbacks: {rollbacks}");
    }

    /// <summary>
    /// Waits for the Virtualize render cycle to settle by checking that the rendered
    /// item count, scroll position, and first visible item identity stabilize.
    /// Use after actions that trigger async rendering (prepend/append with ItemsProvider on Server)
    /// to ensure anchor restore has completed before making single-shot assertions.
    /// Pass <paramref name="itemSelector"/> for containers whose rows are not <c>.item[data-index]</c>.
    /// Pass <paramref name="useWindowAsViewport"/> when the document is the scroll container.
    /// </summary>
    private void WaitForRenderToSettle(
        IWebElement itemRoot,
        IJavaScriptExecutor js,
        string itemSelector = ".item[data-index]",
        bool trackScrollHeight = false,
        bool useWindowAsViewport = false)
    {
        long lastScrollPosition = -1;
        long lastScrollHeight = -1;
        int lastItemCount = -1;
        string lastFirstIndex = "";
        int stableCount = 0;

        Browser.True(() =>
        {
            var result = js.ExecuteScript(@"
                var root = arguments[0];
                var selector = arguments[1];
                var useWindowAsViewport = arguments[2];
                var items = root.querySelectorAll(selector);
                var rootRect = root.getBoundingClientRect();
                var viewportTop = useWindowAsViewport ? 1 : rootRect.top + 2;
                var viewportBottom = useWindowAsViewport ? window.innerHeight - 1 : rootRect.bottom - 2;
                var firstIdx = '';
                for (var i = 0; i < items.length; i++) {
                    var r = items[i].getBoundingClientRect();
                    if (r.bottom > viewportTop && r.top < viewportBottom) {
                        firstIdx = items[i].getAttribute('data-index') || items[i].textContent;
                        break;
                    }
                }
                var scrollPosition = useWindowAsViewport ? window.scrollY : root.scrollTop;
                var scrollHeight = useWindowAsViewport ? document.documentElement.scrollHeight : root.scrollHeight;
                return {
                    scrollPosition: Math.round(scrollPosition),
                    scrollHeight: scrollHeight,
                    itemCount: items.length,
                    firstIndex: firstIdx
                };
            ", itemRoot, itemSelector, useWindowAsViewport) as Dictionary<string, object>;

            var scrollPosition = Convert.ToInt64(result["scrollPosition"], CultureInfo.InvariantCulture);
            var scrollHeight = Convert.ToInt64(result["scrollHeight"], CultureInfo.InvariantCulture);
            var itemCount = Convert.ToInt32(result["itemCount"], CultureInfo.InvariantCulture);
            var firstIndex = result["firstIndex"]?.ToString() ?? "";

            if (string.IsNullOrEmpty(firstIndex))
            {
                // A blank viewport (only spacers visible) is a transient state while the
                // anchor restore is in flight, not a settled render. Keep waiting for an
                // item to reappear rather than reporting this moment as stable.
                stableCount = 0;
            }
            else if (scrollPosition == lastScrollPosition
                && (!trackScrollHeight || scrollHeight == lastScrollHeight)
                && itemCount == lastItemCount
                && firstIndex == lastFirstIndex)
            {
                stableCount++;
            }
            else
            {
                stableCount = 0;
            }

            lastScrollPosition = scrollPosition;
            lastScrollHeight = scrollHeight;
            lastItemCount = itemCount;
            lastFirstIndex = firstIndex;

            // Require 3 consecutive stable reads to account for async provider delays.
            return stableCount >= 3;
        }, TimeSpan.FromSeconds(15), "Render cycle did not settle in time");
    }

    private static (string index, double top) GetItemPositionInViewport(
        IJavaScriptExecutor js, IWebElement root, string itemSelector, string dataIndex = null)
    {
        var result = js.ExecuteScript(@"
            var root = arguments[0];
            var selector = arguments[1];
            var targetIndex = arguments[2];
            var items = root.querySelectorAll(selector);
            for (var i = 0; i < items.length; i++) {
                var item = items[i];
                var itemRect = item.getBoundingClientRect();
                if (targetIndex != null) {
                    if (item.getAttribute('data-index') === targetIndex) {
                        return { index: targetIndex, top: itemRect.top };
                    }
                } else if (itemRect.bottom > 1 && itemRect.top < window.innerHeight - 1) {
                    return { index: item.getAttribute('data-index'), top: itemRect.top };
                }
            }
            return null;
        ", root, itemSelector, dataIndex) as Dictionary<string, object>;

        Assert.NotNull(result);
        return (
            result["index"].ToString(),
            Convert.ToDouble(result["top"], CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Scrolls through all items detecting visual flashing (backward index jumps).
    /// Scrolls in 100px increments up to 300 iterations, tracking the top visible item index.
    /// Returns success=true if no flashing detected, with maxIndexSeen.
    /// </summary>
    private Dictionary<string, object> ExecuteDetectFlashingScript(string containerId, string itemSelector)
    {
        var itemIdPrefix = itemSelector.TrimStart('.') + "-";
        var script = $@"
            var done = arguments[0];
            (async () => {{
                const SCROLL_INCREMENT = 100;
                const MAX_ITERATIONS = 300;
                const VISIBILITY_TOLERANCE = 2;
                const container = document.querySelector('#{containerId}');

                if (!container) {{
                    done({{ success: false, error: 'Container not found' }});
                    return;
                }}

                const getTopVisibleItemIndex = () => {{
                    const items = container.querySelectorAll('{itemSelector}');
                    if (items.length === 0) return null;
                    const containerRect = container.getBoundingClientRect();
                    for (const item of items) {{
                        const itemRect = item.getBoundingClientRect();
                        if (itemRect.bottom > containerRect.top + VISIBILITY_TOLERANCE &&
                            itemRect.top < containerRect.bottom - VISIBILITY_TOLERANCE) {{
                            const match = item.id.match(/{itemIdPrefix}(\d+)/);
                            return match ? parseInt(match[1], 10) : null;
                        }}
                    }}
                    return null;
                }};

                const getMaxIndex = () => {{
                    const items = container.querySelectorAll('{itemSelector}');
                    let maxIdx = -1;
                    for (const item of items) {{
                        const match = item.id.match(/{itemIdPrefix}(\d+)/);
                        if (match) maxIdx = Math.max(maxIdx, parseInt(match[1], 10));
                    }}
                    return maxIdx;
                }};

                const getMinIndex = () => {{
                    const items = container.querySelectorAll('{itemSelector}');
                    let minIdx = Infinity;
                    for (const item of items) {{
                        const match = item.id.match(/{itemIdPrefix}(\d+)/);
                        if (match) minIdx = Math.min(minIdx, parseInt(match[1], 10));
                    }}
                    return minIdx === Infinity ? -1 : minIdx;
                }};

                const waitForSettledFrame = () => {{
                    return new Promise(resolve => {{
                        requestAnimationFrame(() => {{
                            const target = container.querySelector('{itemSelector}') || container;
                            const io = new IntersectionObserver(() => {{
                                io.disconnect();
                                resolve();
                            }}, {{ root: container, threshold: [0, 1] }});
                            io.observe(target);
                        }});
                    }});
                }};

                const getSnapshot = () => {{
                    const spacerBefore = container.querySelector('[aria-hidden=""true""]:first-child');
                    const spacerAfter = container.querySelector('[aria-hidden=""true""]:last-child');
                    return {{
                        st: container.scrollTop,
                        sh: container.scrollHeight,
                        min: getMinIndex(),
                        max: getMaxIndex(),
                        cnt: container.querySelectorAll('{itemSelector}').length,
                        sbH: spacerBefore ? spacerBefore.style.height : '?',
                        saH: spacerAfter ? spacerAfter.style.height : '?',
                    }};
                }};

                let previousTopItemIndex = null;
                let maxIndexSeen = -1;
                const history = [];
                const HISTORY_SIZE = 10;

                for (let iteration = 0; iteration < MAX_ITERATIONS; iteration++) {{
                    const beforeScroll = getSnapshot();
                    beforeScroll.phase = 'pre';
                    beforeScroll.iter = iteration;

                    const previousScrollTop = container.scrollTop;
                    container.scrollTop += SCROLL_INCREMENT;

                    if (container.scrollTop === previousScrollTop) {{
                        break;
                    }}

                    const afterAssign = {{ st: container.scrollTop, phase: 'post-assign', iter: iteration }};

                    await waitForSettledFrame();

                    const afterSettle = getSnapshot();
                    afterSettle.phase = 'settled';
                    afterSettle.iter = iteration;

                    const currentTopItemIndex = getTopVisibleItemIndex();
                    afterSettle.topIdx = currentTopItemIndex;

                    history.push({{ beforeScroll, afterAssign, afterSettle }});
                    if (history.length > HISTORY_SIZE) history.shift();

                    if (previousTopItemIndex !== null && currentTopItemIndex !== null && currentTopItemIndex < previousTopItemIndex) {{
                        const histStr = history.map(h => {{
                            const b = h.beforeScroll;
                            const a = h.afterSettle;
                            return `i${{b.iter}}:[st:${{b.st}}->${{h.afterAssign.st}}->${{a.st}}, items:${{b.min}}..${{b.max}}(${{b.cnt}})->${{a.min}}..${{a.max}}(${{a.cnt}}), sb:${{b.sbH}}->${{a.sbH}}, sa:${{b.saH}}->${{a.saH}}, top:${{a.topIdx}}]`;
                        }}).join(' | ');

                        const scale = container.offsetHeight === 0 ? 1 :
                            Math.round(container.getBoundingClientRect().height / container.offsetHeight * 1000) / 1000;

                        done({{
                            success: false,
                            error: `Flashing at iter ${{iteration}}: ${{previousTopItemIndex}}->${{currentTopItemIndex}}. scale=${{scale}}, offsetH=${{container.offsetHeight}}. HISTORY: ${{histStr}}`
                        }});
                        return;
                    }}

                    if (currentTopItemIndex !== null) {{
                        previousTopItemIndex = currentTopItemIndex;
                    }}
                    maxIndexSeen = Math.max(maxIndexSeen, getMaxIndex());
                }}

                done({{ success: true, maxIndexSeen }});
            }})();";

        return (Dictionary<string, object>)((IJavaScriptExecutor)Browser).ExecuteAsyncScript(script);
    }

    /// <summary>
    /// Performs 20 rapid scroll reversals (+300px then -150px with 30ms delays)
    /// to verify rendering stability under rapid direction changes.
    /// Returns the item count and final scroll position.
    /// </summary>
    private Dictionary<string, object> ExecuteRapidScrollReversalScript(string containerId, string itemSelector)
    {
        var script = $@"
            var done = arguments[0];
            (async () => {{
                const container = document.getElementById('{containerId}');
                const wait = ms => new Promise(r => setTimeout(r, ms));

                for (let i = 0; i < 20; i++) {{
                    container.scrollTop += 300;
                    await wait(30);
                    container.scrollTop -= 150;
                    await wait(30);
                }}
                await wait(200);

                const items = container.querySelectorAll('{itemSelector}');
                done({{ itemCount: items.length, scrollTop: container.scrollTop }});
            }})();";

        return (Dictionary<string, object>)((IJavaScriptExecutor)Browser).ExecuteAsyncScript(script);
    }

    /// <summary>
    /// Monitors scroll events during 50 incremental scrolls (40px each, 50ms apart).
    /// Detects backward scroll jumps exceeding 5px threshold.
    /// Returns event counts and stability metrics.
    /// </summary>
    private Dictionary<string, object> ExecuteScrollStabilityScript(string containerId, string itemSelector)
    {
        var script = $@"
            var done = arguments[0];
            (async () => {{
                const container = document.getElementById('{containerId}');
                const scrollLog = [];
                const wait = ms => new Promise(r => setTimeout(r, ms));

                const scrollHandler = () => {{
                    scrollLog.push({{
                        t: performance.now(),
                        st: container.scrollTop,
                        items: container.querySelectorAll('{itemSelector}').length
                    }});
                }};
                container.addEventListener('scroll', scrollHandler);

                for (let i = 0; i < 50; i++) {{
                    container.scrollTop += 40;
                    await wait(50);
                }}

                container.removeEventListener('scroll', scrollHandler);
                await wait(200);

                let backwardJumps = 0;
                let maxBackwardJump = 0;
                for (let i = 1; i < scrollLog.length; i++) {{
                    const delta = scrollLog[i].st - scrollLog[i-1].st;
                    if (delta < -5) {{
                        backwardJumps++;
                        maxBackwardJump = Math.max(maxBackwardJump, Math.abs(delta));
                    }}
                }}

                done({{
                    totalEvents: scrollLog.length,
                    backwardJumps: backwardJumps,
                    maxBackwardJump: maxBackwardJump,
                    finalScrollTop: container.scrollTop,
                    finalItemCount: container.querySelectorAll('{itemSelector}').length
                }});
            }})();";

        return (Dictionary<string, object>)((IJavaScriptExecutor)Browser).ExecuteAsyncScript(script);
    }

    /// <summary>
    /// Performs incremental viewport-level scrolls (window.scrollBy) on a table element,
    /// using MutationObserver + requestAnimationFrame to deterministically wait for each
    /// render cycle to settle. Measures per-step scroll jumps to detect CSS Scroll Anchoring
    /// miscalculations on &lt;tr&gt; elements.
    /// Returns startY, endY, totalDelta, expected, maxJump, and comma-separated jumps.
    /// </summary>
    private const string ScrollJumpDetectionHelpersJs = @"
                // Event-driven wait: watches for DOM mutations from C# re-renders,
                // then waits 3 animation frames with no new mutations (layout settled).
                // Falls back after 30 frames if no mutations occur.
                const waitForRenderSettle = (observed) => new Promise(resolve => {
                    let mutationSeen = false;
                    let framesSinceLastMutation = 0;
                    let totalFrames = 0;

                    const mo = new MutationObserver(() => {
                        mutationSeen = true;
                        framesSinceLastMutation = 0;
                    });
                    mo.observe(observed, { childList: true, subtree: true, attributes: true });

                    const checkSettle = () => {
                        totalFrames++;
                        framesSinceLastMutation++;
                        if ((mutationSeen && framesSinceLastMutation >= 3) || totalFrames >= 30) {
                            mo.disconnect();
                            resolve();
                        } else {
                            requestAnimationFrame(checkSettle);
                        }
                    };
                    requestAnimationFrame(checkSettle);
                });

                const runScrollPass = async (observed, readPos, doScroll, count) => {
                    const jumps = [];
                    let maxJump = 0;
                    for (let i = 0; i < count; i++) {
                        const before = readPos();
                        doScroll();
                        await waitForRenderSettle(observed);
                        const after = readPos();
                        const jump = after - before;
                        jumps.push(jump);
                        if (Math.abs(jump) > Math.abs(maxJump)) maxJump = jump;
                    }
                    return { jumps, maxJump };
                };
";

    private Dictionary<string, object> ExecuteViewportScrollJumpDetectionScript(
        string tableId, int scrollCount = 15, int scrollDelta = 300)
    {
        var script = $@"
            var done = arguments[0];
            (async () => {{
                const tbody = document.querySelector('#{tableId} > tbody');
                {ScrollJumpDetectionHelpersJs}
                const scrollCount = {scrollCount};
                const scrollDelta = {scrollDelta};
                const startY = Math.round(window.scrollY);
                const pass = await runScrollPass(
                    tbody,
                    () => Math.round(window.scrollY),
                    () => window.scrollBy(0, scrollDelta),
                    scrollCount);

                done({{
                    startY: startY,
                    endY: Math.round(window.scrollY),
                    totalDelta: Math.round(window.scrollY) - startY,
                    expected: scrollCount * scrollDelta,
                    maxJump: pass.maxJump,
                    jumps: pass.jumps.join(',')
                }});
            }})();";

        return (Dictionary<string, object>)((IJavaScriptExecutor)Browser).ExecuteAsyncScript(script);
    }

    private Dictionary<string, object> ExecuteContainerScrollJumpDetectionScript(
        string containerId, int scrollCount = 40, int scrollDelta = 100)
    {
        var script = $@"
            var done = arguments[0];
            (async () => {{
                const container = document.getElementById('{containerId}');
                {ScrollJumpDetectionHelpersJs}
                const scrollCount = {scrollCount};
                const scrollDelta = {scrollDelta};
                const readPos = () => Math.round(container.scrollTop);
                const down = await runScrollPass(container, readPos, () => {{ container.scrollTop = readPos() + scrollDelta; }}, scrollCount);
                const up = await runScrollPass(container, readPos, () => {{ container.scrollTop = readPos() - scrollDelta; }}, scrollCount);

                done({{
                    scrollDelta: scrollDelta,
                    maxJump: Math.max(Math.abs(down.maxJump), Math.abs(up.maxJump)),
                    downJumps: down.jumps.join(','),
                    upJumps: up.jumps.join(',')
                }});
            }})();";

        return (Dictionary<string, object>)((IJavaScriptExecutor)Browser).ExecuteAsyncScript(script);
    }

    private Dictionary<string, object> ExecuteRapidUpwardScrollWithConcurrentAppends(
        IWebElement container,
        IJavaScriptExecutor js)
    {
        const int scrollCount = 8;
        const int scrollDelta = 500;

        js.ExecuteScript(@"
            const container = arguments[0];
            window.__tableScrollSamples = [];
            window.__tableScrollSample = () => {
                window.__tableScrollSamples.push({
                    scrollTop: container.scrollTop,
                    scrollHeight: container.scrollHeight,
                    placeholders: container.querySelectorAll('.table-scroll-placeholder').length
                });
                window.__tableScrollAnimationFrame = requestAnimationFrame(window.__tableScrollSample);
            };
            window.__tableScrollAnimationFrame = requestAnimationFrame(window.__tableScrollSample);
        ", container);

        js.ExecuteScript(@"
            const appendButton = document.getElementById('table-scroll-append');
            [300, 900, 1500].forEach(delay => setTimeout(() => appendButton.click(), delay));
        ");

        var scrollOrigin = new WheelInputDevice.ScrollOrigin { Element = container };
        var scrollActions = new Actions(Browser);
        for (var i = 0; i < scrollCount; i++)
        {
            scrollActions
                .ScrollFromOrigin(scrollOrigin, 0, -scrollDelta)
                .Pause(TimeSpan.FromMilliseconds(20));
        }
        scrollActions.Perform();

        Browser.Contains("Appended item 502", () => Browser.Exists(By.Id("table-scroll-status")).Text);
        WaitForRenderToSettle(container, js, ".table-scroll-item", trackScrollHeight: true);

        return (Dictionary<string, object>)js.ExecuteScript(@"
            cancelAnimationFrame(window.__tableScrollAnimationFrame);

            const samples = window.__tableScrollSamples;
            let backwardJumps = 0;
            let maxBackwardJump = 0;
            let minScrollHeight = samples.length > 0 ? samples[0].scrollHeight : 0;
            let placeholderFrames = 0;
            const backwardJumpSamples = [];

            for (let i = 0; i < samples.length; i++) {
                minScrollHeight = Math.min(minScrollHeight, samples[i].scrollHeight);
                if (samples[i].placeholders > 0) {
                    placeholderFrames++;
                }

                if (i === 0) {
                    continue;
                }

                const delta = samples[i].scrollTop - samples[i - 1].scrollTop;
                if (delta > 5) {
                    backwardJumps++;
                    maxBackwardJump = Math.max(maxBackwardJump, delta);
                    if (backwardJumpSamples.length < 20) {
                        backwardJumpSamples.push(delta);
                    }
                }
            }

            return {
                backwardJumps,
                maxBackwardJump,
                minScrollHeight,
                placeholderFrames,
                sampleCount: samples.length,
                backwardJumpSamples: backwardJumpSamples.join(',')
            };
        ");
    }

    private Dictionary<string, object> ExecuteContinuousTailAppendProbe(
        IWebElement container,
        IJavaScriptExecutor js)
    {
        return (Dictionary<string, object>)js.ExecuteAsyncScript(@"
            const done = arguments[arguments.length - 1];
            const container = arguments[0];
            const appendButton = document.getElementById('table-scroll-append');
            const samples = [];
            let animationFrame;
            const sample = () => {
                const viewport = container.getBoundingClientRect();
                const visibleIndices = Array.from(container.querySelectorAll('.table-scroll-item td[data-index]'))
                    .filter(cell => {
                        const rect = cell.parentElement.getBoundingClientRect();
                        return rect.bottom > viewport.top && rect.top < viewport.bottom;
                    })
                    .map(cell => Number(cell.dataset.index));
                const totalItems = Number(document.getElementById('table-scroll-total-items').textContent.match(/\d+/)[0]);
                samples.push({
                    totalItems,
                    firstVisibleIndex: visibleIndices.length > 0 ? Math.min(...visibleIndices) : -1,
                    lastVisibleIndex: visibleIndices.length > 0 ? Math.max(...visibleIndices) : -1,
                    bottomGap: Math.round(container.scrollHeight - container.scrollTop - container.clientHeight)
                });
                animationFrame = requestAnimationFrame(sample);
            };
            animationFrame = requestAnimationFrame(sample);
            let scheduledUpdates = 0;
            const appendTimer = setInterval(() => {
                appendButton.click();
                if (++scheduledUpdates === 10) {
                    clearInterval(appendTimer);
                }
            }, 600);

            const finish = () => {
                clearInterval(appendTimer);
                cancelAnimationFrame(animationFrame);

                let firstVisibleBackwardJumps = 0;
                let lastVisibleBackwardJumps = 0;
                let maximumLastVisibleAdvance = 0;
                const activeSamples = samples.filter(sample => sample.totalItems > 500);
                for (let i = 1; i < activeSamples.length; i++) {
                    if (activeSamples[i].firstVisibleIndex < activeSamples[i - 1].firstVisibleIndex) {
                        firstVisibleBackwardJumps++;
                    }
                    if (activeSamples[i].lastVisibleIndex < activeSamples[i - 1].lastVisibleIndex) {
                        lastVisibleBackwardJumps++;
                    }
                    maximumLastVisibleAdvance = Math.max(
                        maximumLastVisibleAdvance,
                        activeSamples[i].lastVisibleIndex - activeSamples[i - 1].lastVisibleIndex);
                }

                const finalSample = samples[samples.length - 1];
                done({
                    totalItems: finalSample.totalItems,
                    lastVisibleIndex: finalSample.lastVisibleIndex,
                    bottomGap: finalSample.bottomGap,
                    firstVisibleBackwardJumps,
                    lastVisibleBackwardJumps,
                    maximumLastVisibleAdvance
                });
            };

            const completionTimer = setInterval(() => {
                const completedUpdates = Number(document.getElementById('table-scroll-completed-updates').textContent.match(/\d+/)[0]);
                if (completedUpdates >= 10) {
                    clearInterval(completionTimer);
                    requestAnimationFrame(() => requestAnimationFrame(finish));
                }
            }, 50);
        ", container);
    }

    private void EnableTableStartAnchor()
    {
        Browser.Exists(By.Id("table-scroll-use-start")).Click();
        Browser.Equal("Start", () => Browser.Exists(By.Id("table-scroll-anchor-mode")).Text);

        var container = Browser.Exists(By.Id("table-scroll-container"));
        var js = (IJavaScriptExecutor)Browser;
        Browser.True(() =>
        {
            ScrollContainer(js, container, 0);
            var firstItem = container.FindElements(By.CssSelector(".table-scroll-item td[data-index='0']")).FirstOrDefault();
            return firstItem is not null && GetScrollTop(js, container) <= 1;
        });
        WaitForRenderToSettle(container, js, ".table-scroll-item", trackScrollHeight: true);
    }

    private Dictionary<string, object> ExecuteContinuousHeadPrependProbe(
        IWebElement container,
        IJavaScriptExecutor js)
    {
        return (Dictionary<string, object>)js.ExecuteAsyncScript(@"
            const done = arguments[arguments.length - 1];
            const container = arguments[0];
            const prependButton = document.getElementById('table-scroll-prepend');
            const samples = [];
            let animationFrame;
            const sample = () => {
                const viewport = container.getBoundingClientRect();
                const visibleIndices = Array.from(container.querySelectorAll('.table-scroll-item td[data-index]'))
                    .filter(cell => {
                        const rect = cell.parentElement.getBoundingClientRect();
                        return rect.bottom > viewport.top && rect.top < viewport.bottom;
                    })
                    .map(cell => Number(cell.dataset.index));
                const totalItems = Number(document.getElementById('table-scroll-total-items').textContent.match(/\d+/)[0]);
                samples.push({
                    totalItems,
                    firstVisibleIndex: visibleIndices.length > 0 ? Math.min(...visibleIndices) : -1,
                    lastVisibleIndex: visibleIndices.length > 0 ? Math.max(...visibleIndices) : -1,
                    topGap: Math.round(container.scrollTop)
                });
                animationFrame = requestAnimationFrame(sample);
            };
            animationFrame = requestAnimationFrame(sample);
            let scheduledUpdates = 0;
            const prependTimer = setInterval(() => {
                prependButton.click();
                if (++scheduledUpdates === 10) {
                    clearInterval(prependTimer);
                }
            }, 600);

            const finish = () => {
                clearInterval(prependTimer);
                cancelAnimationFrame(animationFrame);

                let firstVisibleBackwardJumps = 0;
                let lastVisibleBackwardJumps = 0;
                let maximumFirstVisibleAdvance = 0;
                const activeSamples = samples.filter(sample => sample.totalItems > 500);
                for (let i = 1; i < activeSamples.length; i++) {
                    if (activeSamples[i].firstVisibleIndex > activeSamples[i - 1].firstVisibleIndex) {
                        firstVisibleBackwardJumps++;
                    }
                    if (activeSamples[i].lastVisibleIndex > activeSamples[i - 1].lastVisibleIndex) {
                        lastVisibleBackwardJumps++;
                    }
                    maximumFirstVisibleAdvance = Math.max(
                        maximumFirstVisibleAdvance,
                        activeSamples[i - 1].firstVisibleIndex - activeSamples[i].firstVisibleIndex);
                }

                const finalSample = samples[samples.length - 1];
                done({
                    totalItems: finalSample.totalItems,
                    firstVisibleIndex: finalSample.firstVisibleIndex,
                    topGap: finalSample.topGap,
                    firstVisibleBackwardJumps,
                    lastVisibleBackwardJumps,
                    maximumFirstVisibleAdvance
                });
            };

            const completionTimer = setInterval(() => {
                const completedUpdates = Number(document.getElementById('table-scroll-completed-updates').textContent.match(/\d+/)[0]);
                if (completedUpdates >= 10) {
                    clearInterval(completionTimer);
                    requestAnimationFrame(() => requestAnimationFrame(finish));
                }
            }, 50);
        ", container);
    }

    private Dictionary<string, object> ExecuteContinuousPrependAnchorStabilityProbe(
        IWebElement container,
        IJavaScriptExecutor js,
        string anchorIndex,
        double anchorOffset)
    {
        return (Dictionary<string, object>)js.ExecuteAsyncScript(@"
            const done = arguments[arguments.length - 1];
            const container = arguments[0];
            const anchorIndex = arguments[1];
            const expectedOffset = arguments[2];
            const prependButton = document.getElementById('table-scroll-prepend');
            let missingAnchorFrames = 0;
            let maximumAnchorDrift = 0;
            let animationFrame;
            const sample = () => {
                const anchor = container.querySelector(`.table-scroll-item td[data-index=""${anchorIndex}""]`);
                if (!anchor) {
                    missingAnchorFrames++;
                } else {
                    const offset = anchor.parentElement.getBoundingClientRect().top - container.getBoundingClientRect().top;
                    maximumAnchorDrift = Math.max(maximumAnchorDrift, Math.abs(offset - expectedOffset));
                }
                animationFrame = requestAnimationFrame(sample);
            };
            animationFrame = requestAnimationFrame(sample);
            let scheduledUpdates = 0;
            const prependTimer = setInterval(() => {
                prependButton.click();
                if (++scheduledUpdates === 10) {
                    clearInterval(prependTimer);
                }
            }, 600);

            const finish = () => {
                clearInterval(prependTimer);
                cancelAnimationFrame(animationFrame);
                const totalItems = Number(document.getElementById('table-scroll-total-items').textContent.match(/\d+/)[0]);
                done({ totalItems, missingAnchorFrames, maximumAnchorDrift });
            };

            const completionTimer = setInterval(() => {
                const completedUpdates = Number(document.getElementById('table-scroll-completed-updates').textContent.match(/\d+/)[0]);
                if (completedUpdates >= 10) {
                    clearInterval(completionTimer);
                    requestAnimationFrame(() => requestAnimationFrame(finish));
                }
            }, 50);
        ", container, anchorIndex, anchorOffset);
    }

    private void MountAnchorModeForScrollToItem(bool useProvider, bool variableHeight = false, bool delay = false, bool largeOverscan = false)
    {
        Browser.MountTestComponent<VirtualizationAnchorMode>();
        var container = Browser.Exists(By.Id("scroll-container"));
        Browser.Exists(By.Id("list-not-loaded"));

        if (largeOverscan)
        {
            Browser.Exists(By.Id("set-large-overscan")).Click();
        }

        if (useProvider)
        {
            Browser.Exists(By.Id("toggle-provider")).Click();
            Browser.Contains("Switched to ItemsProvider", () => Browser.Exists(By.Id("status")).Text);
        }

        if (variableHeight)
        {
            Browser.Exists(By.Id("toggle-height")).Click();
            Browser.Contains("Switched to variable heights", () => Browser.Exists(By.Id("status")).Text);
        }

        if (delay)
        {
            Browser.Exists(By.Id("toggle-delay")).Click();
            Browser.Contains("Provider delay for Virtualize: 500ms", () => Browser.Exists(By.Id("status")).Text);
        }

        Browser.Exists(By.Id("load-list")).Click();
        WaitForRenderToSettle(container, (IJavaScriptExecutor)Browser);
    }

    private void SetScrollTargetIndex(int index) => SetNumberInputAndWaitForBind("scroll-target-index", index);

    private void SetManualInitialIndex(int index) => SetNumberInputAndWaitForBind("manual-initial-index", index);

    [Fact]
    public void AnchorMode_End_InitialItemsProviderLoad_PinsToBottom()
    {
        var emulateServerLatency = _serverFixture.ExecutionMode == ExecutionMode.Server;
        var chromeDriver = (ChromeDriver)Browser;
        if (emulateServerLatency)
        {
            SetNetworkConditions(chromeDriver, latency: 400, throughput: 50_000);
            Navigate(ServerPathBase);
        }

        try
        {
            Browser.MountTestComponent<VirtualizationAnchorMode>();
            var container = Browser.Exists(By.Id("scroll-container"));
            var js = (IJavaScriptExecutor)Browser;

            Browser.Exists(By.Id("list-not-loaded"));
            Browser.Exists(By.Id("toggle-provider")).Click();
            Browser.Contains("Switched to ItemsProvider", () => Browser.Exists(By.Id("status")).Text);
            new SelectElement(Browser.Exists(By.Id("anchor-mode-select"))).SelectByValue("2");
            Browser.Equal("2", () => Browser.Exists(By.Id("current-mode")).Text);
            Browser.Exists(By.Id("toggle-provider-gate")).Click();
            Browser.Contains("Provider gate: On", () => Browser.Exists(By.Id("status")).Text);

            Browser.Exists(By.Id("reload-with-initial-index")).Click();
            Browser.True(() => GetProviderCallIndex(js) == 1);
            Browser.Contains("p1-enter", () => GetProviderEvents(js));

            Browser.Exists(By.Id("release-provider-gate")).Click();
            Browser.Contains("p1-return", () => GetProviderEvents(js));
            Browser.True(() => GetMaximumScrollTop(js, container) > 0);

            Browser.True(
                () => IsScrolledToBottom(js, container),
                TimeSpan.FromSeconds(10),
                $"Expected the initial provider result to pin to the bottom, but scrollTop was " +
                $"{GetScrollTop(js, container)} of {GetMaximumScrollTop(js, container)}.");

            Browser.True(() => GetProviderCallIndex(js) == 2);
            Browser.Exists(By.Id("release-provider-gate")).Click();
            Browser.Contains("p2-return", () => GetProviderEvents(js));
            Browser.True(
                () => GetBottomRenderedIndex(js) == 999 && IsScrolledToBottom(js, container),
                TimeSpan.FromSeconds(10),
                $"Expected item 999 at the pinned tail, but the bottom rendered item was " +
                $"{GetBottomRenderedIndex(js)} and scrollTop was {GetScrollTop(js, container)}.");
        }
        finally
        {
            if (emulateServerLatency)
            {
                SetNetworkConditions(chromeDriver, latency: 0, throughput: -1);
                chromeDriver.ExecuteCdpCommand("Network.disable", new Dictionary<string, object>());
            }
        }
    }

    private static void SetNetworkConditions(ChromeDriver chromeDriver, int latency, int throughput)
    {
        chromeDriver.ExecuteCdpCommand("Network.enable", new Dictionary<string, object>());
        chromeDriver.ExecuteCdpCommand("Network.emulateNetworkConditions", new Dictionary<string, object>
        {
            ["offline"] = false,
            ["latency"] = latency,
            ["downloadThroughput"] = throughput,
            ["uploadThroughput"] = throughput,
        });
    }

    private bool IsScrolledToBottom(IJavaScriptExecutor js, IWebElement container)
        => Math.Abs(GetScrollTop(js, container) - GetMaximumScrollTop(js, container)) < 2;

    private static long GetMaximumScrollTop(IJavaScriptExecutor js, IWebElement container)
        => Convert.ToInt64(js.ExecuteScript(
            "return arguments[0].scrollHeight - arguments[0].clientHeight;", container), CultureInfo.InvariantCulture);

    // Types into <input type=number @bind=...> and polls the sibling {id}-bound span until the bound model commits (needed on Server where @bind round-trips over SignalR).
    private void SetNumberInputAndWaitForBind(string elementId, int value)
    {
        var expected = value.ToString(CultureInfo.InvariantCulture);
        var input = Browser.Exists(By.Id(elementId));
        // Clear() on <input type=number> is unreliable across drivers; Ctrl+A + Delete works.
        input.SendKeys(Keys.Control + "a");
        input.SendKeys(Keys.Delete);
        input.SendKeys(expected);
        input.SendKeys(Keys.Tab);
        var js = (IJavaScriptExecutor)Browser;
        Browser.True(() => (string)js.ExecuteScript(
            "return document.getElementById(arguments[0] + '-bound')?.getAttribute('data-value');",
            elementId) == expected);
    }

    private void WaitForScrollStatus(string expected, int timeoutSeconds = 30)
    {
        try
        {
            Browser.True(() =>
                Browser.Exists(By.Id("scroll-status")).Text.StartsWith(expected, StringComparison.Ordinal),
                TimeSpan.FromSeconds(timeoutSeconds));
        }
        catch (Exception ex)
        {
            string actual;
            try { actual = Browser.Exists(By.Id("scroll-status")).Text; }
            catch { actual = "<unable to read>"; }
            string targetInputVal;
            try
            {
                targetInputVal = (string)((IJavaScriptExecutor)Browser).ExecuteScript(
                    "return document.getElementById('scroll-target-index')?.value ?? '<missing>';");
            }
            catch { targetInputVal = "<unable to read>"; }
            throw new Exception(
                $"WaitForScrollStatus timeout: expected status to start with '{expected}', " +
                $"actual='{actual}', scroll-target-index value='{targetInputVal}'", ex);
        }
    }

    // Returns the data-index of the topmost rendered .item visible inside #scroll-container.
    // If the topmost rendered child is a placeholder, returns -1.
    private long GetTopRenderedIndex(IJavaScriptExecutor js)
    {
        return (long)js.ExecuteScript(@"
            var container = document.getElementById('scroll-container');
            var rect = container.getBoundingClientRect();
            var items = container.querySelectorAll('.item, .loading-placeholder');
            var best = null;
            var bestTop = Number.POSITIVE_INFINITY;
            for (var i = 0; i < items.length; i++) {
                var ir = items[i].getBoundingClientRect();
                // 1px tolerance: a sub-pixel sliver of the previous item just above the boundary
                // (from variable-height browser rounding) shouldn't count as 'topmost visible'.
                if (ir.bottom <= rect.top + 1) continue; // above viewport
                if (ir.top < bestTop) { bestTop = ir.top; best = items[i]; }
            }
            if (!best) return -1;
            if (best.classList.contains('loading-placeholder')) return -1;
            var idx = best.getAttribute('data-index');
            return idx === null ? -1 : parseInt(idx, 10);
        ");
    }

    private long GetScrollTop(IJavaScriptExecutor js, IWebElement container)
        => (long)js.ExecuteScript("return Math.round(arguments[0].scrollTop)", container);

    private long GetBottomRenderedIndex(IJavaScriptExecutor js)
    {
        return (long)js.ExecuteScript(@"
            var container = document.getElementById('scroll-container');
            var rect = container.getBoundingClientRect();
            var items = container.querySelectorAll('.item, .loading-placeholder');
            var best = null;
            var bestBottom = Number.NEGATIVE_INFINITY;
            for (var i = 0; i < items.length; i++) {
                var ir = items[i].getBoundingClientRect();
                if (ir.top >= rect.bottom - 1) continue; // below viewport
                if (ir.bottom > bestBottom) { bestBottom = ir.bottom; best = items[i]; }
            }
            if (!best) return -1;
            if (best.classList.contains('loading-placeholder')) return -1;
            var idx = best.getAttribute('data-index');
            return idx === null ? -1 : parseInt(idx, 10);
        ");
    }

    // Whether the given edge ('top' or 'bottom') of #scroll-container's viewport is covered by a real
    // (non-placeholder) item, with no blank gap between it and the container's edge.
    private bool ViewportEdgeCoveredByRealItem(IJavaScriptExecutor js, string edge)
    {
        return (bool)js.ExecuteScript(@"
            var edge = arguments[0];
            var c = document.getElementById('scroll-container');
            var rect = c.getBoundingClientRect();
            var scale = c.offsetHeight > 0 ? rect.height / c.offsetHeight : 1;
            var viewportTop = rect.top + c.clientTop * scale;
            var viewportBottom = viewportTop + c.clientHeight * scale;
            var items = c.querySelectorAll('.item');
            var best = edge === 'top' ? Number.POSITIVE_INFINITY : Number.NEGATIVE_INFINITY;
            for (var i = 0; i < items.length; i++) {
                var r = items[i].getBoundingClientRect();
                if (r.bottom <= viewportTop + 1) continue; // above viewport
                if (r.top >= viewportBottom - 1) continue;  // below viewport
                if (edge === 'top') {
                    if (r.top < best) best = r.top;
                } else {
                    if (r.bottom > best) best = r.bottom;
                }
            }
            return edge === 'top' ? (best <= viewportTop + 2) : (best >= viewportBottom - 2);
        ", edge);
    }

    [Fact]
    public void InitialIndex_PendingGrowth_DoesNotExceedMaxItemCount()
    {
        const int maxItemCount = 20;
        const int overscanCount = 3;
        const int maximumRenderedItemCount = maxItemCount + 2 * overscanCount;

        Browser.MountTestComponent<VirtualizationAnchorMode>();
        Browser.SetWindowSize(1024, 2900);
        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        Browser.Exists(By.Id("list-not-loaded"));
        js.ExecuteScript("document.getElementById('scroll-container').style.height = '2500px';");
        Browser.Exists(By.Id("set-low-max-item-count")).Click();
        Browser.Contains("MaxItemCount 20, overscan 3", () => Browser.Exists(By.Id("status")).Text);
        Browser.Exists(By.Id("toggle-provider")).Click();
        Browser.Contains("Switched to ItemsProvider", () => Browser.Exists(By.Id("status")).Text);
        SetManualInitialIndex(100);
        Browser.Exists(By.Id("reload-with-initial-index")).Click();

        WaitForRenderToSettle(container, js);
        var renderedItemCount = GetElementCount(container, ".item");

        Assert.True(renderedItemCount <= maximumRenderedItemCount,
            $"Expected at most {maximumRenderedItemCount} rendered items " +
            $"(MaxItemCount={maxItemCount} + 2*OverscanCount={2 * overscanCount}), but found {renderedItemCount}.");
    }

    [Fact]
    public void InitialIndex_PendingGrowth_TallItemsBeforeTarget_KeepsTargetAligned()
    {
        const int initialItemIndex = 100;

        Browser.MountTestComponent<VirtualizationAnchorMode>();
        Browser.SetWindowSize(1024, 2400);
        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        Browser.Exists(By.Id("list-not-loaded"));
        js.ExecuteScript("document.getElementById('scroll-container').style.height = '2000px';");
        Browser.Exists(By.Id("set-average-height-trap")).Click();
        Browser.Contains("Tall rows before index 100", () => Browser.Exists(By.Id("status")).Text);
        Browser.Exists(By.Id("toggle-provider")).Click();
        Browser.Contains("Switched to ItemsProvider", () => Browser.Exists(By.Id("status")).Text);
        SetManualInitialIndex(initialItemIndex);
        Browser.Exists(By.Id("reload-with-initial-index")).Click();

        WaitForRenderToSettle(container, js);

        Assert.True(ViewportEdgeCoveredByRealItem(js, "bottom"),
            $"Viewport bottom should be covered by a real item, but a gap was found " +
            $"(top={GetTopRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}).");

        Browser.Exists(By.CssSelector($".item[data-index='{initialItemIndex}']"));
        var targetTopOffset = Convert.ToDouble(js.ExecuteScript($@"
            var container = document.getElementById('scroll-container');
            var target = container.querySelector('.item[data-index=""{initialItemIndex}""]');
            return target.getBoundingClientRect().top - container.getBoundingClientRect().top;
        "), CultureInfo.InvariantCulture);

        Assert.True(Math.Abs(targetTopOffset) <= 2,
            $"Item {initialItemIndex} should remain aligned with the viewport top, " +
            $"but its offset was {targetTopOffset}px (scrollTop={GetScrollTop(js, container)}).");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InitialIndex_TallContainer_FillsViewportWithoutUserScroll(bool useProvider)
    {
        Browser.MountTestComponent<VirtualizationAnchorMode>();
        Browser.SetWindowSize(1024, 2400);
        var container = Browser.Exists(By.Id("scroll-container"));
        Browser.Exists(By.Id("list-not-loaded"));
        var js = (IJavaScriptExecutor)Browser;

        js.ExecuteScript("document.getElementById('scroll-container').style.height = '2000px';");
        Browser.Exists(By.Id("toggle-height")).Click();
        Browser.Contains("Switched to variable heights", () => Browser.Exists(By.Id("status")).Text);
        if (useProvider)
        {
            Browser.Exists(By.Id("toggle-provider")).Click();
            Browser.Contains("Switched to ItemsProvider", () => Browser.Exists(By.Id("status")).Text);
            Browser.Exists(By.Id("toggle-delay")).Click();
            Browser.Contains("Provider delay for Virtualize: 500ms", () => Browser.Exists(By.Id("status")).Text);
        }
        SetManualInitialIndex(10);
        Browser.Exists(By.Id("reload-with-initial-index")).Click();

        Browser.True(() => GetTopRenderedIndex(js) == 10,
            $"Item 10 should remain aligned with the viewport top once the last item has loaded, " +
            $"but top rendered index was {GetTopRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}.");
        Browser.True(() => ViewportEdgeCoveredByRealItem(js, "bottom"),
            $"Viewport bottom should be covered by a real item, but a gap was found " +
            $"(top={GetTopRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}).");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickGrid_InitialIndex_TallContainer_FillsViewportWithoutUserScroll(bool useProvider)
    {
        Browser.MountTestComponent<BasicTestApp.QuickGridTest.QuickGridScrollComponent>();
        Browser.SetWindowSize(1024, 2400);
        var container = Browser.Exists(By.Id("scroll-container"));
        Browser.True(() => GetElementCount(container, ".item") > 0);
        var js = (IJavaScriptExecutor)Browser;

        js.ExecuteScript("document.getElementById('scroll-container').style.height = '2000px';");
        Browser.Exists(By.Id("toggle-height")).Click();
        Browser.Contains("Switched to variable heights", () => Browser.Exists(By.Id("status")).Text);
        if (useProvider)
        {
            Browser.Exists(By.Id("toggle-provider")).Click();
            Browser.Exists(By.Id("toggle-delay")).Click();
        }
        Browser.Exists(By.Id("unload-list")).Click();
        Browser.Exists(By.Id("list-not-loaded"));
        SetManualInitialIndex(10);
        Browser.Exists(By.Id("reload-with-initial-index")).Click();

        Browser.True(() => GetTopRenderedIndex(js) == 10,
            $"Item 10 should remain aligned with the viewport top once the last item has loaded, " +
            $"but top rendered index was {GetTopRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}.");
        Browser.True(() => ViewportEdgeCoveredByRealItem(js, "bottom"),
            $"Viewport bottom should be covered by a real item, but a gap was found " +
            $"(top={GetTopRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}).");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InitialIndex_TallContainer_NearEnd_FillsViewportWithoutUserScroll(bool useProvider)
    {
        Browser.MountTestComponent<VirtualizationAnchorMode>();
        Browser.SetWindowSize(1024, 2400);
        var container = Browser.Exists(By.Id("scroll-container"));
        Browser.Exists(By.Id("list-not-loaded"));
        var js = (IJavaScriptExecutor)Browser;

        js.ExecuteScript("document.getElementById('scroll-container').style.height = '2000px';");
        Browser.Exists(By.Id("toggle-height")).Click();
        Browser.Contains("Switched to variable heights", () => Browser.Exists(By.Id("status")).Text);
        if (useProvider)
        {
            Browser.Exists(By.Id("toggle-provider")).Click();
            Browser.Contains("Switched to ItemsProvider", () => Browser.Exists(By.Id("status")).Text);
            Browser.Exists(By.Id("toggle-delay")).Click();
            Browser.Contains("Provider delay for Virtualize: 500ms", () => Browser.Exists(By.Id("status")).Text);
        }
        SetManualInitialIndex(950);
        Browser.Exists(By.Id("reload-with-initial-index")).Click();

        Browser.True(() => GetTopRenderedIndex(js) == 950,
            $"Item 950 should remain aligned with the viewport top once the last item has loaded, " +
            $"but top rendered index was {GetTopRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}.");
        Browser.True(() => ViewportEdgeCoveredByRealItem(js, "top"),
            $"Viewport top should be covered by a real item, but a gap was found " +
            $"(bottom={GetBottomRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}).");
        Browser.True(() => ViewportEdgeCoveredByRealItem(js, "bottom"),
            $"Viewport bottom should be covered by a real item, but a gap was found " +
            $"(top={GetTopRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}).");
    }

    [Fact]
    public void InitialIndex_TallContainer_ClampedNearEnd_FillsViewportWithoutUserScroll()
    {
        Browser.MountTestComponent<VirtualizationAnchorMode>();
        Browser.SetWindowSize(1024, 5400);
        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        Browser.Exists(By.Id("list-not-loaded"));
        js.ExecuteScript("document.getElementById('scroll-container').style.height = '5000px';");
        Browser.Exists(By.Id("set-double-size")).Click();
        Browser.Contains("Item size 100", () => Browser.Exists(By.Id("status")).Text);
        Browser.Exists(By.Id("toggle-provider")).Click();
        Browser.Contains("Switched to ItemsProvider", () => Browser.Exists(By.Id("status")).Text);
        SetManualInitialIndex(990);
        Browser.Exists(By.Id("reload-with-initial-index")).Click();

        WaitForRenderToSettle(container, js);

        Assert.True(ViewportEdgeCoveredByRealItem(js, "top"),
            $"Viewport top should be covered by a real item, but a gap was found " +
            $"(bottom={GetBottomRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}).");
        Assert.True(ViewportEdgeCoveredByRealItem(js, "bottom"),
            $"Viewport bottom should be covered by a real item, but a gap was found " +
            $"(top={GetTopRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}).");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickGrid_InitialIndex_TallContainer_NearEnd_FillsViewportWithoutUserScroll(bool useProvider)
    {
        Browser.MountTestComponent<BasicTestApp.QuickGridTest.QuickGridScrollComponent>();
        Browser.SetWindowSize(1024, 2400);
        var container = Browser.Exists(By.Id("scroll-container"));
        Browser.True(() => GetElementCount(container, ".item") > 0);
        var js = (IJavaScriptExecutor)Browser;

        js.ExecuteScript("document.getElementById('scroll-container').style.height = '2000px';");
        Browser.Exists(By.Id("toggle-height")).Click();
        Browser.Contains("Switched to variable heights", () => Browser.Exists(By.Id("status")).Text);
        if (useProvider)
        {
            Browser.Exists(By.Id("toggle-provider")).Click();
            Browser.Exists(By.Id("toggle-delay")).Click();
        }
        Browser.Exists(By.Id("unload-list")).Click();
        Browser.Exists(By.Id("list-not-loaded"));
        SetManualInitialIndex(950);
        Browser.Exists(By.Id("reload-with-initial-index")).Click();

        Browser.True(() => GetTopRenderedIndex(js) == 950,
            $"Item 950 should remain aligned with the viewport top once the last item has loaded, " +
            $"but top rendered index was {GetTopRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}.");
        Browser.True(() => ViewportEdgeCoveredByRealItem(js, "top"),
            $"Viewport top should be covered by a real item, but a gap was found " +
            $"(bottom={GetBottomRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}).");
        Browser.True(() => ViewportEdgeCoveredByRealItem(js, "bottom"),
            $"Viewport bottom should be covered by a real item, but a gap was found " +
            $"(top={GetTopRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}).");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScrollToItem_FixedHeight_LandsAtTop(bool useProvider)
    {
        MountAnchorModeForScrollToItem(useProvider, delay: useProvider);
        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        SetScrollTargetIndex(200);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus("Completed: 200");

        Browser.True(() => GetTopRenderedIndex(js) == 200,
            $"Top rendered item should be 200 but was {GetTopRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}");
    }

    [Fact]
    [QuarantinedTest("https://github.com/dotnet/aspnetcore/issues/68644")]
    public void ScrollToItem_AfterEndJump_LandsAtTarget()
    {
        const int targetIndex = 200;

        MountAnchorModeForScrollToItem(useProvider: true, delay: true);
        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        container.SendKeys(Keys.End);
        Browser.True(() => container.FindElements(By.CssSelector(".item[data-index='999']")).Count > 0);
        WaitForRenderToSettle(container, js);

        SetScrollTargetIndex(targetIndex);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus($"Completed: {targetIndex}");

        Browser.True(() => GetTopRenderedIndex(js) == targetIndex,
            $"Top rendered item should be {targetIndex} but was {GetTopRenderedIndex(js)} " +
            $"(index delta: {GetTopRenderedIndex(js) - targetIndex}), scrollTop={GetScrollTop(js, container)}.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScrollToItem_VariableHeight_LandsAtTop(bool useProvider)
    {
        MountAnchorModeForScrollToItem(useProvider, variableHeight: true, delay: useProvider);
        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        SetScrollTargetIndex(200);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus("Completed: 200");

        Browser.True(() => GetTopRenderedIndex(js) == 200,
            $"Variable-height: top rendered item should be 200 but was {GetTopRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScrollToItem_TallItemsBeforeTarget_FillsViewportAndKeepsTargetAligned(bool useProvider)
    {
        const int targetIndex = 100;

        MountAnchorModeForScrollToItem(useProvider, delay: useProvider);
        Browser.SetWindowSize(1024, 2400);
        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        js.ExecuteScript("document.getElementById('scroll-container').style.height = '2000px';");
        Browser.Exists(By.Id("set-average-height-trap")).Click();
        Browser.Contains("Tall rows before index 100", () => Browser.Exists(By.Id("status")).Text);

        SetScrollTargetIndex(targetIndex);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus($"Completed: {targetIndex}");
        WaitForRenderToSettle(container, js);

        Assert.True(ViewportEdgeCoveredByRealItem(js, "bottom"),
            $"Viewport bottom should be covered by a real item, but a gap was found " +
            $"(top={GetTopRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}).");

        var targetTopOffset = Convert.ToDouble(js.ExecuteScript($@"
            var container = document.getElementById('scroll-container');
            var target = container.querySelector('.item[data-index=""{targetIndex}""]');
            return target.getBoundingClientRect().top - container.getBoundingClientRect().top;
        "), CultureInfo.InvariantCulture);

        Assert.True(Math.Abs(targetTopOffset) <= 2,
            $"Item {targetIndex} should remain aligned with the viewport top, " +
            $"but its offset was {targetTopOffset}px (scrollTop={GetScrollTop(js, container)}).");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScrollToItem_TallContainer_ClampedNearEnd_FillsViewport(bool useProvider)
    {
        const int targetIndex = 990;

        MountAnchorModeForScrollToItem(useProvider, delay: useProvider);
        Browser.SetWindowSize(1024, 5400);
        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        js.ExecuteScript("document.getElementById('scroll-container').style.height = '5000px';");
        Browser.Exists(By.Id("set-double-size")).Click();
        Browser.Contains("Item size 100", () => Browser.Exists(By.Id("status")).Text);

        SetScrollTargetIndex(targetIndex);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus($"Completed: {targetIndex}");
        WaitForRenderToSettle(container, js);

        Assert.True(ViewportEdgeCoveredByRealItem(js, "top"),
            $"Viewport top should be covered by a real item, but a gap was found " +
            $"(bottom={GetBottomRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}).");
        Assert.True(ViewportEdgeCoveredByRealItem(js, "bottom"),
            $"Viewport bottom should be covered by a real item, but a gap was found " +
            $"(top={GetTopRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}).");
        Assert.True((bool)js.ExecuteScript($@"
            var container = document.getElementById('scroll-container');
            var viewport = container.getBoundingClientRect();
            var target = container.querySelector('.item[data-index=""{targetIndex}""]');
            if (!target) return false;
            var targetRect = target.getBoundingClientRect();
            return targetRect.bottom > viewport.top && targetRect.top < viewport.bottom;
        "), $"Item {targetIndex} should remain visible after the viewport fills.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScrollToItem_NegativeIndex_ScrollsToTop(bool useProvider)
    {
        MountAnchorModeForScrollToItem(useProvider, delay: useProvider);
        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        // First scroll forward so we have somewhere to come back from.
        SetScrollTargetIndex(150);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus("Completed: 150");

        InstallExtraScrollEventRecorder();
        try
        {
            SetScrollTargetIndex(-1);
            Browser.Exists(By.Id("scroll-to-item")).Click();
            WaitForScrollStatus("Completed: -1");

            Browser.True(() => (bool)js.ExecuteScript("return window.__extraScrollEventDispatched;"));
            Assert.False((bool)js.ExecuteScript("return window.__programmaticScrollWasUserScroll;"));
            Browser.True(() => GetScrollTop(js, container) <= 1,
                $"Negative index should clamp to top; scrollTop={GetScrollTop(js, container)}");
            Browser.True(() => GetTopRenderedIndex(js) == 0);
        }
        finally
        {
            js.ExecuteScript("window.__restoreExtraScrollEventRecorder();");
        }

        void InstallExtraScrollEventRecorder()
            => js.ExecuteScript(
                """
                const originalScrollTo = Element.prototype.scrollTo;
                const originalInvokeMethodAsync = DotNet.DotNetObject.prototype.invokeMethodAsync;
                window.__extraScrollEventDispatched = false;
                window.__programmaticScrollWasUserScroll = false;

                Element.prototype.scrollTo = function(...args) {
                    const result = originalScrollTo.apply(this, args);
                    this.dispatchEvent(new Event('scroll'));
                    this.dispatchEvent(new Event('scroll'));
                    window.__extraScrollEventDispatched = true;
                    return result;
                };

                DotNet.DotNetObject.prototype.invokeMethodAsync = function(methodName, ...args) {
                    if ((methodName === 'OnSpacerBeforeVisible' || methodName === 'OnSpacerAfterVisible')
                        && args[3] === 0) {
                        window.__programmaticScrollWasUserScroll = true;
                    }
                    return originalInvokeMethodAsync.apply(this, [methodName, ...args]);
                };

                window.__restoreExtraScrollEventRecorder = () => {
                    Element.prototype.scrollTo = originalScrollTo;
                    DotNet.DotNetObject.prototype.invokeMethodAsync = originalInvokeMethodAsync;
                    delete window.__restoreExtraScrollEventRecorder;
                    delete window.__extraScrollEventDispatched;
                    delete window.__programmaticScrollWasUserScroll;
                };
                """);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScrollToItem_MaxIntIndex_ScrollsToLast(bool useProvider)
    {
        MountAnchorModeForScrollToItem(useProvider, delay: useProvider);
        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        SetScrollTargetIndex(int.MaxValue);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus("Completed: " + int.MaxValue.ToString(CultureInfo.InvariantCulture));

        // 1000 items total; last is index 999. After clamp it should be visible at the top of the viewport
        // (or as close as possible — at the very end the page can't scroll further).
        Browser.True(() =>
        {
            var st = GetScrollTop(js, container);
            var sh = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
            var ch = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
            return st > 0 && st >= sh - ch - 2;
        }, message: "Scroll should be at the bottom (last item region) after clamp to MaxValue.");

        // The last item must be present in the DOM and inside the viewport.
        Browser.True(() =>
            (bool)js.ExecuteScript(@"
                var el = document.querySelector('#scroll-container .item[data-index=""999""]');
                if (!el) return false;
                var cr = document.getElementById('scroll-container').getBoundingClientRect();
                var er = el.getBoundingClientRect();
                return er.top < cr.bottom && er.bottom > cr.top;
            "));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScrollToItem_ForwardThenBackward(bool useProvider)
    {
        MountAnchorModeForScrollToItem(useProvider, delay: useProvider);
        var js = (IJavaScriptExecutor)Browser;

        SetScrollTargetIndex(300);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus("Completed: 300");

        SetScrollTargetIndex(50);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus("Completed: 50");

        Browser.True(() => GetTopRenderedIndex(js) == 50,
            $"Top rendered item should be 50 after backward scroll but was {GetTopRenderedIndex(js)}");
    }

    [Fact]
    public void ScrollToItem_WithProviderDelay_NoPlaceholderAtTarget()
    {
        // When ScrollToItemAsync completes, the target row must show content, not placeholder.
        MountAnchorModeForScrollToItem(useProvider: true, delay: true);
        var js = (IJavaScriptExecutor)Browser;

        SetScrollTargetIndex(300);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus("Completed: 300", timeoutSeconds: 30);

        Browser.True(() => GetTopRenderedIndex(js) == 300,
            $"Top rendered should be real item 300 (not placeholder); got {GetTopRenderedIndex(js)}");

        // Sanity: the .loading-placeholder template must be wired.
        var topIsPlaceholder = (bool)js.ExecuteScript(@"
            var container = document.getElementById('scroll-container');
            var rect = container.getBoundingClientRect();
            var els = container.querySelectorAll('.item, .loading-placeholder');
            for (var i = 0; i < els.length; i++) {
                var er = els[i].getBoundingClientRect();
                if (er.bottom > rect.top && er.top < rect.top + 5) {
                    return els[i].classList.contains('loading-placeholder');
                }
            }
            return false;
        ");
        Assert.False(topIsPlaceholder, "Topmost element at viewport top must not be a loading placeholder.");
    }

    [Theory]
    [InlineData(1, false, false)]
    [InlineData(500, false, false)]
    [InlineData(1, true, false)]
    [InlineData(500, true, false)]
    [InlineData(1, false, true)]
    [InlineData(500, false, true)]
    [InlineData(1, true, true)]
    [InlineData(500, true, true)]
    public void InitialIndex_OpensAtTargetWithRealContent(int initialIndex, bool variableHeight, bool useProvider)
    {
        MountAnchorModeForScrollToItem(useProvider, variableHeight: variableHeight, delay: useProvider);
        var js = (IJavaScriptExecutor)Browser;

        Browser.Exists(By.Id("unload-list")).Click();
        Browser.Exists(By.Id("list-not-loaded"));
        js.ExecuteScript("document.getElementById('scroll-container').scrollTop = 0;");
        SetManualInitialIndex(initialIndex);
        Browser.Exists(By.Id("reload-with-initial-index")).Click();

        // The target item must sit at the top of the viewport even for small indices and with a delayed provider.
        Browser.True(() => GetTopRenderedIndex(js) == initialIndex);
    }

    [Theory]
    [InlineData(505)] // in DOM
    [InlineData(700)] // not in DOM
    public void ScrollToItem_AfterInitialIndex_LandsAtTarget(int target)
    {
        const int initialIndex = 500;

        MountAnchorModeForScrollToItem(useProvider: true, variableHeight: true);
        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        Browser.Exists(By.Id("unload-list")).Click();
        Browser.Exists(By.Id("list-not-loaded"));
        js.ExecuteScript("document.getElementById('scroll-container').scrollTop = 0;");
        SetManualInitialIndex(initialIndex);
        Browser.Exists(By.Id("reload-with-initial-index")).Click();
        Browser.True(() => GetTopRenderedIndex(js) == initialIndex);

        SetScrollTargetIndex(target);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus($"Completed: {target}");
        WaitForRenderToSettle(container, js);

        Assert.Equal(target, GetTopRenderedIndex(js));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InitialIndex_RetainsTargetWhenPreviousItemExpandsThenHomeEndTakeOver(bool useProvider)
    {
        const int initialIndex = 500;
        const int previousIndex = initialIndex - 1;

        MountAnchorModeForScrollToItem(useProvider, variableHeight: true, delay: useProvider);
        var js = (IJavaScriptExecutor)Browser;

        Browser.Exists(By.Id("unload-list")).Click();
        Browser.Exists(By.Id("list-not-loaded"));
        js.ExecuteScript("document.getElementById('scroll-container').scrollTop = 0;");
        SetManualInitialIndex(initialIndex);
        Browser.Exists(By.Id("reload-with-initial-index")).Click();

        Browser.True(() => GetTopRenderedIndex(js) == initialIndex);

        var container = Browser.Exists(By.Id("scroll-container"));
        WaitForRenderToSettle(container, js, trackScrollHeight: true);
        Browser.True(
            () => (string)js.ExecuteScript("return getComputedStyle(arguments[0]).overflowAnchor", container) != "none",
            TimeSpan.FromSeconds(5),
            "overflow-anchor was not restored before expansion");
        Assert.Equal(initialIndex, GetTopRenderedIndex(js));

        Browser.True(() => (bool)js.ExecuteScript($@"
            var item = document.querySelector('#scroll-container .item[data-index=""{previousIndex}""]');
            return !!item && item.getBoundingClientRect().bottom <= document.getElementById('scroll-container').getBoundingClientRect().top + 1;
        "));

        var targetOffset = Convert.ToDouble(js.ExecuteScript($@"
            var target = document.querySelector('#scroll-container .item[data-index=""{initialIndex}""]');
            return target.getBoundingClientRect().top - document.getElementById('scroll-container').getBoundingClientRect().top;
        "), CultureInfo.InvariantCulture);

        js.ExecuteScript($@"
            var item = document.querySelector('#scroll-container .item[data-index=""{previousIndex}""]');
            item.style.minHeight = (item.getBoundingClientRect().height + 200) + 'px';
        ");

        var lastOffset = double.NaN;
        var stableReads = 0;
        var settledOffset = double.NaN;
        Browser.True(() =>
        {
            var offsetResult = js.ExecuteScript($@"
                var target = document.querySelector('#scroll-container .item[data-index=""{initialIndex}""]');
                return target
                    ? target.getBoundingClientRect().top - document.getElementById('scroll-container').getBoundingClientRect().top
                    : null;
            ");
            if (offsetResult is null)
            {
                lastOffset = double.NaN;
                stableReads = 0;
                settledOffset = double.NaN;
                return false;
            }

            var offset = Convert.ToDouble(offsetResult, CultureInfo.InvariantCulture);
            stableReads = Math.Abs(offset - lastOffset) < 0.5 ? stableReads + 1 : 0;
            lastOffset = offset;
            settledOffset = offset;
            return stableReads >= 3;
        }, TimeSpan.FromSeconds(10), "Target offset did not settle after expansion");
        Assert.True(Math.Abs(settledOffset - targetOffset) <= 2,
            $"Item {initialIndex} should remain pinned when item {previousIndex} expands.");

        container.SendKeys(Keys.End);
        Browser.True(() => (bool)js.ExecuteScript(@"
            var container = document.getElementById('scroll-container');
            return container.scrollTop + container.clientHeight >= container.scrollHeight - 2
                && !!container.querySelector('.item[data-index=""999""]');
        "),
            TimeSpan.FromSeconds(10),
            $"After End from InitialItemIndex={initialIndex} (useProvider={useProvider}), the viewport should reach the last item.");
        WaitForRenderToSettle(container, js, trackScrollHeight: true);

        container.SendKeys(Keys.Home);
        WaitForRenderToSettle(container, js, trackScrollHeight: true);
        Browser.True(() => GetTopRenderedIndex(js) == 0,
            TimeSpan.FromSeconds(10),
            $"After Home from InitialItemIndex={initialIndex} (useProvider={useProvider}), item 0 should be rendered.");
    }

    [Fact]
    public void InitialIndex_FirstDownwardRedistributionDoesNotMoveBackward()
    {
        const int initialIndex = 500;
        const int lastIndexBeforeRedistribution = 514;
        const int wheelTick = 50;

        MountAnchorModeForScrollToItem(useProvider: false);
        var js = (IJavaScriptExecutor)Browser;

        Browser.Exists(By.Id("unload-list")).Click();
        Browser.Exists(By.Id("list-not-loaded"));
        js.ExecuteScript("document.getElementById('scroll-container').scrollTop = 0;");
        SetManualInitialIndex(initialIndex);
        Browser.Exists(By.Id("reload-with-initial-index")).Click();

        Browser.True(() => GetTopRenderedIndex(js) == initialIndex);

        var container = Browser.Exists(By.Id("scroll-container"));
        var scrollOrigin = new WheelInputDevice.ScrollOrigin { Element = container };

        bool IsVisible(int index) => (bool)js.ExecuteScript(@"
            const container = arguments[0];
            const item = container.querySelector(`.item[data-index=""${arguments[1]}""]`);
            if (!item) {
                return false;
            }
            const containerRect = container.getBoundingClientRect();
            const itemRect = item.getBoundingClientRect();
            return itemRect.bottom > containerRect.top && itemRect.top < containerRect.bottom;
        ", container, index);

        int GetTopVisibleIndex() => Convert.ToInt32(js.ExecuteScript(@"
            const container = arguments[0];
            const containerRect = container.getBoundingClientRect();
            const item = Array.from(container.querySelectorAll('.item[data-index]'))
                .find(element => {
                    const rect = element.getBoundingClientRect();
                    return rect.bottom > containerRect.top && rect.top < containerRect.bottom;
                });
            return item ? Number(item.getAttribute('data-index')) : -1;
        ", container), CultureInfo.InvariantCulture);

        int GetFirstRenderedIndex() => Convert.ToInt32(js.ExecuteScript(@"
            return Number(arguments[0].querySelector('.item[data-index]').getAttribute('data-index'));
        ", container), CultureInfo.InvariantCulture);

        for (var tick = 0; tick < 20 && !IsVisible(lastIndexBeforeRedistribution); tick++)
        {
            var previousScrollTop = GetScrollTop(js, container);
            new Actions(Browser).ScrollFromOrigin(scrollOrigin, 0, wheelTick).Perform();
            Browser.True(() => GetScrollTop(js, container) > previousScrollTop);
        }

        Assert.True(IsVisible(lastIndexBeforeRedistribution),
            $"Item {lastIndexBeforeRedistribution} should be visible before triggering the first downward redistribution.");

        var topVisibleBeforeRedistribution = GetTopVisibleIndex();
        var firstRenderedBeforeRedistribution = GetFirstRenderedIndex();

        new Actions(Browser).ScrollFromOrigin(scrollOrigin, 0, wheelTick).Perform();

        Browser.True(() =>
            GetFirstRenderedIndex() != firstRenderedBeforeRedistribution
            && GetTopVisibleIndex() >= 0,
            TimeSpan.FromSeconds(10),
            "The first downward spacer callback should finish redistributing the rendered window.");

        var topVisibleAfterRedistribution = GetTopVisibleIndex();
        Assert.True(topVisibleAfterRedistribution >= topVisibleBeforeRedistribution,
            $"The first downward redistribution moved backward from item {topVisibleBeforeRedistribution} to item {topVisibleAfterRedistribution}.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InitialIndex_BeyondCount_ClampsToEnd(bool useProvider)
    {
        MountAnchorModeForScrollToItem(useProvider, delay: useProvider);
        var js = (IJavaScriptExecutor)Browser;

        Browser.Exists(By.Id("unload-list")).Click();
        Browser.Exists(By.Id("list-not-loaded"));
        js.ExecuteScript("document.getElementById('scroll-container').scrollTop = 0;");
        SetManualInitialIndex(100000);
        Browser.Exists(By.Id("reload-with-initial-index")).Click();

        // After clamping, the last item (999) must be rendered and the scroller pinned to the end
        // (the browser clamps scrollTop to its maximum since 999 cannot be aligned to the top of the viewport).
        Browser.True(() => (bool)js.ExecuteScript(@"
            var c = document.getElementById('scroll-container');
            var last = c.querySelector('.item[data-index=""999""]');
            if (!last) return false;
            // Scroller must be pinned at max (within 2px) — proves the clamp targeted the end.
            return Math.abs((c.scrollTop + c.clientHeight) - c.scrollHeight) <= 2;
        "), "Expected last item (999) rendered and scroller pinned at end after clamping InitialItemIndex=100000.");
    }

    [Theory]
    [InlineData(120)]
    [InlineData(300)]
    public void ScrollToItem_AsyncProvider_VariableHeight_WithDelay_ReachesTarget(int target)
    {
        // Combines the two hardest dimensions: variable-height measurement and a delayed ItemsProvider.
        MountAnchorModeForScrollToItem(useProvider: true, variableHeight: true, delay: true);
        var js = (IJavaScriptExecutor)Browser;

        SetScrollTargetIndex(target);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus($"Completed: {target}", timeoutSeconds: 30);

        Browser.True(() => GetTopRenderedIndex(js) == target,
            $"Top rendered should be real item {target}; got {GetTopRenderedIndex(js)}");
    }

    [Fact]
    public void ScrollToItem_RapidCalls_OnlyLastTargetReached()
    {
        // Q4: cancel-and-switch — even with 5 calls back-to-back, the final target wins.
        MountAnchorModeForScrollToItem(useProvider: true, delay: true);
        var js = (IJavaScriptExecutor)Browser;

        Browser.Exists(By.Id("scroll-to-item-rapid")).Click();
        // 5 calls fired back-to-back: supersession completes normally, so all 5 tasks finish.
        WaitForScrollStatus("Completed: 250 (canceled=0, completed=5, faulted=0)", timeoutSeconds: 30);

        Browser.True(() => GetTopRenderedIndex(js) == 250,
            $"After rapid-fire scroll, top should be 250 but was {GetTopRenderedIndex(js)}");
    }

    [Fact]
    public void ScrollToItem_ExternalCancellation_TaskCancels()
    {
        // Provider-only: external cancellation is meaningful during the 500ms provider fetch window.
        MountAnchorModeForScrollToItem(useProvider: true, delay: true);
        var js = (IJavaScriptExecutor)Browser;

        SetScrollTargetIndex(450);
        Browser.Exists(By.Id("scroll-to-item-cancellable")).Click();
        // Cancel before the 500ms provider delay completes.
        Browser.Exists(By.Id("cancel-scroll")).Click();
        WaitForScrollStatus("Canceled");

        // Component should still respond to a fresh scroll.
        SetScrollTargetIndex(120);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus("Completed: 120", timeoutSeconds: 30);
        Browser.True(() => GetTopRenderedIndex(js) == 120);
    }

    [Fact]
    public void ScrollToItem_UserScrollDuringProviderFetch_UserScrollWins()
    {
        // While the provider is fetching for ScrollToItemAsync, a real user scroll must win.
        // Provider-only, and with no fetch delay: this test gates the provider explicitly instead.
        MountAnchorModeForScrollToItem(useProvider: true, delay: false);
        var js = (IJavaScriptExecutor)Browser;
        var container = Browser.Exists(By.Id("scroll-container"));

        // Arm the gate. The initial load already finished above, so the *next* provider
        // call will be the first gated one (counter starts at 0 -> becomes 1 on entry).
        Browser.Exists(By.Id("toggle-provider-gate")).Click();

        // Trigger a scroll to row 800. This fires call #1 through the gate.
        SetScrollTargetIndex(800);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        Browser.True(() => GetProviderCallIndex(js) >= 1);
        Browser.True(() => GetProviderEvents(js).Contains("p1-enter"));
        Browser.True(() => GetProviderEvents(js).Contains("scroll-start"));

        // While call #1 is still blocked, perform a real user scroll far from row 800.
        // The wheel input stops programmatic convergence and schedules a fresh spacer
        // observation that cancels _currentScrollCts. Call #1's WaitAsync(ct) then
        // throws OCE, and RefreshDataCoreAsync starts call #2 for the user's window.
        ScrollContainerWithWheelTo(js, container, 5000);

        Browser.True(() => GetProviderEvents(js).Contains("p1-cancel"));
        Browser.True(() => GetProviderCallIndex(js) >= 2);
        Browser.True(() => GetProviderEvents(js).Contains("p2-enter"));
        // Caller's Task completes normally per existing contract (supersession/user-scroll don't fault).
        WaitForScrollStatus("Completed: 800");

        // Release the gate. A user scroll typically triggers multiple RefreshDataCoreAsync
        // calls (one per spacer-IO callback), each superseding the previous _refreshCts.
        // Whichever provider call is waiting on the current gate TCS at release time wakes up.
        // We just need *some* later call to return so the final user-window items render.
        Browser.Exists(By.Id("release-provider-gate")).Click();
        Browser.True(() =>
        {
            var parts = GetProviderEvents(js).Split('|');
            var cancelIdx = Array.IndexOf(parts, "p1-cancel");
            if (cancelIdx < 0)
            {
                return false;
            }
            return parts.Skip(cancelIdx + 1)
                .Any(e => e.StartsWith("p", StringComparison.Ordinal) && e.EndsWith("-return", StringComparison.Ordinal));
        }, $"Expected some pN-return after p1-cancel. Events: {GetProviderEvents(js)}");

        // Causal-order assertions. The scroll-target fetch (call #1) must never have
        // returned successfully -- that's the real proof the user scroll won.
        var log = GetProviderEvents(js);
        Assert.DoesNotContain("p1-return", log);
        Assert.True(IndexOf(log, "scroll-start") < IndexOf(log, "p1-enter"),
            $"scroll-start should precede p1-enter; events={log}");
        Assert.True(IndexOf(log, "p1-enter") < IndexOf(log, "p1-cancel"),
            $"p1-enter should precede p1-cancel; events={log}");

        // Final viewport: the user scrolled near the top (~row 100), NOT row 800.
        Browser.True(() =>
        {
            var top = GetTopRenderedIndex(js);
            return top >= 0 && top < 250;
        }, $"Top rendered should reflect the user scroll (< 250), but was {GetTopRenderedIndex(js)}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScrollToItem_UserSmallScrollWithinOverscanDuringProviderFetch_UserScrollWins(bool variableHeight)
    {
        MountAnchorModeForScrollToItem(useProvider: true, variableHeight: variableHeight, largeOverscan: true);
        var js = (IJavaScriptExecutor)Browser;
        var container = Browser.Exists(By.Id("scroll-container"));

        SetScrollTargetIndex(500);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus("Completed: 500");
        Browser.True(() => GetTopRenderedIndex(js) == 500);
        Browser.Exists(By.CssSelector(".item[data-index='550']"));

        Browser.Exists(By.Id("toggle-provider-gate")).Click();

        SetScrollTargetIndex(550);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        Browser.True(() => GetProviderCallIndex(js) >= 1);
        Browser.True(() => GetProviderEvents(js).Contains("p1-enter"));
        Browser.True(() => GetProviderEvents(js).Contains("scroll-start"));

        try
        {
            var scrollTopBeforeUserInput = GetScrollTop(js, container);
            ScrollContainerWithWheelTo(js, container, checked((int)scrollTopBeforeUserInput + 100));
            Browser.True(() => GetScrollTop(js, container) > scrollTopBeforeUserInput);
            var userScrollTop = GetScrollTop(js, container);

            Browser.True(() => AreBothSpacersOutsideObserverRoot(js, container),
                $"Expected the small wheel movement to leave both spacers outside the observer root. {GetSpacerIntersectionState(js, container)}");

            Browser.Exists(By.Id("release-provider-gate")).Click();
            WaitForScrollStatus("Completed: 550");
            Browser.True(() => GetProviderEvents(js).Contains("p1-return"),
                $"Expected p1 to finish after releasing the gate. Events: {GetProviderEvents(js)}");
            Browser.True(() => Math.Abs(GetScrollTop(js, container) - userScrollTop) < 50,
                $"Expected the user scroll position {userScrollTop} to win, but scrollTop became {GetScrollTop(js, container)}. " +
                $"Events: {GetProviderEvents(js)}; {GetSpacerIntersectionState(js, container)}");
        }
        finally
        {
            Browser.Exists(By.Id("release-provider-gate")).Click();
        }
    }

    private static bool AreBothSpacersOutsideObserverRoot(IJavaScriptExecutor js, IWebElement container)
        => (bool)js.ExecuteScript(@"
            const container = arguments[0];
            const state = getSpacerIntersectionState(container);
            return !state.beforeIntersecting && !state.afterIntersecting;

            function getSpacerIntersectionState(container) {
                const rootMargin = 50;
                const before = container.firstElementChild;
                const after = container.lastElementChild;
                const root = container.getBoundingClientRect();
                const beforeRect = before.getBoundingClientRect();
                const afterRect = after.getBoundingClientRect();
                return {
                    beforeIntersecting: beforeRect.bottom > root.top - rootMargin && beforeRect.top < root.bottom + rootMargin,
                    afterIntersecting: afterRect.bottom > root.top - rootMargin && afterRect.top < root.bottom + rootMargin,
                };
            }", container);

    private static string GetSpacerIntersectionState(IJavaScriptExecutor js, IWebElement container)
        => (string)js.ExecuteScript(@"
            const container = arguments[0];
            const before = container.firstElementChild;
            const after = container.lastElementChild;
            const root = container.getBoundingClientRect();
            const beforeRect = before.getBoundingClientRect();
            const afterRect = after.getBoundingClientRect();
            const rootMargin = 50;
            const beforeIntersecting = beforeRect.bottom > root.top - rootMargin && beforeRect.top < root.bottom + rootMargin;
            const afterIntersecting = afterRect.bottom > root.top - rootMargin && afterRect.top < root.bottom + rootMargin;
            const items = [...container.querySelectorAll('.item')].map(item => item.getAttribute('data-index'));
            return `scrollTop=${container.scrollTop}; viewport=[${root.top},${root.bottom}]; `
                + `before=[${beforeRect.top},${beforeRect.bottom}] intersecting=${beforeIntersecting}; `
                + `after=[${afterRect.top},${afterRect.bottom}] intersecting=${afterIntersecting}; `
                + `items=${items.slice(0, 3).join(',')}..${items.slice(-3).join(',')}`;
        ", container);

    private static long GetProviderCallIndex(IJavaScriptExecutor js)
    {
        var raw = (string)js.ExecuteScript(
            "return document.getElementById('provider-call-index')?.getAttribute('data-value');");
        return long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    private static string GetProviderEvents(IJavaScriptExecutor js)
    {
        return (string)js.ExecuteScript(
            "return document.getElementById('provider-events')?.getAttribute('data-value') ?? '';");
    }

    private static int IndexOf(string log, string token)
    {
        var i = log.IndexOf(token, StringComparison.Ordinal);
        return i < 0 ? int.MaxValue : i;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScrollToItem_AnchorStart_AtTop_LandsAtTarget(bool useProvider)
    {
        // Anchor restore must NOT fight an active scroll.
        MountAnchorModeForScrollToItem(useProvider, delay: useProvider);
        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        // AnchorMode is Beginning by default; verify we're at the top.
        Browser.True(() => GetScrollTop(js, container) == 0);

        SetScrollTargetIndex(2);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus("Completed: 2");

        Browser.True(() => GetTopRenderedIndex(js) == 2,
            $"With AnchorMode=Beginning, top should be 2 but was {GetTopRenderedIndex(js)}");
    }

    [Fact]
    public void WindowScroll_ScrollToItem_LandsAtTarget()
    {
        Browser.MountTestComponent<VirtualizationAnchorModeWindowScroll>();
        var root = Browser.Exists(By.Id("virtualize-root"));
        Browser.Exists(By.Id("list-not-loaded"));

        Browser.Exists(By.Id("toggle-provider")).Click();
        Browser.Contains("Switched to ItemsProvider", () => Browser.Exists(By.Id("status")).Text);
        Browser.Exists(By.Id("load-list")).Click();
        WaitForRenderToSettle(root, (IJavaScriptExecutor)Browser, useWindowAsViewport: true);

        var input = Browser.Exists(By.Id("scroll-target-index"));
        input.SendKeys(Keys.Control + "a");
        input.SendKeys(Keys.Delete);
        input.SendKeys("100");
        input.SendKeys(Keys.Tab);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        Browser.True(() =>
            Browser.Exists(By.Id("scroll-status")).Text.StartsWith("Completed: 100", StringComparison.Ordinal),
            TimeSpan.FromSeconds(15));

        var js = (IJavaScriptExecutor)Browser;
        var scrollY = (long)js.ExecuteScript("return Math.round(window.scrollY)");
        Assert.True(scrollY > 0, $"Window scroll should have moved; scrollY={scrollY}");

        // Item 100 must be visible in the viewport.
        Browser.True(() =>
            (bool)js.ExecuteScript(@"
                var el = document.querySelector('.item[data-index=""100""]');
                if (!el) return false;
                var er = el.getBoundingClientRect();
                return er.top < window.innerHeight && er.bottom > 0;
            "), "Item 100 must be visible in window viewport.");
    }

    private void MountQuickGridForScrollToItem(bool useItemsProvider = true, bool variableHeight = false)
    {
        Browser.MountTestComponent<BasicTestApp.QuickGridTest.QuickGridScrollComponent>();
        var container = Browser.Exists(By.Id("scroll-container"));
        Browser.True(() => GetElementCount(container, ".item") > 0);

        if (useItemsProvider)
        {
            Browser.Exists(By.Id("toggle-provider")).Click();
            Browser.True(() => GetElementCount(container, ".item") > 0);
            Browser.Exists(By.Id("toggle-delay")).Click();
        }

        if (variableHeight)
        {
            Browser.Exists(By.Id("toggle-height")).Click();
            Browser.True(() => GetElementCount(container, ".item") > 0);
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void QuickGrid_ScrollToItem_LandsAtTop(bool useItemsProvider, bool variableHeight)
    {
        MountQuickGridForScrollToItem(useItemsProvider, variableHeight);
        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        SetScrollTargetIndex(200);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus("Completed: 200");

        Browser.True(() => GetTopRenderedIndex(js) == 200,
            $"Top rendered item should be 200 but was {GetTopRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void QuickGrid_ScrollToItem_NegativeIndex_ScrollsToTop(bool useItemsProvider)
    {
        MountQuickGridForScrollToItem(useItemsProvider);
        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        SetScrollTargetIndex(150);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus("Completed: 150");

        SetScrollTargetIndex(-1);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus("Completed: -1");

        Browser.True(() => GetTopRenderedIndex(js) == 0,
            $"Negative index should clamp to the first row; topRendered={GetTopRenderedIndex(js)}, scrollTop={GetScrollTop(js, container)}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void QuickGrid_ScrollToItem_MaxIntIndex_ScrollsToLast(bool useItemsProvider)
    {
        MountQuickGridForScrollToItem(useItemsProvider);
        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        SetScrollTargetIndex(int.MaxValue);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus("Completed: " + int.MaxValue.ToString(CultureInfo.InvariantCulture));

        Browser.True(() =>
        {
            var st = GetScrollTop(js, container);
            var sh = (long)js.ExecuteScript("return arguments[0].scrollHeight", container);
            var ch = (long)js.ExecuteScript("return arguments[0].clientHeight", container);
            return st > 0 && st >= sh - ch - 2;
        }, message: "Scroll should be at the bottom (last item region) after clamp to MaxValue.");

        Browser.True(() =>
            (bool)js.ExecuteScript(@"
                var el = document.querySelector('#scroll-container .item[data-index=""999""]');
                if (!el) return false;
                var cr = document.getElementById('scroll-container').getBoundingClientRect();
                var er = el.getBoundingClientRect();
                return er.top < cr.bottom && er.bottom > cr.top;
            "));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickGrid_ScrollToItem_WithProviderDelay_LandsAtTargetWithRealContent(bool variableHeight)
    {
        MountQuickGridForScrollToItem(variableHeight: variableHeight);
        var js = (IJavaScriptExecutor)Browser;

        SetScrollTargetIndex(300);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus("Completed: 300", timeoutSeconds: 30);

        Browser.True(() => GetTopRenderedIndex(js) == 300,
            $"Top rendered should be real item 300 (not placeholder); got {GetTopRenderedIndex(js)}");
    }

    [Theory]
    [InlineData(1, false, false)]
    [InlineData(5, false, false)]
    [InlineData(500, false, false)]
    [InlineData(1, false, true)]
    [InlineData(500, false, true)]
    [InlineData(1, true, false)]
    [InlineData(500, true, false)]
    [InlineData(1, true, true)]
    [InlineData(500, true, true)]
    public void QuickGrid_InitialIndex_OpensAtTargetWithRealContent(int initialIndex, bool variableHeight, bool useItemsProvider)
    {
        MountQuickGridForScrollToItem(useItemsProvider: useItemsProvider, variableHeight: variableHeight);
        var js = (IJavaScriptExecutor)Browser;

        Browser.Exists(By.Id("unload-list")).Click();
        Browser.Exists(By.Id("list-not-loaded"));
        js.ExecuteScript("document.getElementById('scroll-container').scrollTop = 0;");
        SetManualInitialIndex(initialIndex);
        Browser.Exists(By.Id("reload-with-initial-index")).Click();

        Browser.True(() => GetTopRenderedIndex(js) == initialIndex);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickGrid_InitialIndex_BeyondCount_ClampsToEnd(bool useItemsProvider)
    {
        MountQuickGridForScrollToItem(useItemsProvider);
        var js = (IJavaScriptExecutor)Browser;

        Browser.Exists(By.Id("unload-list")).Click();
        Browser.Exists(By.Id("list-not-loaded"));
        js.ExecuteScript("document.getElementById('scroll-container').scrollTop = 0;");
        SetManualInitialIndex(100000);
        Browser.Exists(By.Id("reload-with-initial-index")).Click();

        Browser.True(() => (bool)js.ExecuteScript(@"
            var c = document.getElementById('scroll-container');
            var last = c.querySelector('.item[data-index=""999""]');
            if (!last) return false;
            return Math.abs((c.scrollTop + c.clientHeight) - c.scrollHeight) <= 2;
        "), "Expected last item (999) rendered and scroller pinned at end after clamping InitialItemIndex=100000.");
    }

    [Fact]
    public void QuickGrid_ScrollToItem_RapidCalls_OnlyLastTargetReached()
    {
        MountQuickGridForScrollToItem();
        var js = (IJavaScriptExecutor)Browser;

        Browser.Exists(By.Id("scroll-to-item-rapid")).Click();
        WaitForScrollStatus("Completed: 250 (canceled=0, completed=5, faulted=0)", timeoutSeconds: 30);

        Browser.True(() => GetTopRenderedIndex(js) == 250,
            $"After rapid-fire scroll, top should be 250 but was {GetTopRenderedIndex(js)}");
    }

    [Fact]
    public void QuickGrid_ScrollToItem_ExternalCancellation_TaskCancels()
    {
        MountQuickGridForScrollToItem();
        var js = (IJavaScriptExecutor)Browser;

        SetScrollTargetIndex(450);
        Browser.Exists(By.Id("scroll-to-item-cancellable")).Click();
        Browser.Exists(By.Id("cancel-scroll")).Click();
        WaitForScrollStatus("Canceled");

        SetScrollTargetIndex(120);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus("Completed: 120", timeoutSeconds: 30);
        Browser.True(() => GetTopRenderedIndex(js) == 120);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void QuickGrid_ScrollToItem_AnchorStart_AtTop_LandsAtTarget(bool useItemsProvider)
    {
        MountQuickGridForScrollToItem(useItemsProvider);
        var container = Browser.Exists(By.Id("scroll-container"));
        var js = (IJavaScriptExecutor)Browser;

        Browser.True(() => GetScrollTop(js, container) == 0);

        SetScrollTargetIndex(2);
        Browser.Exists(By.Id("scroll-to-item")).Click();
        WaitForScrollStatus("Completed: 2");

        Browser.True(() => GetTopRenderedIndex(js) == 2,
            $"Top should be 2 but was {GetTopRenderedIndex(js)}");
    }
}
