// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using BlazorE2E.Scenarios.Streaming;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Streaming rendering of static pages. The test holds the pages' server code with server locks, so it observes each
// state of a streaming response at the time it chooses.
[UITest]
[RequiresStaticRendering]
public partial class StreamingRenderingTest : ScenarioTest
{
    private ILocator Heading => Page.GetByRole(AriaRole.Heading, new() { Level = 1 });

    private ILocator Items => Page.GetByRole(AriaRole.Listitem);

    private ILocator Status => Page.Locator("#status");

    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.ConfigureServices(static services => services.AddScoped<IStreamingControl, LockedStreamingControl>());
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
        var response = await Page.GotoAsync("streaming/items", new() { WaitUntil = WaitUntilState.Commit });
        await GetServerLock(LockedStreamingControl.AddItem(1)).WaitUntilReachedAsync();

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
        await GoToStreamingItemsAsync(useLargeItems, duringEnhancedNavigation);
        await Expect(Status).ToHaveTextAsync("Waiting for more...");
        await Expect(Items).ToHaveCountAsync(0);

        // Each item is another batch of the streaming response, which updates the page.
        for (var number = 1; number <= 3; number++)
        {
            await GetServerLock(LockedStreamingControl.AddItem(number)).ReleaseAsync();
            await Expect(Items).ToHaveCountAsync(number);
            await Expect(Items.Last).ToHaveTextAsync(useLargeItems ? new Regex($@"^Large item {number} \*+$") : new Regex($"^Item {number}$"));
            await Expect(Status).ToHaveTextAsync("Waiting for more...");

            // Blazor removes each batch's element once it has applied it.
            await Expect(Page.Locator("blazor-ssr")).ToHaveCountAsync(0);
        }

        await GetServerLock(LockedStreamingControl.EndResponse).ReleaseAsync();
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
        await GoToStreamingItemsAsync(useLargeItems, duringEnhancedNavigation);
        var heading = await Heading.ElementHandleAsync();
        var status = await Status.ElementHandleAsync();

        await GetServerLock(LockedStreamingControl.AddItem(1)).ReleaseAsync();
        await Expect(Items).ToHaveCountAsync(1);
        var item = await Items.ElementHandleAsync();

        await GetServerLock(LockedStreamingControl.EndResponse).ReleaseAsync();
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
        await GoToStreamingItemsAsync(useLargeItems: false, duringEnhancedNavigation);

        // An enhanced navigation stops reading its response when another one starts.
        var previousResponseAborted = new TaskCompletionSource();
        Page.RequestFailed += (_, request) =>
        {
            if (request.Url.Contains("/streaming/items", StringComparison.Ordinal))
            {
                previousResponseAborted.TrySetResult();
            }
        };

        await Page.GetByRole(AriaRole.Link, new() { Name = "Streaming with interactivity" }).ClickAsync();
        await Expect(Heading).ToHaveTextAsync("Streaming rendering with interactivity");
        await Expect(Status).ToHaveTextAsync("Not streaming");
        if (duringEnhancedNavigation)
        {
            await previousResponseAborted.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }

        // The previous response continues with an item, and finishes.
        await GetServerLock(LockedStreamingControl.AddItem(1)).ReleaseAsync();
        await GetServerLock(LockedStreamingControl.EndResponse).ReleaseAsync();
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

    private async Task GoToStreamingItemsAsync(bool useLargeItems, bool duringEnhancedNavigation)
    {
        if (duringEnhancedNavigation)
        {
            await NavigateToScenarioAsync("streaming");
            var heading = await Heading.ElementHandleAsync();
            await Page.GetByRole(AriaRole.Link, new() { Name = useLargeItems ? "Large streaming" : "Streaming", Exact = true }).ClickAsync();

            // Enhanced navigation updates the page's elements instead of loading a new document.
            await Page.WaitForFunctionAsync("heading => heading.isConnected && heading.textContent === 'Streaming rendering'", heading);
        }
        else
        {
            // The page doesn't load until its response finishes.
            await Page.GotoAsync(useLargeItems ? "streaming/items?large=true" : "streaming/items", new() { WaitUntil = WaitUntilState.Commit });
            await Expect(Heading).ToHaveTextAsync("Streaming rendering");
        }

        // The response streams: the page waits for its first item.
        await GetServerLock(LockedStreamingControl.AddItem(1)).WaitUntilReachedAsync();
    }

    // Continues the streaming scenarios when the test releases their locks.
    internal sealed class LockedStreamingControl(TestSessionContext test) : IStreamingControl
    {
        public const string EndResponse = "end-response";
        public const string Error = "error";

        public static string AddItem(int number) => $"add-item-{number}";

        // Finishes once the test releases the end of the response, even if it released the next item too. Requests
        // without a test finish right away.
        public async Task<bool> WaitForNextItemAsync(int itemNumber)
        {
            var end = test.WaitForLockAsync(EndResponse);
            await Task.WhenAny(end, test.WaitForLockAsync(AddItem(itemNumber)));
            return !end.IsCompleted;
        }

        public Task WaitForErrorAsync() => test.WaitForLockAsync(Error);
    }
}
