// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;
using TestApp.E2E.Tests.Fixtures;

namespace TestApp.E2E.Tests.Tests;

// Framework events that the app logs at the debug level, on a circuit and in the request that ends it.
[UITest]
public partial class ServerLogLevelsTests : BrowserTest
{
    [TestMethod]
    public async Task ServerLogLevels_RecordsTheDebugEventsOfACircuitForTheTest()
    {
        var server = await StartServerAsync<App>(TestRoot.Servers, options =>
            options.ServerLogLevels["Microsoft.AspNetCore.Components.Server"] = LogLevel.Debug);
        var context = await NewContext(new BrowserNewContextOptions().WithServerRouting(server));
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{server.TestUrl}/server-counter");
        await page.WaitForInteractiveAsync("button");
        var log = GetServerLog(server);

        // Leaving the page ends the circuit with a beacon that the browser sends as the page unloads. Beacons don't carry
        // the context's extra HTTP headers, so this also checks that they reach the app and count for the test.
        await page.GotoAsync("about:blank");

        var terminated = await log.WaitForEventAsync("CircuitTerminatedGracefully");
        Assert.IsTrue(terminated.IsFromTest);
        Assert.AreEqual(LogLevel.Debug, terminated.Level);
        Assert.IsTrue(terminated.Properties.ContainsKey("CircuitId"));
    }

    [TestMethod]
    public async Task WithoutServerLogLevels_TheLogHasTheAppsLevels()
    {
        var server = await StartServerAsync<App>(TestRoot.Servers);
        var context = await NewContext(new BrowserNewContextOptions().WithServerRouting(server));
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{server.TestUrl}/logging/Debug?message=debug");
        await page.GotoAsync($"{server.TestUrl}/logging/Information?message=information");

        var log = GetServerLog(server);
        await log.WaitForEntryAsync("Logged on request: information");

        Assert.IsFalse((await log.GetEntriesAsync()).Any(entry => entry.Message == "Logged on request: debug"));
    }
}
