// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Interactive root components on a statically rendered page: they're disposed when they leave the page, and the circuit
// ends when the page has no Server components left. The browser console shows both. The test fails at the end if the
// console logged an error that the test doesn't expect.
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
[BlazorStartOption("circuit.logLevel", InformationLogLevel)]
[BlazorStartOption("ssr.circuitInactivityTimeoutMs", 100)]
public partial class InteractiveRootComponentTest : ScenarioTest
{
    // Blazor's LogLevel.Information, so that the circuit logs when it disconnects.
    private const int InformationLogLevel = 2;
    private const string Disconnected = "Connection disconnected.";
    private const string CircuitUnavailable = "The circuit associated with this dispatcher is no longer available.";

    private const string AddServerId = "add-server-counter-link";
    private const string AddServerPrerenderedId = "add-server-counter-prerendered-link";
    private const string AddWebAssemblyId = "add-webassembly-counter-link";
    private const string AddWebAssemblyPrerenderedId = "add-webassembly-counter-prerendered-link";

    // One component of each kind, and all combinations of Server/WebAssembly and prerendered/non-prerendered.
    private const string MixedCounters = $"{AddServerPrerenderedId},{AddWebAssemblyId},{AddWebAssemblyPrerenderedId},{AddServerId}";

    [TestMethod]
    [DataRow(AddServerId)]
    [DataRow(AddServerPrerenderedId)]
    [DataRow(AddWebAssemblyId)]
    [DataRow(AddWebAssemblyPrerenderedId)]
    public async Task DynamicallyAddedSsrComponent_CanBecomeInteractive_AfterEnhancedNavigation(string addCounterLinkId)
    {
        await GoToCountersAsync();

        await ClickAsync(addCounterLinkId);
        await Expect(Page.Locator("#is-interactive-0")).ToHaveTextAsync("True");

        await ClickAsync("increment-0");
        await Expect(Page.Locator("#count-0")).ToHaveTextAsync("1");
    }

    [TestMethod]
    [DataRow(AddServerPrerenderedId)]
    [DataRow(AddWebAssemblyPrerenderedId)]
    [DataRow(MixedCounters)]
    public async Task MultipleDynamicallyAddedSsrComponents_CanBecomeInteractive_AfterEnhancedNavigation(string addCounterLinkIds)
    {
        var linkIds = addCounterLinkIds.Split(',');
        await GoToCountersAsync();

        for (var i = 0; i < linkIds.Length; i++)
        {
            await ClickAsync(linkIds[i]);
            await Expect(Page.Locator($"#is-interactive-{i}")).ToHaveTextAsync("True");

            await ClickAsync($"increment-{i}");
            await Expect(Page.Locator($"#count-{i}")).ToHaveTextAsync("1");
        }
    }

