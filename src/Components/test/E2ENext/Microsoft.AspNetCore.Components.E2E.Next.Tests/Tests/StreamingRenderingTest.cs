// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using BlazorE2E.Scenarios.Streaming;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Streaming rendering of static pages. The test holds each step of the pages' server code with a server lock, so it
// observes each state of a streaming response at the time it chooses.
[UITest]
[RequiresStaticRendering]
public partial class StreamingRenderingTest : ScenarioTest
{
    private ILocator Heading => Page.GetByRole(AriaRole.Heading, new() { Level = 1 });

    private ILocator Items => Page.GetByRole(AriaRole.Listitem);

    private ILocator Status => Page.Locator("#status");

    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.ConfigureServices(LockedStreamingControl.Register);
        return Task.CompletedTask;
    }

    [TestMethod]
    public async Task RendersNonStreamingPageWithoutStreamingMarkersOrHeaders()
    {
        var response = await Page.APIRequest.GetAsync("streaming");
        var body = await response.TextAsync();

        Assert.IsTrue(response.Ok);
        StringAssert.Contains(body, "<h1>Streaming</h1>");
        Assert.IsFalse(body.Contains("<blazor-ssr", StringComparison.Ordinal));
        Assert.IsFalse(response.Headers.ContainsKey("content-encoding"));
    }

    [TestMethod]
    public async Task RendersStreamingPageWithHeadersThatDisableBuffering()
    {
        // The server sends the headers when the response starts to stream.
        var response = await Page.GotoAsync("streaming/items?items=0", new() { WaitUntil = WaitUntilState.Commit });
        await GetServerLock(LockedStreamingControl.End).WaitUntilReachedAsync();

        Assert.IsNotNull(response);
        Assert.IsTrue(response.Ok);
        Assert.AreEqual("identity", await response.HeaderValueAsync("content-encoding"));
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task CanPerformStreamingRendering(bool useLargeItems, bool duringEnhancedNavigation)
    {
        await GoToStreamingItemsAsync(items: 3, useLargeItems, duringEnhancedNavigation);
        await Expect(Status).ToHaveTextAsync("Waiting for more...");
        await Expect(Items).ToHaveCountAsync(0);

        // Each item is another batch of the streaming response, which updates the page.
        for (var number = 1; number <= 3; number++)
        {
            await GetServerLock(LockedStreamingControl.Item(number)).ReleaseAsync();
            await Expect(Items).ToHaveCountAsync(number);
            await Expect(Items.Last).ToHaveTextAsync(useLargeItems ? new Regex($@"^Large item {number} \*+$") : new Regex($"^Item {number}$"));
            await Expect(Status).ToHaveTextAsync("Waiting for more...");

            // Blazor removes each batch's element once it has applied it.
            await Expect(Page.Locator("blazor-ssr")).ToHaveCountAsync(0);
        }

        await GetServerLock(LockedStreamingControl.End).ReleaseAsync();
        await Expect(Status).ToHaveTextAsync("Finished");
        await Expect(Items).ToHaveCountAsync(3);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task RetainsDomNodesDuringStreamingRenderingUpdates(bool useLargeItems, bool duringEnhancedNavigation)
    {
        await GoToStreamingItemsAsync(items: 1, useLargeItems, duringEnhancedNavigation);
        var heading = await Heading.ElementHandleAsync();
        var status = await Status.ElementHandleAsync();

        await GetServerLock(LockedStreamingControl.Item(1)).ReleaseAsync();
        await Expect(Items).ToHaveCountAsync(1);
        var item = await Items.ElementHandleAsync();

        await GetServerLock(LockedStreamingControl.End).ReleaseAsync();
        await Expect(Status).ToHaveTextAsync("Finished");

        // The updates changed the elements that the page had, including the ones that an earlier update added.
        foreach (var element in new[] { heading, status, item })
        {
            Assert.IsTrue(await element.EvaluateAsync<bool>("element => element.isConnected"));
        }

        Assert.AreEqual("Finished", await status.TextContentAsync());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task StopsProcessingStreamingOutputFromPreviousRequestAfterEnhancedNavigation(bool duringEnhancedNavigation)
    {
        await GoToStreamingItemsAsync(items: 1, useLargeItems: false, duringEnhancedNavigation);

        // An enhanced navigation stops reading its response when another one starts.
        var previousResponseAborted = new TaskCompletionSource();
        Page.RequestFailed += (_, request) =>
        {
            if (request.Url.Contains("/streaming/items", StringComparison.Ordinal))
            {
                previousResponseAborted.TrySetResult();
            }
        };

        // Blazor handles the link while the response streams, so the navigation keeps the document.
        await Page.WaitForBlazorStartedAsync();
        var document = await Page.EvaluateAsync<double>("() => performance.timeOrigin");
        await Page.GetByRole(AriaRole.Link, new() { Name = "Streaming with interactivity" }).ClickAsync();
        await Expect(Heading).ToHaveTextAsync("Streaming rendering with interactivity");
        await Expect(Status).ToHaveTextAsync("Not streaming");
        Assert.AreEqual(document, await Page.EvaluateAsync<double>("() => performance.timeOrigin"));
        if (duringEnhancedNavigation)
        {
            await previousResponseAborted.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }

        // The previous response continues with an item, and finishes.
        await GetServerLock(LockedStreamingControl.Item(1)).ReleaseAsync();
        await GetServerLock(LockedStreamingControl.End).ReleaseAsync();
        if (!duringEnhancedNavigation)
        {
            // The document still receives the rest of the response that loaded it, and Blazor handles each batch as the
            // document parses it. The document loads once it has parsed all of it.
            await Page.WaitForLoadStateAsync(LoadState.Load);
        }

        await Expect(Status).ToHaveTextAsync("Not streaming");
        await Expect(Items).ToHaveCountAsync(0);
    }

    [TestMethod]
    [AllowErrors(StreamingError.ExceptionMessage)]
    public async Task DisplaysErrorThatOccursWhileStreaming()
    {
        await NavigateToScenarioAsync("streaming");
        await Page.GetByRole(AriaRole.Link, new() { Name = "Error while streaming" }).ClickAsync();
        await Expect(Page.GetByText("Please wait...")).ToBeVisibleAsync();

        await GetServerLock(LockedStreamingControl.Error).ReleaseAsync();

        // The app shows detailed errors, so the page shows the exception instead of a generic message.
        await Expect(Page.Locator("html")).ToContainTextAsync(StreamingError.ExceptionMessage);

        await Page.GoBackAsync();
        await Expect(Heading).ToHaveTextAsync("Streaming");
        StringAssert.EndsWith(Page.Url, "/streaming");
    }

    // Opens the page that streams the items, which waits for its first item, or its end if it has none.
    private async Task GoToStreamingItemsAsync(int items, bool useLargeItems, bool duringEnhancedNavigation)
    {
        if (duringEnhancedNavigation)
        {
            await NavigateToScenarioAsync($"streaming?items={items}");
            var heading = await Heading.ElementHandleAsync();
            await Page.GetByRole(AriaRole.Link, new() { Name = useLargeItems ? "Large streaming" : "Streaming", Exact = true }).ClickAsync();

            // Enhanced navigation updates the page's elements instead of loading a new document.
            await Page.WaitForFunctionAsync("heading => heading.isConnected && heading.textContent === 'Streaming rendering'", heading);
        }
        else
        {
            // The page doesn't load until its response finishes.
            var url = $"streaming/items?items={items}{(useLargeItems ? "&large=true" : "")}";
            await Page.GotoAsync(url, new() { WaitUntil = WaitUntilState.Commit });
            await Expect(Heading).ToHaveTextAsync("Streaming rendering");
        }

        await GetServerLock(items > 0 ? LockedStreamingControl.Item(1) : LockedStreamingControl.End).WaitUntilReachedAsync();
    }
}