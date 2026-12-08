// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Interactive root components on a statically rendered page: they're disposed when they leave the page, and the circuit
// ends when the page has no Server components left. The browser console shows both. The test fails at the end if the
// console logged an error that the test doesn't expect.
[UITest]
[RequiresMixedRenderModes]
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
            await Expect(Page.Locator($"#is-interactive-{i}")).ToHaveTextAsync("True");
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

            await ClickAsync($"remove-counter-link-{i}");

            await BrowserConsole.WaitForMessageAsync(Disconnected);
            await BrowserConsole.AssertNoUnexpectedErrorsAsync();
            await BrowserConsole.ClearAsync();
        }
    }

    [TestMethod]
    public async Task DotNetObjectReference_CannotBeUsed_AfterCircuitShutsDown()
    {
        await GoToCountersAsync();
        await StartServerCounterAsync(0);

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

        await ClickAsync("remove-counter-link-0");
        await BrowserConsole.WaitForMessageAsync(Disconnected);
        await IncrementFromJavaScriptAsync(0);
        await BrowserConsole.WaitForErrorAsync(CircuitUnavailable);
        await BrowserConsole.ClearAsync();

        // The new counter works on a new circuit, while the old counter's reference still belongs to the old one.
        await ClickAsync(AddServerPrerenderedId);
        await Expect(Page.Locator("#is-interactive-1")).ToHaveTextAsync("True");
        await Page.EvaluateAsync("() => window.incrementCounter(1)");
        await Expect(Page.Locator("#count-1")).ToHaveTextAsync("1");
        await BrowserConsole.AssertNoUnexpectedErrorsAsync();

        await IncrementFromJavaScriptAsync(0);
        await BrowserConsole.WaitForErrorAsync(CircuitUnavailable);
    }

    private async Task GoToCountersAsync()
    {
        await Page.GotoAsync(GetScenarioUrl("/mixed-render-modes/streaming-interactivity"));
        await Expect(Page.Locator("#status")).ToHaveTextAsync("Not streaming");
    }

    private Task ClickAsync(string id) => Page.Locator($"#{id}").ClickAsync();

    // Adds a Server counter, which starts a circuit, and uses it.
    private async Task StartServerCounterAsync(int id)
    {
        await ClickAsync(AddServerPrerenderedId);
        await Expect(Page.Locator($"#is-interactive-{id}")).ToHaveTextAsync("True");

        await ClickAsync($"increment-{id}");
        await Expect(Page.Locator($"#count-{id}")).ToHaveTextAsync("1");
    }

    // Calls the counter through its .NET object reference, without waiting for the call, which fails if the counter's
    // circuit has ended.
    private Task IncrementFromJavaScriptAsync(int index)
        => Page.EvaluateAsync($"() => {{ window.incrementCounter({index}); }}");
}
