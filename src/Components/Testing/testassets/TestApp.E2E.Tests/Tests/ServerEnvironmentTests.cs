// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net;
using System.Net.Http;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

// Tests of servers that run in another hosting environment than Development.
[UITest]
[ServerEnvironment("Testing")]
public partial class ServerEnvironmentTests : PageTest<App>
{
    [TestMethod]
    public async Task Server_RunsInTheEnvironmentThatTheClassDeclares()
    {
        await Page.GotoAsync("/static-info");

        await Expect(Page.GetByText("Environment: Testing")).ToBeVisibleAsync();
    }

    [TestMethod]
    [ServerEnvironment("Production")]
    public async Task MethodEnvironment_OverridesTheClasses_AndTheServerServesTheBlazorScript()
    {
        using var client = new HttpClient();
        using var script = await client.GetAsync($"{Server.AppUrl}/_framework/blazor.web.js");
        Assert.AreEqual(HttpStatusCode.OK, script.StatusCode);

        var failedRequests = new List<string>();
        Page.Response += (_, response) =>
        {
            if (response.Status >= 400)
            {
                failedRequests.Add($"{response.Status} {response.Url}");
            }
        };

        await Page.GotoAsync("/static-info");
        await Expect(Page.GetByText("Environment: Production")).ToBeVisibleAsync();

        await Page.GotoAsync("/server-counter");
        await Page.WaitForInteractiveAsync("button.btn-primary");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Click me" }).ClickAsync();
        await Expect(Page.Locator("p[role='status']")).ToHaveTextAsync("Current count: 1");
        Assert.AreEqual(0, failedRequests.Count, string.Join(Environment.NewLine, failedRequests));
    }
}