    // Counters added while the page streams become interactive when the response ends, with the parameters of the last
    // update: counter i has an increment amount of i + 1. The pilot's StreamingWithInteractivityTest proves with a fence
    // that they don't become interactive earlier; these tests check what they show meanwhile, and the final state.
    [TestMethod]
    [DataRow(false, AddServerPrerenderedId)]
    [DataRow(false, AddWebAssemblyPrerenderedId)]
    [DataRow(false, MixedCounters)]
    [DataRow(true, AddServerPrerenderedId)]
    [DataRow(true, AddWebAssemblyPrerenderedId)]
    [DataRow(true, MixedCounters)]
    public async Task DynamicallyAddedSsrComponents_CanBecomeInteractive_AfterStreamingRenderingCompletes(bool duringInitialPageLoad, string addCounterLinkIds)
    {
        // duringInitialPageLoad: legacy DynamicallyAddedSsrComponents_CanBecomeInteractive_AfterInitialPageLoadCompletes,
        // which loads the page with streaming enabled, so the document is still loading.
        var linkIds = addCounterLinkIds.Split(',');
        if (duringInitialPageLoad)
        {
            await Page.GotoAsync("/mixed-render-modes/streaming-interactivity?ShouldStream=True", new() { WaitUntil = Microsoft.Playwright.WaitUntilState.Commit });
            await Expect(Page.Locator("#status")).ToHaveTextAsync("Streaming");
            Assert.AreEqual("loading", await Page.EvaluateAsync<string>("() => document.readyState"));
        }
        else
        {
            await GoToCountersAsync();
            await StartStreamingAsync();
        }

        for (var i = 0; i < linkIds.Length; i++)
        {
            await SendStreamingUpdateAsync(linkIds[i]);
            await Expect(Page.Locator($"#remove-counter-link-{i}")).ToBeVisibleAsync();
            for (var j = 0; j < i; j++)
            {
                await SendStreamingUpdateAsync($"update-counter-link-{i}");
                // The link holds the next state, so it changes once the page has applied this update.
                await Expect(Page.Locator($"#update-counter-link-{i}")).ToHaveAttributeAsync("href", new Regex($"%22Id%22%3A{i}%2C%22IncrementAmount%22%3A{j + 3}"));
            }

            if (linkIds[i].Contains("prerendered", StringComparison.Ordinal))
            {
                await Expect(Page.Locator($"#is-interactive-{i}")).ToHaveTextAsync("False");
            }
            else
            {
                // Non-prerendered components render nothing until they become interactive.
                await Expect(Page.Locator($"#is-interactive-{i}")).ToHaveCountAsync(0);
            }
        }

        await SendStreamingUpdateAsync("stop-streaming-link");

        for (var i = 0; i < linkIds.Length; i++)
        {
            await Expect(Page.Locator($"#is-interactive-{i}")).ToHaveTextAsync("True");
            await ClickAsync($"increment-{i}");
            await Expect(Page.Locator($"#count-{i}")).ToHaveTextAsync($"{i + 1}");
        }
    }

    [TestMethod]
    [DataRow(false, AddServerPrerenderedId)]
    [DataRow(false, AddWebAssemblyPrerenderedId)]
    [DataRow(false, MixedCounters)]
    [DataRow(true, AddServerPrerenderedId)]
    [DataRow(true, AddWebAssemblyPrerenderedId)]
    [DataRow(true, MixedCounters)]
    public async Task InteractiveRootComponents_CanReceiveSsrParameterUpdates(bool fromStreamingRenderingUpdate, string addCounterLinkIds)
    {
        // Legacy InteractiveRootComponents_CanReceiveSsrParameterUpdates_FromEnhancedNavigation and
        // _FromStreamingRenderingUpdate. Components don't become interactive while the page streams, so the streaming rows
        // add them with enhanced navigation first.
        var linkIds = addCounterLinkIds.Split(',');
        await GoToCountersAsync();
        await AddInteractiveCountersAsync(linkIds, increment: !fromStreamingRenderingUpdate);
        if (fromStreamingRenderingUpdate)
        {
            await StartStreamingAsync();
        }

        for (var i = 0; i < linkIds.Length; i++)
        {
            if (fromStreamingRenderingUpdate)
            {
                await ClickAsync($"increment-{i}");
                await Expect(Page.Locator($"#count-{i}")).ToHaveTextAsync("1");
            }

            await UpdateCounterAsync(i, fromStreamingRenderingUpdate);
            await Expect(Page.Locator($"#increment-amount-{i}")).ToHaveTextAsync("2");

            await ClickAsync($"increment-{i}");
            await Expect(Page.Locator($"#count-{i}")).ToHaveTextAsync("3");
        }

        if (fromStreamingRenderingUpdate)
        {
            await SendStreamingUpdateAsync("stop-streaming-link");
            await Expect(Page.Locator("#status")).ToHaveTextAsync("Not streaming");
        }
    }

