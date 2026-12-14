// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// Virtualize's anchor modes keep the viewport where the user expects it when the list's data changes: None keeps the
/// visible items in place, Start also follows new items at the top, and End also follows new items at the bottom. The
/// tests wait until the list has settled after each step (<see cref="SettleAsync"/>), and then check the viewport once.
/// </summary>
[TestClass]
[RepresentativeConfigurations]
public partial class VirtualizationAnchorModeTest : ScenarioTest
{
    private const string None = "0";
    private const string Start = "1";
    private const string End = "2";

    private ILocator Container => Page.Locator("#scroll-container");

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, true)]
    public async Task None_PrependAtTop_ViewportStaysStable(bool variableHeight, bool useItemsProvider)
    {
        await MountAsync(None, variableHeight, useItemsProvider);
        Assert.AreEqual(0, await ScrollTopAsync());
        var before = await GetFirstVisibleItemAsync();

        await ClickAndSettleAsync("#prepend-items", "Prepended 10 items");

        await AssertViewportStableAsync(before, tolerance: 2);

        // The prepended items are above the viewport.
        await Container.HoverAsync();
        await Page.Mouse.WheelAsync(0, (float)(-(await ScrollTopAsync()) - 10));
        await SettleAsync();
        Assert.AreEqual(0, await ScrollTopAsync());
        await Expect(Container.Locator("[data-index='-10']")).ToBeAttachedAsync();
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, true)]
    public async Task Start_PrependAtTop_ShowsNewItems(bool variableHeight, bool useItemsProvider)
    {
        await MountAsync(Start, variableHeight, useItemsProvider);
        Assert.AreEqual(0, await ScrollTopAsync());

        await ClickAndSettleAsync("#prepend-items", "Prepended 10 items");

        Assert.IsTrue(await ScrollTopAsync() < 50, $"scrollTop: {await ScrollTopAsync()}");
        await Expect(Container.Locator("[data-index='-10']")).ToBeAttachedAsync();
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, true)]
    public async Task End_AppendAtBottom_ViewportFollows(bool variableHeight, bool useItemsProvider)
    {
        await MountAsync(End, variableHeight, useItemsProvider);
        await ScrollToBottomAsync();

        await ClickAndSettleAsync("#append-items", "Appended 10 items");

        Assert.IsTrue(await GapToBottomAsync() < 2, $"Gap to the bottom: {await GapToBottomAsync()}");
    }

    // In the middle of the list, every mode keeps the visible items in place.
    [TestMethod]
    [DataRow(None, false)]
    [DataRow(Start, true)]
    [DataRow(End, false)]
    public async Task MidList_Prepend_ViewportStaysStable(string anchorMode, bool useItemsProvider)
    {
        await MountAsync(anchorMode, useItemsProvider: useItemsProvider);
        await ScrollMidListAsync();
        var before = await GetFirstVisibleItemAsync();

        await ClickAndSettleAsync("#prepend-items", "Prepended 10 items");

        await AssertViewportStableAsync(before, tolerance: 1);
    }

    // Under investigation: in both configurations, the first visible item moves by the 10 deleted items (80 becomes 90 at
    // the same scrollTop), while the Selenium test passes in CI. It fails the same way with the Selenium test's scrolling
    // (scrollTop and a scroll event) and without the call tracking of the settle wait.
    [TestMethod]
    [DataRow(None, false)]
    [DataRow(End, true)]
    public async Task DeleteAboveViewport_ViewportStaysStable(string anchorMode, bool useItemsProvider)
    {
        await MountAsync(anchorMode, useItemsProvider: useItemsProvider);
        await ScrollMidListAsync();
        var before = await GetFirstVisibleItemAsync();

        await ClickAndSettleAsync("#delete-above", "Deleted 10 items from above");

        await AssertViewportStableAsync(before, tolerance: 5);
    }

    [TestMethod]
    [DataRow(Start, true)]
    public async Task EndKey_JumpsToBottom(string anchorMode, bool useItemsProvider)
    {
        await MountAsync(anchorMode, useItemsProvider: useItemsProvider);
        Assert.AreEqual(0, await ScrollTopAsync());

        await Container.PressAsync("End");
        await SettleAsync();

        Assert.IsTrue(await GapToBottomAsync() < 2, $"Gap to the bottom: {await GapToBottomAsync()}");
    }

    // Like the Selenium tests, the items provider waits 500 ms, because real providers take a while.
    private async Task MountAsync(string anchorMode, bool variableHeight = false, bool useItemsProvider = false, bool useDefaultComparer = false)
    {
        await NavigateToScenarioAsync(
            $"virtualization/anchor-mode?config={anchorMode}|{variableHeight}|{useItemsProvider}|{useDefaultComparer}|{useItemsProvider}&track-dotnet-calls");
        await Expect(Container.Locator(".item[data-index]").First).ToBeVisibleAsync();
        await SettleAsync();
    }

    // Waits until nothing in flight can change the list anymore (see window.waitForVirtualizeSettled).
    private Task SettleAsync() => Container.EvaluateAsync("container => window.waitForVirtualizeSettled(container)");

    private async Task ClickAndSettleAsync(string button, string status)
    {
        await Page.Locator(button).ClickAsync();
        await Expect(Page.Locator("#status")).ToContainTextAsync(status);
        await SettleAsync();
    }

    private Task<double> ScrollTopAsync() => Container.EvaluateAsync<double>("container => container.scrollTop");

    private Task<double> GapToBottomAsync()
        => Container.EvaluateAsync<double>("container => container.scrollHeight - container.scrollTop - container.clientHeight");

    // The list grows while Virtualize measures the items it renders, so scroll until the viewport stays at the bottom. The
    // scrolls use the mouse wheel, as a user does: Virtualize tells the user's scrolls from its own by their input.
    private async Task ScrollToBottomAsync()
    {
        await Container.HoverAsync();
        for (var i = 0; i < 10 && await GapToBottomAsync() >= 2; i++)
        {
            await Page.Mouse.WheelAsync(0, (float)await GapToBottomAsync() + 100);
            await SettleAsync();
        }

        Assert.IsTrue(await GapToBottomAsync() < 2, $"Gap to the bottom: {await GapToBottomAsync()}");
    }

    private async Task ScrollMidListAsync()
    {
        await Container.HoverAsync();
        for (var i = 0; i < 10 && await ScrollTopAsync() is <= 4000 or >= 6000; i++)
        {
            await Page.Mouse.WheelAsync(0, (float)(5000 - await ScrollTopAsync()));
            await SettleAsync();
        }

        Assert.IsTrue(await ScrollTopAsync() is > 4000 and < 6000, $"scrollTop: {await ScrollTopAsync()}");
    }

    private Task<ItemPosition> GetFirstVisibleItemAsync() => Container.EvaluateAsync<ItemPosition>("""
        container => {
            const containerRect = container.getBoundingClientRect();
            for (const item of container.querySelectorAll('.item[data-index]')) {
                const itemRect = item.getBoundingClientRect();
                if (itemRect.bottom > containerRect.top + 1 && itemRect.top < containerRect.bottom - 1) {
                    return { index: item.dataset.index, relativeTop: itemRect.top - containerRect.top, scrollTop: container.scrollTop };
                }
            }
            return null;
        }
        """);

    private async Task AssertViewportStableAsync(ItemPosition before, double tolerance)
    {
        var after = await GetFirstVisibleItemAsync();
        Assert.AreEqual(before.Index, after.Index, $"The first visible item changed (scrollTop {before.ScrollTop} -> {after.ScrollTop}).");
        Assert.IsTrue(Math.Abs(after.RelativeTop - before.RelativeTop) <= tolerance,
            $"Item {after.Index} moved from {before.RelativeTop} to {after.RelativeTop} (scrollTop {before.ScrollTop} -> {after.ScrollTop}).");
    }

    private sealed class ItemPosition
    {
        public string Index { get; set; } = "";

        public double RelativeTop { get; set; }

        public double ScrollTop { get; set; }
    }
}
