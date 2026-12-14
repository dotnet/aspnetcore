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
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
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

    // The app's 3 s circuit inactivity timeout applies once the page has no Server components left: the circuit stays
    // connected until the timeout, and disconnects then (the Selenium test measured the time until the socket closed).
    [TestMethod]
    [ServerBrowserOptions(CircuitOptions)]
    public async Task CircuitInactivityTimeoutAppliesAfterRemovingLastServerComponent()
    {
        await InstallFakeClockAsync();
        await GoToStartPageAsync();
        await StartServerCounterAsync();

        await RemoveCounterAndRunInactivityTimeoutAsync(timeoutMs: 3000);
    }

    // The options that a JavaScript initializer sets (Trace logging, DOM preservation, a 500 ms inactivity timeout) stay
    // after an enhanced navigation whose response has the app's options (Error logging, no DOM preservation, 5 s).
    [TestMethod]
    [ServerBrowserOptions(DomPreservation)]
    [DataRow("initializer-inactivity-timeout&initializer-preserve-dom")]
    [DataRow("initializer-replace-ssr")]
    [DataRow("initializer-replace-and-update-ssr")]
    public async Task InitializerOptionsAreNotOverwrittenByNavigation(string initializerOptions)
    {
        await InstallFakeClockAsync();
        await GoToStartPageAsync($"?{initializerOptions}&initializer-circuit-log-trace");
        Assert.IsTrue(await Page.EvaluateAsync<bool>(
            "() => window.inactivityTimeoutInitializerRan === true && window.circuitLogInitializerRan === true && window.preserveDomInitializerRan === true"));
        await MarkAsync("html");

        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(
            () => Page.EvaluateAsync("() => Blazor.navigateTo(document.getElementById('add-server-counter-prerendered-link').href)"));
        Assert.AreEqual(BlazorNavigationKind.Enhanced, navigation.Kind);
        await WaitForInteractiveCounterAsync(0);
        Assert.IsTrue(await IsMarkedAsync("html"), "The navigation loaded another document.");

        await BrowserConsole.RunAndWaitForMessageAsync(() => ClickAsync("increment-0"), DispatchingEvent);
        await Expect(Page.Locator("#count-0")).ToHaveTextAsync("1");

        await RemoveCounterAndRunInactivityTimeoutAsync(timeoutMs: 500);
    }

    // Offline, each reconnection attempt waits for the retry interval, 200 ms from the app's options or from an
    // initializer's function, and then negotiates (the Selenium test measured the time between the attempts).
    [TestMethod]
    [ServerBrowserOptions(CircuitOptions)]
    [DataRow(false)]
    [DataRow(true)]
    [AllowErrors("net::ERR_INTERNET_DISCONNECTED")]
    [AllowErrors("Failed to complete negotiation with the server")]
    public async Task ReconnectionRetryIntervalControlsTransportAttempts(bool useInitializer)
    {
        const int RetryIntervalMs = 200;
        await InstallFakeClockAsync();
        await Page.AddInitScriptAsync(NegotiationSpyScript);
        await GoToStartPageAsync(useInitializer ? "?initializer-retry-interval" : "");
        await StartServerCounterAsync();
        var negotiationsBefore = await Page.EvaluateAsync<int>("() => window.e2eNegotiations().length");
        var timersBefore = await Page.EvaluateAsync<int>("delay => window.e2eTimers(delay).length", RetryIntervalMs);

        await PauseClockAsync();
        await Context.SetOfflineAsync(true);
        try
        {
            await Page.EvaluateAsync("() => { Blazor._internal.forceCloseConnection(); }");
            for (var attempt = 1; attempt <= 2; attempt++)
            {
                await WaitForTimerAsync(RetryIntervalMs, timersBefore + attempt);
                await Page.Clock.RunForAsync(RetryIntervalMs - 1);
                Assert.IsFalse(await HasTimerFiredAsync(RetryIntervalMs, timersBefore + attempt), $"Attempt {attempt} started before the retry interval.");

                await Page.Clock.RunForAsync(1);
                Assert.IsTrue(await HasTimerFiredAsync(RetryIntervalMs, timersBefore + attempt), $"Attempt {attempt} didn't start after the retry interval.");
                await Page.EvaluateAsync("count => window.e2eWaitForNegotiations(count)", negotiationsBefore + attempt).WaitAsync(TimeSpan.FromSeconds(15));
            }

            var negotiationTimes = await Page.EvaluateAsync<double[]>("() => window.e2eNegotiations()");
            Assert.AreEqual(RetryIntervalMs, negotiationTimes[negotiationsBefore + 1] - negotiationTimes[negotiationsBefore]);
            if (useInitializer)
            {
                Assert.IsTrue(await Page.EvaluateAsync<bool>("() => window.retryIntervalInitializerRan === true"));
            }
        }
        finally
        {
            await Context.SetOfflineAsync(false);
        }
    }

    // Fake timers (Page.Clock), so that the test runs the page's time to just before and past a timeout instead of
    // measuring it, and a record of the page's setTimeout calls, so that the test knows when Blazor started a timer.
    private async Task InstallFakeClockAsync()
    {
        await Page.Clock.InstallAsync();
        await Page.AddInitScriptAsync(TimerSpyScript);
    }

    // Stops the page's time until the test runs it.
    private async Task PauseClockAsync()
        => await Page.Clock.PauseAtAsync(DateTimeOffset.FromUnixTimeMilliseconds(await Page.EvaluateAsync<long>("Date.now()") + 100).UtcDateTime);

    // Removes the page's last Server component with the page's time stopped, waits until Blazor starts the circuit
    // inactivity timer, which must have the delay `timeoutMs`, and runs the time to just before and past it.
    private async Task RemoveCounterAndRunInactivityTimeoutAsync(int timeoutMs)
    {
        var timersBefore = await Page.EvaluateAsync<int>("delay => window.e2eTimers(delay).length", timeoutMs);
        await PauseClockAsync();

        await ClickAsync("remove-counter-link-0");
        await Expect(Page.Locator("#increment-0")).ToHaveCountAsync(0);
        await WaitForTimerAsync(timeoutMs, timersBefore + 1);

        await Page.Clock.RunForAsync(timeoutMs - 1);
        Assert.IsFalse(await HasTimerFiredAsync(timeoutMs, timersBefore + 1), "The inactivity timeout fired early.");

        await BrowserConsole.RunAndWaitForMessageAsync(() => Page.Clock.RunForAsync(1), "Connection disconnected.");
        Assert.IsTrue(await HasTimerFiredAsync(timeoutMs, timersBefore + 1));
    }

    private Task WaitForTimerAsync(int delay, int count)
        => Page.EvaluateAsync("([delay, count]) => window.e2eWaitForTimers(delay, count)", new[] { delay, count }).WaitAsync(TimeSpan.FromSeconds(15));

    // Whether the `count`th timer with `delay` has run its callback.
    private Task<bool> HasTimerFiredAsync(int delay, int count)
        => Page.EvaluateAsync<bool>("([delay, count]) => window.e2eTimers(delay)[count - 1] === true", new[] { delay, count });

    private const string TimerSpyScript = """
        (() => {
          const timers = [];
          const waiters = [];
          const setTimeoutBeforeSpy = window.setTimeout;
          const countOf = delay => timers.filter(timer => timer.delay === delay).length;
          window.setTimeout = function (handler, delay, ...args) {
            const timer = { delay, fired: false };
            timers.push(timer);
            for (const waiter of waiters.filter(waiter => countOf(waiter.delay) >= waiter.count)) {
              waiters.splice(waiters.indexOf(waiter), 1);
              waiter.resolve();
            }
            const callback = typeof handler === 'function'
              ? function (...callbackArgs) { timer.fired = true; return handler.apply(this, callbackArgs); }
              : handler;
            return setTimeoutBeforeSpy.call(this, callback, delay, ...args);
          };
          // Whether each timer with the delay has run its callback, in the order the page started them.
          window.e2eTimers = delay => timers.filter(timer => timer.delay === delay).map(timer => timer.fired);
          window.e2eWaitForTimers = (delay, count) => countOf(delay) >= count
            ? Promise.resolve()
            : new Promise(resolve => waiters.push({ delay, count, resolve }));
        })();
        """;

    // Records the page's time when the circuit negotiates a connection.
    private const string NegotiationSpyScript = """
        (() => {
          const times = [];
          const waiters = [];
          const fetchBeforeSpy = window.fetch;
          window.fetch = function (...args) {
            const url = args[0] instanceof Request ? args[0].url : String(args[0]);
            if (url.includes('/_blazor/negotiate')) {
              times.push(performance.now());
              for (const waiter of waiters.filter(waiter => times.length >= waiter.count)) {
                waiters.splice(waiters.indexOf(waiter), 1);
                waiter.resolve();
              }
            }
            return fetchBeforeSpy.apply(this, args);
          };
          window.e2eNegotiations = () => times;
          window.e2eWaitForNegotiations = count => times.length >= count
            ? Promise.resolve()
            : new Promise(resolve => waiters.push({ count, resolve }));
        })();
        """;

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
