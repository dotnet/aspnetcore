// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

// Tests of an app that calls another app that the test started, as a front end calls its backend API: the backend knows
// the test of the calls, so the test can hold the backend's code. The backend reports the test session of the calls.
public partial class OutgoingCallTests : PageTest<App>
{
    private AppInstance _backend = null!;

    protected override async Task ConfigureAppAsync(TestOptions options)
    {
        _backend = await StartAppAsync<App>();
        options.App.Configuration["Backend:Url"] = _backend.DirectUrl;
        options.App.Configuration["services:backend:http:0"] = _backend.DirectUrl;
    }

    [TestMethod]
    public async Task CallsFromARequest_CarryTheTest()
    {
        await Page.GotoAsync("/call-backend");

        await Expect(Page.Locator("body")).ToHaveTextAsync(TestSessionId);
    }

    // The app calls the backend by a service discovery name, which a handler of the client resolves to the backend's
    // address on this machine.
    [TestMethod]
    public async Task CallsToAServiceDiscoveryName_CarryTheTest()
    {
        await Page.GotoAsync("/call-backend-by-name");

        await Expect(Page.Locator("body")).ToHaveTextAsync(TestSessionId);
    }

    [TestMethod]
    public async Task CallsFromACircuit_CarryTheTest()
    {
        await Page.GotoAsync("/backend-call");
        var button = Page.GetByRole(AriaRole.Button, new() { Name = "Call the backend" });
        await button.WaitForInteractiveAsync();

        await button.ClickAsync();

        await Expect(Page.GetByRole(AriaRole.Status)).ToHaveTextAsync(TestSessionId);
    }
}
