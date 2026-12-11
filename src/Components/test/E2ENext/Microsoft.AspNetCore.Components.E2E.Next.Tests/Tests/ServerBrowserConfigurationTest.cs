// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure.ServerBrowserOptionsAttribute;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// The browser options that the server sends (the app's <c>WithBrowserOptions</c>, and <c>ConfigureBrowser</c> in a page,
/// a streamed update, or an enhanced navigation's response): the log level, DOM preservation, and how they combine with the
/// options of <c>Blazor.start</c> and of JavaScript initializers (the Selenium suite's ServerBrowserConfigurationTest). A
/// test tells a replaced element or document from a preserved one by a property that it sets on the JavaScript object.
/// </summary>
[TestClass]
[RequiresMixedRenderModes]
public partial class ServerBrowserConfigurationTest : ScenarioTest
{
    private const string StartPage = "mixed-render-modes/streaming-interactivity";

    // The circuit logs it at the Trace level when it dispatches an event.
    private const string DispatchingEvent = "Dispatching event with handler id";

    [TestMethod]
    [ServerBrowserOptions(CircuitOptions)]
    public async Task CircuitLogLevelControlsEventMessages()
    {
        await GoToStartPageAsync();
        await StartServerCounterAsync();

        await BrowserConsole.RunAndWaitForMessageAsync(() => ClickAsync("increment-0"), DispatchingEvent);
        await Expect(Page.Locator("#count-0")).ToHaveTextAsync("1");
    }

    [TestMethod]
    [ServerBrowserOptions(DomPreservation)]
    public async Task BrowserOptionsAreEmittedOnceForStaticPage()
    {
        var response = await Page.GotoAsync(StartPage);
        var html = await response!.TextAsync();

        Assert.IsFalse(html.Contains("<!--Blazor:", StringComparison.Ordinal), "The static page has a component marker.");
        var parts = html.Split("<!--Blazor-Configuration:");
        Assert.AreEqual(2, parts.Length, "The page doesn't have exactly one browser configuration.");
        using var configuration = JsonDocument.Parse(Convert.FromBase64String(parts[1].Split("-->")[0]));
        Assert.IsTrue(configuration.RootElement.GetProperty("ssr").GetProperty("disableDomPreservation").GetBoolean());
    }

    [TestMethod]
    [ServerBrowserOptions(DomPreservation)]
    public async Task PreserveDomDisabledReloadsFirstNavigationAndBack()
    {
        await GoToStartPageAsync();

        var addCounter = await Page.RunAndWaitForBlazorNavigationAsync(() => ClickAsync("add-server-counter-prerendered-link"));
        Assert.AreEqual(BlazorNavigationKind.FullPageLoad, addCounter.Kind);
        await WaitForInteractiveCounterAsync(0);

        var back = await Page.RunAndWaitForBlazorNavigationAsync(() => Page.GoBackAsync());
        Assert.AreEqual(BlazorNavigationKind.FullPageLoad, back.Kind);
        await Expect(Page.Locator("#status")).ToHaveTextAsync("Not streaming");
    }

    // The destination page's ConfigureBrowser turns DOM preservation off, so the enhanced navigation to it loads it instead.
    [TestMethod]
    [ServerBrowserOptions(Navigation)]
    public async Task PreserveDomDisabledOnDestinationReloadsFirstNavigationAndPreservesHistory()
    {
        await GoToStartPageAsync();

        var disableKeys = await Page.RunAndWaitForBlazorNavigationAsync(() => ClickAsync("disable-keys-link"));
        Assert.AreEqual(BlazorNavigationKind.Enhanced, disableKeys.Kind);
        await Expect(Page.Locator("#enable-keys-link")).ToBeVisibleAsync();

        var addCounter = await Page.RunAndWaitForBlazorNavigationAsync(() => ClickAsync("add-server-counter-prerendered-link"));
        Assert.AreEqual(BlazorNavigationKind.FullPageLoad, addCounter.Kind);
        await WaitForInteractiveCounterAsync(0);

        await Page.GoBackAsync();
        await Expect(Page.Locator("#enable-keys-link")).ToBeVisibleAsync();
        await Expect(Page.Locator("#is-interactive-0")).ToHaveCountAsync(0);
    }

