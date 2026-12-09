// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The Video component streams video bytes from .NET into a blob URL.
[UITest]
[RequiresInteractivity]
public partial class VideoTest : ScenarioTest
{
    private static readonly Regex BlobUrl = new("^blob:");

    private ILocator Status => Page.Locator("#current-status");

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("media/video");
    }

    [TestMethod]
    public async Task CanLoadMp4Video()
    {
        await Page.Locator("#load-mp4").ClickAsync();
        await Expect(Status).ToHaveTextAsync("MP4 basic loaded");

        var video = Page.Locator("#mp4-basic");
        await Expect(video).ToHaveAttributeAsync("src", BlobUrl);
        await Expect(video).ToHaveAttributeAsync("data-blazor-video", new Regex(".*"));
        await Expect(video).Not.ToHaveAttributeAsync("data-state", new Regex(".+"));
    }

    [TestMethod]
    public async Task VideoRenders_WithCorrectDimensions()
    {
        await Page.Locator("#load-mp4").ClickAsync();
        await Expect(Status).ToHaveTextAsync("MP4 basic loaded");

        var video = Page.Locator("#mp4-basic");
        await video.EvaluateAsync("video => video.videoWidth > 0 || new Promise(resolve => video.addEventListener('loadedmetadata', resolve, { once: true }))");
        Assert.AreEqual(1024, await video.EvaluateAsync<int>("video => video.videoWidth"));
        Assert.AreEqual(1024, await video.EvaluateAsync<int>("video => video.videoHeight"));
    }

    [TestMethod]
    public async Task RapidVideoSourceChanges_MaintainsConsistency()
    {
        var video = Page.Locator("#dynamic-video");
        await Page.Locator("#change-video").ClickAsync();
        await Expect(Status).ToHaveTextAsync("Dynamic video initialized (A)");
        await Expect(video).ToHaveAttributeAsync("src", BlobUrl);
        var initialSrc = await video.GetAttributeAsync("src") ?? "";

        // Ten changes in a row; the 10th switches back to A.
        for (var i = 0; i < 10; i++)
        {
            await Page.Locator("#change-video").ClickAsync();
        }

        await Expect(Status).ToHaveTextAsync("Dynamic video changed to A");
        await Expect(video).ToHaveAttributeAsync("src", BlobUrl);
        await Expect(video).Not.ToHaveAttributeAsync("src", initialSrc);
        await Expect(video).Not.ToHaveAttributeAsync("data-state", new Regex(".+"));
    }

    [TestMethod]
    public async Task TemplatedVideo_LoadsSuccessfully()
    {
        await Page.Locator("#load-templated-video").ClickAsync();
        await Expect(Status).ToHaveTextAsync("Templated video loaded");

        await Expect(Page.Locator("#templated-video")).ToHaveAttributeAsync("src", BlobUrl);
        await Expect(Page.Locator("#templated-video-status")).ToHaveTextAsync("Loaded");
        var container = Page.Locator("#templated-video-container");
        await Expect(container).ToHaveClassAsync(new Regex(@"\bvideo-shell\b"));
        await Expect(container).ToHaveClassAsync(new Regex(@"\bready\b"));
    }
}
