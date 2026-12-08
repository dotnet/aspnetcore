// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

// The circuit of a page that the test disconnects, and the reconnection UI that Blazor shows meanwhile.
[UITest]
public partial class CircuitTests : PageTest<App>
{
    [TestMethod]
    public async Task GetReconnectionUI_FindsBlazorsDefaultUI()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/server-counter");
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();

        await using var disconnection = await Page.DisconnectCircuitAsync();
        await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();

        await disconnection.ReconnectAsync();
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
    }

    [TestMethod]
    public async Task GetReconnectionUI_FindsTheAppsOwnUI()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/custom-reconnection");
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();

        await using var disconnection = await Page.DisconnectCircuitAsync();
        await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();
        await Expect(Page.GetReconnectionUI()).ToHaveTextAsync("Reconnecting to the server...");

        await disconnection.ReconnectAsync();
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
    }

    [TestMethod]
    public async Task DisconnectCircuitAsync_FailsWhenThePageHasNoCircuit()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/static-info");

        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Page.DisconnectCircuitAsync(TimeSpan.FromMilliseconds(500)));
        StringAssert.Contains(exception.Message, "The page hasn't started a circuit.");
    }
}