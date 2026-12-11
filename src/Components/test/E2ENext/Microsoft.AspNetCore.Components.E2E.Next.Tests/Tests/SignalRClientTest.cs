// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// The SignalR client on WebAssembly connects to a hub on another origin, with long polling and with WebSockets (the
/// Selenium suite's SignalRClientTest).
/// </summary>
[TestClass]
[RequiresWebAssembly]
public partial class SignalRClientTest : ApiOriginScenarioTest
{
    [TestMethod]
    public Task SignalRClientWorksWithLongPolling() => ConnectAndEchoAsync("LongPolling");

    [TestMethod]
    public Task SignalRClientWorksWithWebSockets() => ConnectAndEchoAsync("WebSockets");

    // Browsers don't let scripts set User-Agent, so the client sends its own in X-SignalR-User-Agent.
    [TestMethod]
    public async Task SignalRClientSendsUserAgent()
    {
        await ConnectAndEchoAsync("LongPolling");

        await Page.Locator("#hub-useragent").ClickAsync();

        await Expect(Page.Locator("#useragent")).ToHaveTextAsync(new Regex("^Microsoft SignalR/"));
    }

    private async Task ConnectAndEchoAsync(string transport)
    {
        await NavigateToScenarioAsync("signalr-client");
        await Page.Locator("#hub-url").FillAsync(ApiOriginUrl + "chathub");
        await Page.Locator("#transport-type").SelectOptionAsync(transport);
        await Page.Locator("#hub-connect").ClickAsync();

        await Expect(Page.Locator("#messages li")).ToHaveTextAsync([$"SignalR Client: Echo {transport}"]);
    }
}
