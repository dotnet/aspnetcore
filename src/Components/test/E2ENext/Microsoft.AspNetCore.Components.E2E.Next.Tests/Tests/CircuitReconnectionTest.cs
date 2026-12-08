// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Reconnection of a page's circuit after its connection closes, with Server components that enhanced navigations add,
// update and remove on a statically rendered page. The test holds the reconnection, so it observes the page while it's
// disconnected, and then lets it reconnect.
[UITest]
[RequiresMixedRenderModes]
public partial class CircuitReconnectionTest : ScenarioTest
{
    private const string AddServerCounterId = "add-server-counter-prerendered-link";

    // When an enhanced navigation changes Server components while the circuit is disconnected, Blazor sends the change
    // over the closed connection and doesn't handle the rejected promise. The change still applies once the page
    // reconnects.
    private const string SendWhileDisconnectedError = "Cannot send data if the connection is not in the 'Connected' State";

    [TestMethod]
    public async Task ReconnectionUI_ShowsWhileDisconnected()
    {
        await GoToCountersAsync();
        await AddServerCounterAsync(0);

        await using var disconnection = await Page.DisconnectCircuitAsync();
        await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();

        await disconnection.ReconnectAsync();
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
        await IncrementAsync(0, expectedCount: "1");
    }

    [TestMethod]
    public async Task ReconnectionUI_ShowsOnEachReconnection_AfterEnhancedNavigation()
    {
        await GoToCountersAsync();
        await AddServerCounterAsync(0);

        await using (var disconnection = await Page.DisconnectCircuitAsync())
        {
            await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();
            await disconnection.ReconnectAsync();
        }

        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
        await IncrementAsync(0, expectedCount: "1");

        // An enhanced navigation updates the counter's parameters.
        await Page.Locator("#update-counter-link-0").ClickAsync();
        await Expect(Page.Locator("#increment-amount-0")).ToHaveTextAsync("2");

        await using (var disconnection = await Page.DisconnectCircuitAsync())
        {
            await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();
            await disconnection.ReconnectAsync();
        }

        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
        await IncrementAsync(0, expectedCount: "3");
    }

    [TestMethod]
    [AllowErrors(SendWhileDisconnectedError)]
    public async Task AddingServerComponent_WaitsUntilReconnection()
    {
        await GoToCountersAsync();
        await AddServerCounterAsync(0);
        await using var disconnection = await Page.DisconnectCircuitAsync();

        await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();
        await ClickUnderReconnectionUIAsync(AddServerCounterId);

        // The page shows the prerendered counter, which becomes interactive once the circuit is back.
        await Expect(Page.Locator("#is-interactive-1")).ToHaveTextAsync("False");

        await disconnection.ReconnectAsync();
        await Expect(Page.Locator("#is-interactive-1")).ToHaveTextAsync("True");
    }

    [TestMethod]
    [AllowErrors(SendWhileDisconnectedError)]
    public async Task UpdatingServerComponent_WaitsUntilReconnection()
    {
        await GoToCountersAsync();
        await AddServerCounterAsync(0);
        await using var disconnection = await Page.DisconnectCircuitAsync();

        await ClickUnderReconnectionUIAsync("update-counter-link-0");

        // The enhanced navigation updates the static content, whose link now leads to the next increment amount, but the
        // counter gets its new parameters only from the circuit.
        await Expect(Page.Locator("#update-counter-link-0")).ToHaveAttributeAsync("href", new Regex("IncrementAmount%22%3A3"));
        await Expect(Page.Locator("#increment-amount-0")).ToHaveTextAsync("1");

        await disconnection.ReconnectAsync();
        await Expect(Page.Locator("#increment-amount-0")).ToHaveTextAsync("2");
        await IncrementAsync(0, expectedCount: "2");
    }

    [TestMethod]
    [AllowErrors(SendWhileDisconnectedError)]
    public async Task RemovingServerComponent_WaitsUntilReconnection()
    {
        await GoToCountersAsync();
        await AddServerCounterAsync(0);
        await AddServerCounterAsync(1);
        await using var disconnection = await Page.DisconnectCircuitAsync();

        await ClickUnderReconnectionUIAsync("remove-counter-link-1");
        await Expect(Page.Locator("#remove-counter-link-1")).ToHaveCountAsync(0);

        // The counter logs when the circuit disposes it, which needs the connection.
        Assert.IsFalse((await BrowserConsole.GetMessagesAsync()).Any(message => message.Text.Contains("Counter 1 was disposed", StringComparison.Ordinal)));

        await disconnection.ReconnectAsync();
        await BrowserConsole.WaitForMessageAsync("Counter 1 was disposed");
    }

    private async Task GoToCountersAsync()
    {
        await Page.GotoAsync("/mixed-render-modes/streaming-interactivity");
        await Expect(Page.Locator("#status")).ToHaveTextAsync("Not streaming");
    }

    private async Task AddServerCounterAsync(int id)
    {
        await Page.Locator($"#{AddServerCounterId}").ClickAsync();
        await Expect(Page.Locator($"#is-interactive-{id}")).ToHaveTextAsync("True");
    }

    private async Task IncrementAsync(int id, string expectedCount)
    {
        await Page.Locator($"#increment-{id}").ClickAsync();
        await Expect(Page.Locator($"#count-{id}")).ToHaveTextAsync(expectedCount);
    }

    // The reconnection UI covers the page, so the test sends the click to the link itself.
    private Task ClickUnderReconnectionUIAsync(string id) => Page.Locator($"#{id}").DispatchEventAsync("click");
}
