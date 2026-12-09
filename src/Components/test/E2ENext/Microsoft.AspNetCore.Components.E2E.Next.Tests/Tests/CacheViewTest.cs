// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// CacheView caches the static HTML of its content across requests, and renders its live cached components
/// (<c>[CacheBehavior(CacheBehavior.Rerender)]</c>) on every request. The Selenium suite had a class for each store (memory,
/// HybridCache); the store is a data row here. Each test varies the cache by its own query value.
/// </summary>
[UITest]
[RequiresStaticRendering]
public partial class CacheViewTest : ScenarioTest
{
    private readonly string _testId = Guid.NewGuid().ToString("N");

    private string TestUrl(string path) => $"{path}?testId={_testId}";

    private ILocator Get(string testElement, string selector) => Page.Locator($"#{testElement} {selector}");

    private async Task ReloadAsync(string path)
    {
        var previousDocument = await Page.EvaluateAsync<double>("performance.timeOrigin");
        await Page.GotoAsync(TestUrl(path));
        Assert.AreNotEqual(previousDocument, await Page.EvaluateAsync<double>("performance.timeOrigin"));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [HybridCacheStore(FromParameter = "useHybridCache")]
    public async Task CacheViewCachesData(bool useHybridCache)
    {
        await Page.GotoAsync(TestUrl("cache-component"));
        var cachedValue = await Get("test-1", ".cached").TextContentAsync();

        await ReloadAsync("cache-component");

        await Expect(Get("test-1", ".cached")).ToHaveTextAsync(cachedValue!);
        await Expect(Get("test-1", ".not-cached")).Not.ToHaveTextAsync(cachedValue!);
        await Expect(Get("test-1", ".not-cache-component")).Not.ToHaveTextAsync(cachedValue!);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [HybridCacheStore(FromParameter = "useHybridCache")]
    public async Task CacheViewDoesNotCacheDataWhenNotEnabled(bool useHybridCache)
    {
        await Page.GotoAsync(TestUrl("cache-component"));
        var firstValue = await Get("test-2", ".cached").TextContentAsync();

        await ReloadAsync("cache-component");

        await Expect(Get("test-2", ".cached")).Not.ToHaveTextAsync(firstValue!);
        await Expect(Get("test-2", ".not-cached")).Not.ToHaveTextAsync(firstValue!);
        await Expect(Get("test-2", ".not-cache-component")).Not.ToHaveTextAsync(firstValue!);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [HybridCacheStore(FromParameter = "useHybridCache")]
    public async Task CacheViewCorrectlyCreatesLiveCachedComponents(bool useHybridCache)
    {
        await Page.GotoAsync(TestUrl("cache-component"));
        await Expect(Get("test-3", "#message")).ToHaveTextAsync("never");

        await Get("test-3", "#message-input").FillAsync("new message");
        await Get("test-3", "#submit").ClickAsync();
        await Expect(Get("test-3", "#message")).ToHaveTextAsync("new message");

        // The form's markup now comes from the cache.
        await Get("test-3", "#message-input").FillAsync("cache hit");
        await Get("test-3", "#submit").ClickAsync();
        await Expect(Get("test-3", "#message")).ToHaveTextAsync("cache hit");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [HybridCacheStore(FromParameter = "useHybridCache")]
    public async Task EditFormWithFormComponents_CachesStaticContent_AndFormStillSubmits(bool useHybridCache)
    {
        await Page.GotoAsync(TestUrl("cache-component-form"));
        var cachedGuid = await Get("test-form-in-cache", ".form-cached-guid").TextContentAsync();
        await Expect(Get("test-form-in-cache", ".form-display-name")).ToHaveTextAsync("Message");
        await Expect(Get("test-form-in-cache", "#cached-form-message")).ToHaveTextAsync("never");

        await ReloadAsync("cache-component-form");
        await Expect(Get("test-form-in-cache", ".form-cached-guid")).ToHaveTextAsync(cachedGuid!);
        await Expect(Get("test-form-in-cache", ".form-display-name")).ToHaveTextAsync("Message");

        await Get("test-form-in-cache", "#cached-form-input").FillAsync("hello");
        await Get("test-form-in-cache", "#cached-form-submit").ClickAsync();
        await Expect(Get("test-form-in-cache", "#cached-form-message")).ToHaveTextAsync("hello");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [HybridCacheStore(FromParameter = "useHybridCache")]
    public async Task CacheViewInLoopUsesVaryByForDistinctEntries(bool useHybridCache)
    {
        await Page.GotoAsync(TestUrl("cache-component"));
        var values = Get("test-4", ".loop-item .cached-value");
        await Expect(values).ToHaveCountAsync(3);
        var firstRenderValues = await values.AllTextContentsAsync();
        Assert.AreEqual(3, firstRenderValues.Distinct().Count());

        await ReloadAsync("cache-component");

        await Expect(values).ToHaveTextAsync(firstRenderValues.ToArray());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [HybridCacheStore(FromParameter = "useHybridCache")]
    public async Task CacheViewMultipleLiveCachedComponentsOfSameType_PreserveCorrectOrder(bool useHybridCache)
    {
        await Page.GotoAsync(TestUrl("cache-component"));
        await Expect(Get("test-5", ".live-cached-0")).ToHaveTextAsync("first");
        await Expect(Get("test-5", ".live-cached-1")).ToHaveTextAsync("second");
        var cachedContent = await Get("test-5", ".cached-content").TextContentAsync();

        await ReloadAsync("cache-component");

        await Expect(Get("test-5", ".cached-content")).ToHaveTextAsync(cachedContent!);
        await Expect(Get("test-5", ".live-cached-0")).ToHaveTextAsync("first");
        await Expect(Get("test-5", ".live-cached-1")).ToHaveTextAsync("second");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [HybridCacheStore(FromParameter = "useHybridCache")]
    public async Task CacheViewCachesHardcodedLiveCachedComponent(bool useHybridCache)
    {
        await Page.GotoAsync(TestUrl("cache-component"));
        var staticGuid = await Get("test-7", ".panel-static").TextContentAsync();
        var liveCachedComponentGuid = await Get("test-7", ".hardcoded-live-cached").TextContentAsync();
        Assert.AreNotEqual(staticGuid, liveCachedComponentGuid);

        await ReloadAsync("cache-component");

        await Expect(Get("test-7", ".panel-static")).ToHaveTextAsync(staticGuid!);
        await Expect(Get("test-7", ".hardcoded-live-cached")).Not.ToHaveTextAsync(liveCachedComponentGuid!);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [HybridCacheStore(FromParameter = "useHybridCache")]
    public async Task CacheViewTreatsStreamingChildAsLiveCachedComponent(bool useHybridCache)
    {
        await Page.GotoAsync(TestUrl("cache-component"));
        var streamingGuid = await Get("test-8", ".streaming-live-cached").TextContentAsync();
        var staticGuid = await Get("test-8", ".cached-static").TextContentAsync();
        Assert.AreNotEqual(staticGuid, streamingGuid);

        await ReloadAsync("cache-component");

        await Expect(Get("test-8", ".cached-static")).ToHaveTextAsync(staticGuid!);
        await Expect(Get("test-8", ".streaming-live-cached")).Not.ToHaveTextAsync(streamingGuid!);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [HybridCacheStore(FromParameter = "useHybridCache")]
    public async Task CacheViewServesCachedContentToHeadRequests(bool useHybridCache)
    {
        var url = TestUrl("cache-component-head");
        await Page.GotoAsync(url);
        await ReloadAsync("cache-component-head");
        var cachedGuid = await Get("test-head", ".head-cached-guid").TextContentAsync();
        await Expect(Page.Locator("#head-render-count")).ToHaveTextAsync("1");

        for (var i = 0; i < 3; i++)
        {
            var response = await Page.APIRequest.HeadAsync(url);
            Assert.IsTrue(response.Ok, $"HEAD {url}: {response.Status}");
        }

        await ReloadAsync("cache-component-head");
        await Expect(Get("test-head", ".head-cached-guid")).ToHaveTextAsync(cachedGuid!);
        await Expect(Page.Locator("#head-render-count")).ToHaveTextAsync("1");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [HybridCacheStore(FromParameter = "useHybridCache")]
    public async Task CacheViewPopulatedByHeadRequest_IsServedToLaterGetRequest(bool useHybridCache)
    {
        var url = TestUrl("cache-component-head");
        var response = await Page.APIRequest.HeadAsync(url);
        Assert.IsTrue(response.Ok, $"HEAD {url}: {response.Status}");

        await Page.GotoAsync(url);
        var cachedGuid = await Get("test-head", ".head-cached-guid").TextContentAsync();

        await ReloadAsync("cache-component-head");
        await Expect(Page.Locator("#head-render-count")).ToHaveTextAsync("1");
        await Expect(Get("test-head", ".head-cached-guid")).ToHaveTextAsync(cachedGuid!);
    }
}