    [TestMethod]
    [ServerBrowserOptions(DomPreservation)]
    [BlazorStartOption("ssr.disableDomPreservation", false)]
    public async Task JavaScriptPreserveDomOptionOverridesServerConfiguration()
    {
        await GoToStartPageAsync();

        var addCounter = await Page.RunAndWaitForBlazorNavigationAsync(() => ClickAsync("add-server-counter-prerendered-link"));
        Assert.AreEqual(BlazorNavigationKind.Enhanced, addCounter.Kind);
        await WaitForInteractiveCounterAsync(0);
    }

    // The response to the post turns DOM preservation off, so Blazor replaces the document with it rather than posting
    // again: the page counts one post, and its counter becomes interactive.
    [TestMethod]
    [ServerBrowserOptions(Navigation)]
    [LockedStreaming]
    public async Task PreserveDomDisabledOnFormPostDoesNotReplayTheSubmission()
    {
        await Page.GotoAsync($"forms/streaming-rendering/{Guid.NewGuid():N}");
        await WaitForInteractiveCounterAsync("form");
        await MarkAsync("body");
        var end = GetServerLock(LockedStreamingControl.End);

        await ClickAsync("send");
        await end.WaitUntilReachedAsync();
        await Expect(Page.Locator("#progress")).ToBeVisibleAsync();
        await WaitUntilReplacedAsync("body");

        await end.ReleaseAsync();
        await Expect(Page.Locator("#pass")).ToBeVisibleAsync();
        await Expect(Page.Locator("#browser-options-post-count")).ToHaveTextAsync("1");
        await WaitForInteractiveCounterAsync("form");
        await ClickAsync("increment-form");
        await Expect(Page.Locator("#count-form")).ToHaveTextAsync("1");
    }

    [TestMethod]
    [ServerBrowserOptions(DomPreservation)]
    public async Task PreserveDomDisabledReplacesStreamingContentAndActivatesFirstComponent()
    {
        await GoToStreamingStartPageAsync();
        await MarkAsync("#status");

        await SendStreamingUpdateAsync("add-server-counter-prerendered-link");
        await Expect(Page.Locator("#is-interactive-0")).ToHaveTextAsync("False");
        Assert.IsFalse(await IsMarkedAsync("#status"), "The streamed update preserved the page's content.");

        await SendStreamingUpdateAsync("stop-streaming-link");
        await Expect(Page.Locator("#is-interactive-0")).ToHaveTextAsync("True");
        await ClickAsync("increment-0");
        await Expect(Page.Locator("#count-0")).ToHaveTextAsync("1");
    }

    // The update that adds the counter while the page streams has Trace logging, which applies to the circuit that starts
    // once streaming ends; the app logs at the Error level.
    [TestMethod]
    [ServerBrowserOptions(DomPreservation)]
    public async Task BrowserConfigurationFromStreamingContentAppliesBeforeCircuitStarts()
    {
        await GoToStreamingStartPageAsync();

        await SendStreamingUpdateAsync("add-server-counter-prerendered-link");
        await Expect(Page.Locator("#is-interactive-0")).ToHaveTextAsync("False");
        await SendStreamingUpdateAsync("stop-streaming-link");
        await Expect(Page.Locator("#is-interactive-0")).ToHaveTextAsync("True");

        await BrowserConsole.RunAndWaitForMessageAsync(() => ClickAsync("increment-0"), DispatchingEvent);
        await Expect(Page.Locator("#count-0")).ToHaveTextAsync("1");
    }

