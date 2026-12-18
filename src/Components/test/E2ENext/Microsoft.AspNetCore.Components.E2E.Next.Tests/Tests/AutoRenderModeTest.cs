// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Tests how the Auto render mode chooses between Server and WebAssembly, based on the browser's earlier visits and
// on the other interactive components on the page.
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
public partial class AutoRenderModeTest : ScenarioTest
{
    private const string AddServerPrerenderedId = "add-server-counter-prerendered-link";
    private const string AddWebAssemblyPrerenderedId = "add-webassembly-counter-prerendered-link";
    private const string AddAutoPrerenderedId = "add-auto-counter-prerendered-link";

    [TestMethod]
    public async Task AutoRenderMode_UsesBlazorWebAssembly_AfterAddingWebAssemblyRootComponent()
    {
        await GoToCountersAsync();

        await ClickAsync(AddWebAssemblyPrerenderedId);
        await ExpectInteractiveCounterAsync(0, "WebAssembly");

        await ClickAsync(AddAutoPrerenderedId);
        await ExpectInteractiveCounterAsync(1, "WebAssembly");
    }

    [TestMethod]
    public async Task AutoRenderMode_UsesBlazorWebAssembly_WhenAddingWebAssemblyComponentAfterServerWasPreviouslyUsed()
    {
        await using var downloads = await WebAssemblyDownloadLock.CreateAsync(Page);
        await GoToCountersAsync();

        await ClickAsync(AddAutoPrerenderedId);
        await ExpectInteractiveCounterAsync(0, "Server");
        await downloads.WaitForRequestAsync();

        await downloads.ReleaseAsync();

        await ClickAsync(AddWebAssemblyPrerenderedId);
        await ExpectInteractiveCounterAsync(1, "WebAssembly");

        await ClickAsync(AddAutoPrerenderedId);
        await ExpectInteractiveCounterAsync(2, "WebAssembly");
    }

    [TestMethod]
    public async Task AutoRenderMode_UsesBlazorServerOnFirstLoad_ThenWebAssemblyOnSuccessiveLoads()
    {
        await GoToCountersAsync();

        await ClickAsync(AddAutoPrerenderedId);
        await ExpectInteractiveCounterAsync(0, "Server");

        await Page.WaitForAutoRenderModeResourcesCachedAsync();

        await Page.ReloadAsync();
        await ExpectInteractiveCounterAsync(0, "WebAssembly");

        await Page.ReloadAsync();
        await ExpectInteractiveCounterAsync(0, "WebAssembly");
    }

    [TestMethod]
    public async Task AutoRenderMode_UsesBlazorServer_IfBootResourceHashChanges()
    {
        await GoToCountersAsync();

        await ClickAsync(AddAutoPrerenderedId);
        await ExpectInteractiveCounterAsync(0, "Server");

        await Page.WaitForAutoRenderModeResourcesCachedAsync();

        await Page.ReloadAsync();
        await ExpectInteractiveCounterAsync(0, "WebAssembly");

        // After an update, the browser doesn't have the app's new resources, so Auto uses Server while they download.
        // The browser still has this build's resources, which could load before the circuit starts, and then Auto would
        // use WebAssembly, so the test holds their downloads.
        await Context.PrepareAutoRenderModeVisitAsync(App, AutoRenderModeVisit.ReturningVisitAfterAppUpdate);
        await using var downloads = await WebAssemblyDownloadLock.CreateAsync(Page);

        await Page.ReloadAsync();
        await downloads.WaitForRequestAsync();
        await ExpectInteractiveCounterAsync(0, "Server");
    }

