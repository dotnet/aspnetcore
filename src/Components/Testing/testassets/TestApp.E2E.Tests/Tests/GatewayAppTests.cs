// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace TestApp.E2E.Tests.Tests;

// A standalone WebAssembly app that the Blazor gateway runs, as apps made from the template are. The test project
// references it with E2EAppMode=publish, so the test infrastructure starts the gateway from the app's published output.
// In build mode, 'dotnet run' starts the gateway through the gateway package's targets.
[TestClass]
public partial class GatewayAppTests : PageTest<GatewayTestApp.App>
{
    [TestMethod]
    public async Task ServesTheAppThroughTheGateway()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/");

        await Expect(Page.Locator("h1")).ToHaveTextAsync("Hello from a standalone app");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Click me" }).ClickAsync();
        await Expect(Page.Locator("#count")).ToHaveTextAsync("1");
    }

    // 'dotnet run' gives the gateway development logging filters, which leave out the requests that it handles.
    [TestMethod]
    [ServerLogLevel("Microsoft.AspNetCore.Hosting", LogLevel.Information)]
    public async Task RecordsTheGatewaysServerLog()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/");

        var entry = await ServerLog.WaitForEntryAsync("Request finished");
        Assert.IsTrue(entry.IsFromTest);
    }
}