    [TestMethod]
    [ServerBrowserOptions(DomPreservation)]
    [BlazorStartOption("ssr.disableDomPreservation", false)]
    public async Task BrowserConfigurationFromEnhancedNavigationStreamingContentAppliesBeforeCircuitStarts()
    {
        await GoToStartPageAsync();
        await MarkAsync("html");

        await ClickAsync("start-streaming-link");
        await Expect(Page.Locator("#status")).ToHaveTextAsync("Streaming");
        Assert.IsTrue(await IsMarkedAsync("html"), "The enhanced navigation loaded another document.");

        await SendStreamingUpdateAsync("add-server-counter-prerendered-link");
        await Expect(Page.Locator("#is-interactive-0")).ToHaveTextAsync("False");
        await SendStreamingUpdateAsync("stop-streaming-link");
        await Expect(Page.Locator("#is-interactive-0")).ToHaveTextAsync("True");

        await BrowserConsole.RunAndWaitForMessageAsync(() => ClickAsync("increment-0"), DispatchingEvent);
        await Expect(Page.Locator("#count-0")).ToHaveTextAsync("1");
    }

    // A JavaScript initializer turns DOM preservation back on, in place or by replacing the options' "ssr" object, so the
    // streamed updates of a later enhanced navigation keep the page's content although the app turns it off.
    [TestMethod]
    [ServerBrowserOptions(DomPreservation)]
    [DataRow("initializer-inactivity-timeout&initializer-preserve-dom")]
    [DataRow("initializer-replace-ssr")]
    [DataRow("initializer-replace-and-update-ssr")]
    public async Task InitializerSsrOptionsPreserveStreamingContent(string initializerOptions)
    {
        await GoToStartPageAsync($"?{initializerOptions}");
        Assert.IsTrue(await Page.EvaluateAsync<bool>("() => window.preserveDomInitializerRan === true"));

        await ClickAsync("start-streaming-link");
        await Expect(Page.Locator("#status")).ToHaveTextAsync("Streaming");
        await MarkAsync("#status");

        await SendStreamingUpdateAsync("add-server-counter-prerendered-link");
        await Expect(Page.Locator("#is-interactive-0")).ToHaveTextAsync("False");
        Assert.IsTrue(await IsMarkedAsync("#status"), "The streamed update replaced the page's content.");

        await SendStreamingUpdateAsync("stop-streaming-link");
        await Expect(Page.Locator("#is-interactive-0")).ToHaveTextAsync("True");
        await ClickAsync("increment-0");
        await Expect(Page.Locator("#count-0")).ToHaveTextAsync("1");
    }

    private async Task GoToStartPageAsync(string query = "")
    {
        await Page.GotoAsync(StartPage + query);
        await Expect(Page.Locator("#status")).ToHaveTextAsync("Not streaming");
        await Page.WaitForBlazorReadyAsync();
    }

    // The page streams until the test stops it, so the document keeps loading.
    private async Task GoToStreamingStartPageAsync()
    {
        await Page.GotoAsync($"{StartPage}?ShouldStream=True", new() { WaitUntil = WaitUntilState.Commit });
        await Expect(Page.Locator("#status")).ToHaveTextAsync("Streaming");
    }

    private async Task StartServerCounterAsync()
    {
        await ClickAsync("add-server-counter-prerendered-link");
        await WaitForInteractiveCounterAsync(0);
    }

    private Task ClickAsync(string id) => Page.Locator($"#{id}").ClickAsync();

    // While the page streams, its links send the next state to the open response from another tab.
    private async Task SendStreamingUpdateAsync(string linkId)
    {
        var tab = await Page.RunAndWaitForPopupAsync(() => ClickAsync(linkId));
        await Expect(tab.Locator("body")).ToHaveTextAsync(new Regex("^(Updated state|Response ended)$"));
        await tab.CloseAsync();
    }

    private Task MarkAsync(string selector)
        => Page.EvaluateAsync("selector => document.querySelector(selector).__e2eMarked = true", selector);

    private Task<bool> IsMarkedAsync(string selector)
        => Page.EvaluateAsync<bool>("selector => document.querySelector(selector)?.__e2eMarked === true", selector);

    private async Task WaitUntilReplacedAsync(string selector)
    {
        await using (await Page.WaitForFunctionAsync("selector => document.querySelector(selector)?.__e2eMarked !== true", selector))
        {
        }
    }
}
