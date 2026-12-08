// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net.Http;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;
using TestApp.E2E.Tests.Fixtures;

namespace TestApp.E2E.Tests.Tests;

// Tests that ServerStartOptions.AppContextSwitches reach the app process.
[UITest]
public partial class AppContextSwitchTests : BrowserTest
{
    private const string SwitchName = "TestApp.E2E.Tests.TestSwitch";

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task AppContextSwitch_IsSetInTheAppProcess(bool isEnabled)
    {
        var server = await StartServerAsync<App>(TestRoot.Servers, options => options.AppContextSwitches[SwitchName] = isEnabled);

        Assert.AreEqual(isEnabled ? "true" : "false", await GetSwitchAsync(server));
    }

    [TestMethod]
    public async Task AppContextSwitch_IsUnsetWithoutTheOption()
    {
        var server = await StartServerAsync<App>(TestRoot.Servers);

        Assert.AreEqual("unset", await GetSwitchAsync(server));
    }

    private static async Task<string> GetSwitchAsync(ServerInstance server)
    {
        using var client = new HttpClient();
        return await client.GetStringAsync($"{server.AppUrl}/_test/appcontext-switch/{SwitchName}");
    }
}