    [TestMethod]
    [DataRow(false, AddServerPrerenderedId)]
    [DataRow(false, AddWebAssemblyPrerenderedId)]
    [DataRow(false, MixedCounters)]
    [DataRow(true, AddServerPrerenderedId)]
    [DataRow(true, AddWebAssemblyPrerenderedId)]
    [DataRow(true, MixedCounters)]
    public async Task InteractiveRootComponents_GetReinitialized_WhenNoKeyIsProvided_AfterReceivingSsrParameterUpdates(bool fromStreamingRenderingUpdate, string addCounterLinkIds)
    {
        // Legacy ..._FromEnhancedNavigation and ..._FromStreamingRenderingUpdate.
        var linkIds = addCounterLinkIds.Split(',');
        await GoToCountersAsync();
        await ClickAsync("disable-keys-link");
        await Expect(Page.Locator("#enable-keys-link")).ToBeVisibleAsync();
        await AddInteractiveCountersAsync(linkIds, increment: true);
        if (fromStreamingRenderingUpdate)
        {
            await StartStreamingAsync();
        }

        for (var i = 0; i < linkIds.Length; i++)
        {
            await UpdateCounterAsync(i, fromStreamingRenderingUpdate);
            await Expect(Page.Locator($"#increment-amount-{i}")).ToHaveTextAsync("2");

            // Resets back to 0 because the parameter changed
            await Expect(Page.Locator($"#count-{i}")).ToHaveTextAsync("0");

            // Interactivity still works, with the new parameters. A streaming update replaced an already interactive
            // component, which stays interactive.
            await ClickAsync($"increment-{i}");
            await Expect(Page.Locator($"#count-{i}")).ToHaveTextAsync("2");

            // The other components kept their state; their parameters didn't change.
            for (var j = 0; j < linkIds.Length; j++)
            {
                if (j != i)
                {
                    await Expect(Page.Locator($"#count-{j}")).Not.ToHaveTextAsync("0");
                }
            }
        }

        if (fromStreamingRenderingUpdate)
        {
            await SendStreamingUpdateAsync("stop-streaming-link");
            await Expect(Page.Locator("#status")).ToHaveTextAsync("Not streaming");
        }
    }

    [TestMethod]
    [DataRow(AddServerPrerenderedId)]
    [DataRow(AddWebAssemblyPrerenderedId)]
    [DataRow(MixedCounters)]
    public async Task InteractiveRootComponents_CanGetDisposed_FromStreamingRenderingUpdate(string addCounterLinkIds)
    {
        var linkIds = addCounterLinkIds.Split(',');
        await GoToCountersAsync();
        await AddInteractiveCountersAsync(linkIds, increment: false);
        await StartStreamingAsync();

        for (var i = 0; i < linkIds.Length; i++)
        {
            await SendStreamingUpdateAsync($"remove-counter-link-{i}");
            await Expect(Page.Locator($"#remove-counter-link-{i}")).ToHaveCountAsync(0);
            await BrowserConsole.WaitForMessageAsync($"Counter {i} was disposed");
        }

        await SendStreamingUpdateAsync("stop-streaming-link");
        await Expect(Page.Locator("#status")).ToHaveTextAsync("Not streaming");
    }

    [TestMethod]
    [DataRow(AddServerPrerenderedId)]
    [DataRow(AddWebAssemblyPrerenderedId)]
    [DataRow(MixedCounters)]
    public async Task DynamicallyAddedSsrComponents_CanGetRemoved_BeforeStreamingRenderingCompletes(string addCounterLinkIds)
    {
        var linkIds = addCounterLinkIds.Split(',');
        await GoToCountersAsync();
        await StartStreamingAsync();
        for (var i = 0; i < linkIds.Length; i++)
        {
            await SendStreamingUpdateAsync(linkIds[i]);
            await Expect(Page.Locator($"#remove-counter-link-{i}")).ToBeVisibleAsync();
        }

        await SendStreamingUpdateAsync("remove-counter-link-0");
        await Expect(Page.Locator("#remove-counter-link-0")).ToHaveCountAsync(0);
        await SendStreamingUpdateAsync("stop-streaming-link");

        for (var i = 1; i < linkIds.Length; i++)
        {
            await Expect(Page.Locator($"#is-interactive-{i}")).ToHaveTextAsync("True");
        }
    }

    [TestMethod]
    public async Task Circuit_ShutsDown_WhenAllBlazorServerComponentsGetRemoved()
    {
        await GoToCountersAsync();
        await StartServerCounterAsync(0);

        await ClickAsync("remove-counter-link-0");

        await BrowserConsole.WaitForMessageAsync(Disconnected);
    }