    [TestMethod]
    public async Task AutoRenderMode_UsesBlazorWebAssembly_WhenAutoAndWebAssemblyComponentsAreAddedAtTheSameTime()
    {
        await GoToCountersAsync();
        await StartStreamingAsync();

        await ClickAsync(AddAutoPrerenderedId);
        await ExpectPrerenderedCounterAsync(0);

        await ClickAsync(AddWebAssemblyPrerenderedId);
        await ExpectPrerenderedCounterAsync(1);

        await ClickAsync("stop-streaming-link");

        await ExpectInteractiveCounterAsync(0, "WebAssembly");
        await ExpectInteractiveCounterAsync(1, "WebAssembly");
    }

    [TestMethod]
    public async Task AutoRenderMode_CanUseBlazorServer_WhenMultipleAutoComponentsAreAddedAtTheSameTime()
    {
        await GoToCountersAsync();
        await StartStreamingAsync();

        await ClickAsync(AddAutoPrerenderedId);
        await ExpectPrerenderedCounterAsync(0);

        await ClickAsync(AddAutoPrerenderedId);
        await ExpectPrerenderedCounterAsync(1);

        await ClickAsync("stop-streaming-link");

        await ExpectInteractiveCounterAsync(0, "Server");
        await ExpectInteractiveCounterAsync(1, "Server");
    }

    [TestMethod]
    public async Task AutoRenderMode_CanUseBlazorWebAssembly_WhenMultipleAutoComponentsAreAddedAtTheSameTime()
    {
        await Context.PrepareAutoRenderModeVisitAsync(App, AutoRenderModeVisit.ReturningVisit);
        await GoToCountersAsync();
        await StartStreamingAsync();

        await ClickAsync(AddAutoPrerenderedId);
        await ExpectPrerenderedCounterAsync(0);

        await ClickAsync(AddAutoPrerenderedId);
        await ExpectPrerenderedCounterAsync(1);

        await ClickAsync("stop-streaming-link");

        await ExpectInteractiveCounterAsync(0, "WebAssembly");
        await ExpectInteractiveCounterAsync(1, "WebAssembly");
    }

    [TestMethod]
    public async Task AutoRenderMode_UsesBlazorWebAssembly_WhenBothServerAndWebAssemblyComponentsExist()
    {
        await GoToCountersAsync();

        await ClickAsync(AddWebAssemblyPrerenderedId);
        await ExpectInteractiveCounterAsync(0, "WebAssembly");

        await ClickAsync(AddServerPrerenderedId);
        await ExpectInteractiveCounterAsync(1, "Server");

        await ClickAsync(AddAutoPrerenderedId);
        await ExpectInteractiveCounterAsync(2, "WebAssembly");
    }

    [TestMethod]
    public async Task AutoRenderMode_UsesBlazorServer_WhenOnlyServerComponentsExist_EvenAfterWebAssemblyResourcesLoad()
    {
        await Context.PrepareAutoRenderModeVisitAsync(App, AutoRenderModeVisit.ReturningVisit);
        await GoToCountersAsync();

        await ClickAsync(AddServerPrerenderedId);
        await ExpectInteractiveCounterAsync(0, "Server");

        // Auto uses Server, even though the WebAssembly resources are cached.
        await ClickAsync(AddAutoPrerenderedId);
        await ExpectInteractiveCounterAsync(1, "Server");
    }

    [TestMethod]
    public async Task AutoRenderMode_UsesBlazorServer_AfterWebAssemblyComponentsNoLongerExist_ButServerComponentsDo()
    {
        await GoToCountersAsync();

        await ClickAsync(AddWebAssemblyPrerenderedId);
        await ExpectInteractiveCounterAsync(0, "WebAssembly");

        await ClickAsync(AddServerPrerenderedId);
        await ExpectInteractiveCounterAsync(1, "Server");

        await ClickAsync(AddAutoPrerenderedId);
        await ExpectInteractiveCounterAsync(2, "WebAssembly");

        // Remove all WebAssembly components.
        await ClickAsync("remove-counter-link-0");
        await Expect(Page.Locator("#is-interactive-0")).ToHaveCountAsync(0);
        await ClickAsync("remove-counter-link-2");
        await Expect(Page.Locator("#is-interactive-2")).ToHaveCountAsync(0);

        await ClickAsync(AddAutoPrerenderedId);
        await ExpectInteractiveCounterAsync(3, "Server");
    }

