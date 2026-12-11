// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net.Http;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

// Tests that AppStartOptions.AppContextSwitches reach the app process.
[TestClass]
public partial class AppContextSwitchTests : BrowserTest
{
    private const string SwitchName = "TestApp.E2E.Tests.TestSwitch";

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task AppContextSwitch_IsSetInTheAppProcess(bool isEnabled)
    {
        var server = await StartAppAsync<App>(options => options.AppContextSwitches[SwitchName] = isEnabled);

        Assert.AreEqual(isEnabled ? "true" : "false", await GetSwitchAsync(server));
    }

    [TestMethod]
    public async Task AppContextSwitch_IsUnsetWithoutTheOption()
    {
        var server = await StartAppAsync<App>();

        Assert.AreEqual("unset", await GetSwitchAsync(server));
    }

    private static async Task<string> GetSwitchAsync(AppInstance server)
    {
        using var client = new HttpClient();
        return await client.GetStringAsync($"{server.DirectUrl}/_test/appcontext-switch/{SwitchName}");
    }
}