    [TestMethod]
    [DataRow(AddServerPrerenderedId)]
    [DataRow(AddWebAssemblyPrerenderedId)]
    [DataRow($"{AddServerPrerenderedId},{AddWebAssemblyId},{AddWebAssemblyPrerenderedId},{AddServerId}")]
    public async Task InteractiveRootComponents_CanGetDisposed_FromEnhancedNavigation(string addCounterLinkIds)
    {
        var linkIds = addCounterLinkIds.Split(',');
        await GoToCountersAsync();

        for (var i = 0; i < linkIds.Length; i++)
        {
            await ClickAsync(linkIds[i]);
            await WaitForInteractiveCounterAsync(i);
        }

        for (var i = 0; i < linkIds.Length; i++)
        {
            await ClickAsync($"remove-counter-link-{i}");
            await Expect(Page.Locator($"#remove-counter-link-{i}")).ToHaveCountAsync(0);
            await BrowserConsole.WaitForMessageAsync($"Counter {i} was disposed");
        }
    }

    [TestMethod]
    public async Task Circuit_CanShutDownAndReInitializeMultipleTimes()
    {
        await GoToCountersAsync();

        for (var i = 0; i < 5; i++)
        {
            await StartServerCounterAsync(i);

            await BrowserConsole.RunAndWaitForMessageAsync(() => ClickAsync($"remove-counter-link-{i}"), Disconnected);
            await BrowserConsole.AssertNoUnexpectedErrorsAsync();
        }
    }

    // The circuit ends because the page has no Server components left, so the reconnection handler doesn't run. When it
    // runs, it shows its UI in the JavaScript task that logs the disconnection, so the UI's state is final once the
    // console has the message (the Selenium test waited 5 seconds for a reconnection instead).
    [TestMethod]
    public async Task ReconnectionHandler_DoesNotRun_AfterIntentionallyShuttingDownTheCircuit()
    {
        await GoToCountersAsync();
        await StartServerCounterAsync(0);

        await BrowserConsole.RunAndWaitForMessageAsync(() => ClickAsync("remove-counter-link-0"), Disconnected);
        await BrowserConsole.AssertNoUnexpectedErrorsAsync();

        Assert.IsFalse(await Page.GetReconnectionUI().IsVisibleAsync(), "The reconnection UI showed after the circuit ended intentionally.");
    }

    [TestMethod]
    public async Task DotNetObjectReference_CannotBeUsed_AfterCircuitShutsDown()
    {
        await GoToCountersAsync();
        await StartServerCounterAsync(0);
        await WaitForCounterRegisteredAsync(0);

        await ClickAsync("remove-counter-link-0");
        await BrowserConsole.WaitForMessageAsync(Disconnected);
        await BrowserConsole.AssertNoUnexpectedErrorsAsync();

        await IncrementFromJavaScriptAsync(0);
        await BrowserConsole.WaitForErrorAsync(CircuitUnavailable);
    }

    [TestMethod]
    public async Task DotNetObjectReference_CannotBeUsed_AfterCircuitShutsDown_AndANewCircuitIsInitialized()
    {
        await GoToCountersAsync();
        await StartServerCounterAsync(0);
        await WaitForCounterRegisteredAsync(0);

        await ClickAsync("remove-counter-link-0");
        await BrowserConsole.WaitForMessageAsync(Disconnected);
        await IncrementFromJavaScriptAsync(0);
        await BrowserConsole.WaitForErrorAsync(CircuitUnavailable);

        // The new counter works on a new circuit, while the old counter's reference still belongs to the old one.
        await ClickAsync(AddServerPrerenderedId);
        await WaitForInteractiveCounterAsync(1);
        await WaitForCounterRegisteredAsync(1);
        await Page.EvaluateAsync("() => window.incrementCounter(1)");
        await Expect(Page.Locator("#count-1")).ToHaveTextAsync("1");
        await BrowserConsole.AssertNoUnexpectedErrorsAsync();

        await BrowserConsole.RunAndWaitForErrorAsync(() => IncrementFromJavaScriptAsync(0), CircuitUnavailable);
    }

    private async Task GoToCountersAsync()
    {
        await Page.GotoAsync("/mixed-render-modes/streaming-interactivity");
        await Expect(Page.Locator("#status")).ToHaveTextAsync("Not streaming");
    }

    private Task ClickAsync(string id) => Page.Locator($"#{id}").ClickAsync();