    [TestMethod]
    public async Task WebAssemblyRenderMode_DownloadsWebAssemblyResourcesInParallel()
    {
        var downloads = WebAssemblyDownloadCounter.Start(Page);
        await GoToCountersAsync();

        await ClickAsync(AddWebAssemblyPrerenderedId);
        await ExpectInteractiveCounterAsync(0, "WebAssembly");

        Assert.IsGreaterThan(1, downloads.MaxConcurrentDownloads);
    }

    [TestMethod]
    public async Task AutoRenderMode_DoesNotDownloadWebAssemblyResourcesInParallel()
    {
        var downloads = WebAssemblyDownloadCounter.Start(Page);
        await GoToCountersAsync();

        await ClickAsync(AddAutoPrerenderedId);
        await ExpectInteractiveCounterAsync(0, "Server");
        await Page.WaitForAutoRenderModeResourcesCachedAsync();

        Assert.IsGreaterThan(1, downloads.DownloadCount);
        Assert.AreEqual(1, downloads.MaxConcurrentDownloads);
    }
    private async Task GoToCountersAsync()
    {
        await Page.GotoAsync("/mixed-render-modes/streaming-interactivity");
        await Expect(Page.Locator("#status")).ToHaveTextAsync("Not streaming");
    }

    private async Task StartStreamingAsync()
    {
        await ClickAsync("start-streaming-link");
        await Expect(Page.Locator("#status")).ToHaveTextAsync("Streaming");
    }

    // While the page streams, links open in a new tab and send the page's next state to the open response.
    private Task ClickAsync(string id) => Page.Locator($"#{id}").ClickAsync();

    private async Task ExpectPrerenderedCounterAsync(int id)
    {
        await Expect(Page.Locator($"#is-interactive-{id}")).ToHaveTextAsync("False");
        await Expect(Page.Locator($"#render-mode-{id}")).ToHaveTextAsync("SSR");
    }

    private async Task ExpectInteractiveCounterAsync(int id, string renderer)
    {
        await WaitForInteractiveCounterAsync(id);
        await Expect(Page.Locator($"#render-mode-{id}")).ToHaveTextAsync(renderer);
    }

    // Matches the WebAssembly resources that the runtime fetches, which its maxParallelDownloads option limits: the
    // native runtime, assemblies, symbols, and globalization data.
    [GeneratedRegex(@"/_framework/[^?]+\.(?:wasm|pdb|dat)(?:\?.*)?$")]
    private static partial Regex FetchedWebAssemblyResourcePattern();

    // Counts the page's WebAssembly resource downloads from its network events, without intercepting them. A download
    // is in flight from its request until its response, which is when the runtime can start the next one.
    private sealed class WebAssemblyDownloadCounter
    {
        private readonly HashSet<IRequest> inFlight = [];

        public int DownloadCount { get; private set; }

        public int MaxConcurrentDownloads { get; private set; }

        public static WebAssemblyDownloadCounter Start(IPage page)
        {
            var counter = new WebAssemblyDownloadCounter();
            page.Request += (_, request) => counter.OnRequest(request);
            page.Response += (_, response) => counter.OnDone(response.Request);
            page.RequestFailed += (_, request) => counter.OnDone(request);
            return counter;
        }

        private void OnRequest(IRequest request)
        {
            if (!FetchedWebAssemblyResourcePattern().IsMatch(request.Url))
            {
                return;
            }

            lock (inFlight)
            {
                inFlight.Add(request);
                DownloadCount++;
                MaxConcurrentDownloads = Math.Max(MaxConcurrentDownloads, inFlight.Count);
            }
        }

        private void OnDone(IRequest request)
        {
            lock (inFlight)
            {
                inFlight.Remove(request);
            }
        }
    }
}
