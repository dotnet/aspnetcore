// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// A circuit ends gracefully when its page unloads: the browser sends a beacon that tells the server to end the circuit
// right away, instead of keeping it for a reconnection. The server logs that at the debug level.
[UITest]
[RequiresCircuit]
[ServerLogLevel("Microsoft.AspNetCore.Components.Server", LogLevel.Debug)]
public partial class CircuitGracefulTerminationTest : ScenarioTest
{
    private const string TerminatedGracefully = "CircuitTerminatedGracefully";
    private const string DisconnectedPermanently = "CircuitDisconnectedPermanently";

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("circuit/graceful-termination");
        await Expect(Page.Locator("h1")).ToHaveTextAsync("Graceful Termination");
    }

    [TestMethod]
    public async Task ReloadingThePage_GracefullyDisconnects_TheCurrentCircuit()
    {
        await Page.ReloadAsync();

        await ExpectGracefulTerminationAsync();
    }

    [TestMethod]
    public async Task ClosingThePage_GracefullyDisconnects_TheCurrentCircuit()
    {
        await Page.CloseAsync(new() { RunBeforeUnload = true });

        await ExpectGracefulTerminationAsync();
    }

    [TestMethod]
    public async Task NavigatingAwayFromThePage_GracefullyDisconnects_TheCurrentCircuit()
    {
        await Page.GotoAsync("about:blank");

        await ExpectGracefulTerminationAsync();
    }

    [TestMethod]
    public async Task NavigatingToProtocolLink_DoesNotGracefullyDisconnect_TheCurrentCircuit()
    {
        await Page.Locator("#mailto-link").ClickAsync();

        await ExpectCircuitStillConnectedAsync();
    }

    [TestMethod]
    public async Task DownloadAction_DoesNotGracefullyDisconnect_TheCurrentCircuit()
    {
        await Page.RunAndWaitForDownloadAsync(() => Page.Locator("#download-link").ClickAsync());

        await ExpectCircuitStillConnectedAsync();
    }

    [TestMethod]
    public async Task DownloadHref_DoesNotGracefullyDisconnect_TheCurrentCircuit()
    {
        await Page.RunAndWaitForDownloadAsync(() => Page.Locator("#download-href").ClickAsync());

        await ExpectCircuitStillConnectedAsync();
    }

    private async Task ExpectGracefulTerminationAsync()
    {
        await ServerLog.WaitForEventAsync(TerminatedGracefully);
        await ServerLog.WaitForEventAsync(DisconnectedPermanently);
    }

    // The page still works through its circuit, which it couldn't if it had unloaded and sent the beacon. Everything the
    // server logged for the test before it handled the click is in the log.
    private async Task ExpectCircuitStillConnectedAsync()
    {
        await Page.Locator("#click").ClickAsync();
        await Expect(Page.Locator("#clicks")).ToHaveTextAsync("1");

        var terminations = (await ServerLog.GetEntriesAsync())
            .Where(entry => entry.EventId.Name is TerminatedGracefully or DisconnectedPermanently)
            .ToArray();
        Assert.IsEmpty(terminations, string.Join(Environment.NewLine, terminations.Select(entry => entry.ToString())));
    }
}
