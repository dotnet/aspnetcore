// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The Image component streams image bytes from .NET into a blob URL.
[TestClass]
[RequiresInteractivity]
public partial class ImageTest : ScenarioTest
{
    private static readonly Regex BlobUrl = new("^blob:");

    private ILocator Status => Page.Locator("#current-status");

    // The gated image's bytes wait for the test's server lock.
    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.ConfigureTestServices(LockedStreamingControl.Register);
        return Task.CompletedTask;
    }

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("media/image");
    }

    // The Selenium test delayed the load by patching Blazor._internal.BinaryMedia; here the image's .NET stream waits for
    // a server lock, so it runs where .NET renders on the server.
    [TestMethod]
    [RequiresCircuit]
    public async Task Image_CompletesLoad_AfterArtificialDelay()
    {
        var image = Page.Locator("#gated-png");
        await Page.Locator("#load-gated-png").ClickAsync();

        await GetServerLock(LockedStreamingControl.End).WaitUntilReachedAsync();
        await Expect(image).ToHaveAttributeAsync("data-state", "loading");
        await Expect(image).Not.ToHaveAttributeAsync("src", BlobUrl);

        await GetServerLock(LockedStreamingControl.End).ReleaseAsync();

        await Expect(image).ToHaveAttributeAsync("src", BlobUrl);
        await Expect(image).Not.ToHaveAttributeAsync("data-state", new Regex(".+"));
    }

    // The second load comes from the browser's cache, not from .NET's stream: the component logs which (at Debug level)
    // where it runs on the server. The Selenium test counted the calls by patching Blazor._internal.BinaryMedia.
    [TestMethod]
    [RequiresCircuit]
    [ServerLogLevel("Microsoft.AspNetCore.Components.Media", LogLevel.Debug)]
    public async Task ImageCache_PersistsAcrossPageReloads()
    {
        var image = Page.Locator("#cached-jpg");
        await ServerLog.RunAndWaitForEventAsync(() => Page.Locator("#load-cached-jpg").ClickAsync(), "LoadSuccess");
        await Expect(image).ToHaveAttributeAsync("src", BlobUrl);
        var firstSource = await image.GetAttributeAsync("src");

        // In Auto, the page downloads the WebAssembly resources in the background, and once the browser has them, a
        // reload renders with WebAssembly. Wait for the download and forget it, so that the reload renders on the server.
        if (TestRoot.Configuration.RenderMode is TestRenderMode.Auto)
        {
            await Page.WaitForAutoRenderModeResourcesCachedAsync();
            await Context.PrepareAutoRenderModeVisitAsync(App, TestRoot.Configuration.AutoVisit);
        }

        await Page.ReloadAsync();
        await Page.WaitForBlazorReadyAsync();
        await ServerLog.RunAndWaitForEventAsync(() => Page.Locator("#load-cached-jpg").ClickAsync(), "CacheHit");
        await ServerLog.WaitForEventAsync("LoadSuccess");

        await Expect(image).ToHaveAttributeAsync("src", BlobUrl);
        Assert.AreNotEqual(firstSource, await image.GetAttributeAsync("src"));
        var streamStarts = (await ServerLog.GetEntriesAsync()).Count(entry => entry.EventId.Name == "StreamStart" && entry.Message.Contains("single-cached-jpg", StringComparison.Ordinal));
        Assert.AreEqual(1, streamStarts, "Only the first load streams the image from .NET.");
    }

    [TestMethod]
    public async Task CanLoadPngImage()
    {
        await Page.Locator("#load-png").ClickAsync();
        await Expect(Status).ToHaveTextAsync("PNG basic loaded");

        var image = Page.Locator("#png-basic");
        await Expect(image).ToHaveAttributeAsync("src", BlobUrl);
        await Expect(image).ToHaveAttributeAsync("data-blazor-image", new Regex(".*"));

        // The loading state is cleared once the image has loaded.
        await Expect(image).Not.ToHaveAttributeAsync("data-state", new Regex(".+"));
    }

    [TestMethod]
    public async Task CanLoadJpgImageFromStream()
    {
        await Page.Locator("#load-jpg-stream").ClickAsync();
        await Expect(Status).ToHaveTextAsync("JPG from stream loaded");
        await Expect(Page.Locator("#jpg-stream")).ToHaveAttributeAsync("src", BlobUrl);
    }

    [TestMethod]
    public async Task CanChangeDynamicImageSource()
    {
        var image = Page.Locator("#dynamic-source");
        await Page.Locator("#change-source").ClickAsync();
        await Expect(Status).ToHaveTextAsync("Dynamic source initialized with PNG");
        var firstSrc = await GetBlobUrlAsync(image, previous: null);

        await Page.Locator("#change-source").ClickAsync();
        await Expect(Status).ToHaveTextAsync("Dynamic source changed to JPG");
        var secondSrc = await GetBlobUrlAsync(image, previous: firstSrc);

        await Page.Locator("#change-source").ClickAsync();
        await Expect(Status).ToHaveTextAsync("Dynamic source changed to PNG");
        await GetBlobUrlAsync(image, previous: secondSrc);
    }

    [TestMethod]
    public async Task ErrorImage_SetsErrorState()
    {
        await Page.Locator("#load-error").ClickAsync();
        await Expect(Status).ToHaveTextAsync("Error image loaded");

        var image = Page.Locator("#error-image");
        await Expect(image).ToHaveAttributeAsync("data-state", "error");
        await Expect(image).Not.ToHaveAttributeAsync("src", BlobUrl);
    }

    [TestMethod]
    public async Task ImageRenders_WithCorrectDimensions()
    {
        await Page.Locator("#load-png").ClickAsync();
        await Expect(Status).ToHaveTextAsync("PNG basic loaded");

        var image = Page.Locator("#png-basic");
        await Expect(image).ToHaveAttributeAsync("src", BlobUrl);
        await image.EvaluateAsync("image => image.decode()");
        Assert.AreEqual(1, await image.EvaluateAsync<int>("image => image.naturalWidth"));
        Assert.AreEqual(1, await image.EvaluateAsync<int>("image => image.naturalHeight"));
    }

    [TestMethod]
    public async Task RapidSourceChanges_MaintainsConsistency()
    {
        var image = Page.Locator("#dynamic-source");
        await Page.Locator("#change-source").ClickAsync();
        await Expect(Status).ToHaveTextAsync("Dynamic source initialized with PNG");
        var initialSrc = await GetBlobUrlAsync(image, previous: null);

        // Ten changes in a row, without waiting for each to load. The last one wins: the 10th change sets PNG again.
        for (var i = 0; i < 10; i++)
        {
            await Page.Locator("#change-source").ClickAsync();
        }

        await Expect(Status).ToHaveTextAsync("Dynamic source changed to PNG");
        await Expect(image).Not.ToHaveAttributeAsync("data-state", new Regex("^(loading|error)$"));
        await GetBlobUrlAsync(image, previous: initialSrc);
    }

    [TestMethod]
    public async Task UrlRevoked_WhenImageRemovedFromDom()
    {
        await Page.Locator("#load-png").ClickAsync();
        await Expect(Status).ToHaveTextAsync("PNG basic loaded");
        var blobUrl = await GetBlobUrlAsync(Page.Locator("#png-basic"), previous: null);

        // Blazor revokes the blob URL when the element leaves the document; a fetch of a revoked URL fails.
        await Page.EvaluateAsync("() => document.getElementById('png-basic').remove()");
        await Page.WaitForFunctionAsync(
            "async url => { try { await fetch(url); return false; } catch { return true; } }",
            blobUrl);

        // The fetch of the revoked URL logs its failure.
        await BrowserConsole.WaitForErrorAsync("ERR_FILE_NOT_FOUND");
    }

    // Blazor streams the bytes and sets the blob URL; the browser can't decode them as an image, and the error event
    // handler of blazor.web.js sets data-state="error" on the element. The component doesn't know about the error: its
    // render after the stream completes has no data-state, so it removes the attribute if it arrives after the error
    // event. With WebAssembly, the render arrives first. With Server and WebView, the render's round trip races the
    // browser's decoding, so the outcome depends on timing (a framework bug). Like the Selenium test, it runs only with
    // WebAssembly. The test waits for the browser to reject the image and for another render of the component (loading
    // another image) as a fence, then expects the error state.
    [TestMethod]
    [RequiresWebAssembly]
    public async Task InvalidMimeImage_SetsErrorState()
    {
        await Page.Locator("#load-invalid-mime").ClickAsync();
        await Expect(Status).ToHaveTextAsync("Invalid mime image loaded");
        var image = Page.Locator("#invalid-mime-image");
        await Expect(image).ToHaveAttributeAsync("src", BlobUrl);
        await image.EvaluateAsync("image => image.complete || new Promise(resolve => image.addEventListener('error', resolve, { once: true }))");
        Assert.AreEqual(0, await image.EvaluateAsync<int>("image => image.naturalWidth"));

        await Page.Locator("#load-png").ClickAsync();
        await Expect(Status).ToHaveTextAsync("PNG basic loaded");
        await Expect(Page.Locator("#png-basic")).ToHaveAttributeAsync("src", BlobUrl);

        Assert.AreEqual("error", await image.GetAttributeAsync("data-state"), "The image's error state didn't survive the component's next render.");
    }

    [TestMethod]
    public async Task TemplatedImage_Loads_WithContextStates()
    {
        await Page.Locator("#load-templated-image").ClickAsync();
        await Expect(Status).ToHaveTextAsync("Templated image loaded");

        await Expect(Page.Locator("#templated-image")).ToHaveAttributeAsync("src", BlobUrl);
        await Expect(Page.Locator("#templated-image-status")).ToHaveTextAsync("Loaded");
        var wrapper = Page.Locator("#templated-image-wrapper");
        await Expect(wrapper).ToHaveClassAsync(new Regex(@"\btemplated-image\b"));
        await Expect(wrapper).ToHaveClassAsync(new Regex(@"\bready\b"));
        await Expect(wrapper).Not.ToHaveClassAsync(new Regex(@"\b(loading|error)\b"));
    }

    // Waits for the element's blob URL, which differs from the previous one if there was one.
    private static async Task<string> GetBlobUrlAsync(ILocator element, string? previous)
    {
        await Expect(element).ToHaveAttributeAsync("src", BlobUrl);
        if (previous is not null)
        {
            await Expect(element).Not.ToHaveAttributeAsync("src", previous);
        }

        return await element.GetAttributeAsync("src") ?? "";
    }
}