    // A second tab with its own circuit streams, so its new counter waits; adding a counter in the first tab doesn't
    // make the second tab's counter interactive, and vice versa.
    [TestMethod]
    public async Task InteractiveServerRootComponents_CanBecomeInteractive_WithoutInterferingWithOtherCircuits()
    {
        await GoToCountersAsync();
        await StartServerCounterAsync(0);
        var firstPage = Page;

        var secondPage = await Context.NewPageAsync();
        await secondPage.GotoAsync("/mixed-render-modes/streaming-interactivity");
        await Expect(secondPage.Locator("#status")).ToHaveTextAsync("Not streaming");
        await secondPage.Locator($"#{AddServerPrerenderedId}").ClickAsync();
        await Expect(secondPage.Locator("#is-interactive-0")).ToHaveTextAsync("True");
        await secondPage.Locator("#start-streaming-link").ClickAsync();
        await Expect(secondPage.Locator("#status")).ToHaveTextAsync("Streaming");
        var tab = await secondPage.RunAndWaitForPopupAsync(() => secondPage.Locator($"#{AddServerPrerenderedId}").ClickAsync());
        await tab.CloseAsync();
        await Expect(secondPage.Locator("#is-interactive-1")).ToHaveTextAsync("False");

        await ClickAsync(AddServerPrerenderedId);
        await Expect(firstPage.Locator("#is-interactive-1")).ToHaveTextAsync("True");

        // The first tab's new component became interactive on its own circuit; the second tab's still waits for its
        // response to end. The second tab's own circuit handles a click first, as a fence.
        await secondPage.Locator("#increment-0").ClickAsync();
        await Expect(secondPage.Locator("#count-0")).ToHaveTextAsync("1");
        await Expect(secondPage.Locator("#is-interactive-1")).ToHaveTextAsync("False");

        var stop = await secondPage.RunAndWaitForPopupAsync(() => secondPage.Locator("#stop-streaming-link").ClickAsync());
        await stop.CloseAsync();
        await Expect(secondPage.Locator("#is-interactive-1")).ToHaveTextAsync("True");
    }

    // The page streams its response until the test stops it.
    private async Task StartStreamingAsync()
    {
        await ClickAsync("start-streaming-link");
        await Expect(Page.Locator("#status")).ToHaveTextAsync("Streaming");
    }

    // While the page streams, its links send the next state to the open response from another tab. The tab's response
    // shows that the server took the state; the test then waits for the page to show it.
    private async Task SendStreamingUpdateAsync(string linkId)
    {
        var tab = await Page.RunAndWaitForPopupAsync(() => ClickAsync(linkId));
        await Expect(tab.Locator("body")).ToHaveTextAsync(new Regex("^(Updated state|Response ended)$"));
        await tab.CloseAsync();
    }

    private async Task AddInteractiveCountersAsync(string[] linkIds, bool increment)
    {
        for (var i = 0; i < linkIds.Length; i++)
        {
            await ClickAsync(linkIds[i]);
            await Expect(Page.Locator($"#is-interactive-{i}")).ToHaveTextAsync("True");
            if (increment)
            {
                await ClickAsync($"increment-{i}");
                await Expect(Page.Locator($"#count-{i}")).ToHaveTextAsync("1");
            }
        }
    }

    private Task UpdateCounterAsync(int id, bool whileStreaming)
        => whileStreaming ? SendStreamingUpdateAsync($"update-counter-link-{id}") : ClickAsync($"update-counter-link-{id}");

    // Adds a Server counter, which starts a circuit, and uses it.
    private async Task StartServerCounterAsync(int id)
    {
        await ClickAsync(AddServerPrerenderedId);
        await WaitForInteractiveCounterAsync(id);

        await ClickAsync($"increment-{id}");
        await Expect(Page.Locator($"#count-{id}")).ToHaveTextAsync("1");
    }

    // Calls the counter through its .NET object reference, without waiting for the call, which fails if the counter's
    // circuit has ended.
    private Task IncrementFromJavaScriptAsync(int index)
        => Page.EvaluateAsync($"() => {{ window.incrementCounter({index}); }}");

    // A counter registers its .NET object reference for window.incrementCounter after its first interactive render, so
    // later than the page shows that it's interactive (counterInterop.js).
    private async Task WaitForCounterRegisteredAsync(int index)
    {
        await using var registered = await Page.WaitForFunctionAsync("index => window.registeredCounterCount?.() > index", index);
    }
}
