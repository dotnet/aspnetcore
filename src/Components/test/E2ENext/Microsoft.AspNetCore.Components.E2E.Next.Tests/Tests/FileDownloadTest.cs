// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The FileDownload component streams bytes from .NET and saves them as a file. The Selenium test counted calls by
// patching Blazor._internal.BinaryMedia.downloadAsync; here the browser's own download events show what was downloaded.
[TestClass]
[RequiresInteractivity]
public partial class FileDownloadTest : ScenarioTest
{
    private readonly List<IDownload> downloads = new();

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        Page.Download += (_, download) => downloads.Add(download);
        await NavigateToScenarioAsync("media/file-download");
    }

    [TestMethod]
    public async Task InitialRender_DoesNotStartDownload()
    {
        // A download that the test starts comes after any that the page's first render would have started.
        await DownloadAsync("#show-download", "#download-link", "test.png");

        Assert.AreEqual(1, downloads.Count, string.Join(", ", downloads.Select(d => d.SuggestedFilename)));
    }

    [TestMethod]
    public async Task Click_InitiatesDownload()
    {
        var download = await DownloadAsync("#show-download", "#download-link", "test.png");

        Assert.IsNull(await download.FailureAsync());
        await Expect(Page.Locator("#download-link")).Not.ToHaveAttributeAsync("data-state", new System.Text.RegularExpressions.Regex(".+"));
    }

    // The source's stream fails when the download reads it. The Selenium test made the download fail by patching
    // Blazor._internal.BinaryMedia.downloadAsync.
    [TestMethod]
    public async Task ErrorDownload_SetsErrorState()
    {
        await Page.Locator("#show-error-download").ClickAsync();
        var link = Page.Locator("#error-download-link");

        await link.ClickAsync();

        await Expect(link).ToHaveAttributeAsync("data-state", "error");
        Assert.AreEqual(0, downloads.Count, string.Join(", ", downloads.Select(d => d.SuggestedFilename)));
    }

    [TestMethod]
    public async Task BlankFileName_SuppressesDownload()
    {
        await Page.Locator("#show-blank-filename").ClickAsync();
        await Page.Locator("#blank-download-link").ClickAsync();

        // The app handles the clicks in order, so the second link's download comes after any download of the first.
        await DownloadAsync("#show-download", "#download-link", "test.png");
        Assert.AreEqual(1, downloads.Count, string.Join(", ", downloads.Select(d => d.SuggestedFilename)));
    }

    [TestMethod]
    public async Task ProvidedHref_IsRemoved_AndInertHrefUsed()
    {
        await Page.Locator("#show-custom-href").ClickAsync();
        await Expect(Page.Locator("#custom-href-download-link")).ToHaveAttributeAsync("href", "javascript:void(0)");
    }

    [TestMethod]
    public async Task TemplatedFileDownload_Works()
    {
        await DownloadAsync("#show-templated-download", "#templated-download-link", "templated.png");
        await Expect(Page.Locator("#templated-download-status")).ToHaveTextAsync("Idle/Done");
    }

    // A second click cancels the first download, so the app ignores how the first one ends.
    [TestMethod]
    public async Task RapidClicks_CancelsFirstAndStartsSecond()
    {
        var link = await ClickDownloadTwiceAsync();

        // The first download fails after the second has started.
        await Page.EvaluateAsync("() => window.heldDownloads[0].fail()");
        await WaitForEarlierEventsAsync();
        await Expect(link).Not.ToHaveAttributeAsync("data-state", "error");

        var download = await Page.RunAndWaitForDownloadAsync(() => Page.EvaluateAsync("() => window.heldDownloads[1].complete()"));
        Assert.AreEqual("test.png", download.SuggestedFilename);
        await Expect(link).Not.ToHaveAttributeAsync("data-state", new System.Text.RegularExpressions.Regex(".+"));
        Assert.AreEqual(1, downloads.Count, string.Join(", ", downloads.Select(d => d.SuggestedFilename)));
    }

    // The second download is loading until it ends, also after the app has handled the first one's cancellation.
    [TestMethod]
    public async Task RapidClicks_SecondDownloadStaysLoading()
    {
        var link = await ClickDownloadTwiceAsync();

        await WaitForEarlierEventsAsync();
        await Expect(link).ToHaveAttributeAsync("data-state", "loading");

        await Page.RunAndWaitForDownloadAsync(() => Page.EvaluateAsync("() => window.heldDownloads[1].complete()"));
        await Expect(link).Not.ToHaveAttributeAsync("data-state", new System.Text.RegularExpressions.Regex(".+"));
    }

    // Like the Selenium test, holds each call of the download's JS function until the test completes it (it downloads)
    // or fails it, and clicks the link twice.
    private async Task<ILocator> ClickDownloadTwiceAsync()
    {
        await Page.Locator("#show-download").ClickAsync();
        var link = Page.Locator("#download-link");
        await Page.EvaluateAsync("""
            () => {
                const media = Blazor._internal.BinaryMedia;
                const download = media.downloadAsync;
                window.heldDownloads = [];
                media.downloadAsync = function (...args) {
                    return new Promise((resolve, reject) => window.heldDownloads.push({
                        complete: () => download.apply(this, args).then(resolve, reject),
                        fail: () => resolve(false),
                    }));
                };
            }
            """);

        await link.ClickAsync();
        await Page.WaitForFunctionAsync("() => window.heldDownloads.length === 1");
        await Expect(link).ToHaveAttributeAsync("data-state", "loading");
        await link.ClickAsync();
        await Page.WaitForFunctionAsync("() => window.heldDownloads.length === 2");
        return link;
    }

    // The app handles events in order, so once another click has rendered, the app has handled everything before it.
    private async Task WaitForEarlierEventsAsync()
    {
        await Page.Locator("#show-custom-href").ClickAsync();
        await Expect(Page.Locator("#custom-href-download-link")).ToBeVisibleAsync();
    }

    private async Task<IDownload> DownloadAsync(string showSelector, string linkSelector, string expectedFileName)
    {
        await Page.Locator(showSelector).ClickAsync();
        var download = await Page.RunAndWaitForDownloadAsync(() => Page.Locator(linkSelector).ClickAsync());
        Assert.AreEqual(expectedFileName, download.SuggestedFilename);
        return download;
    }
}
