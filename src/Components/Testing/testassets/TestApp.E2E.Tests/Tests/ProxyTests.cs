// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net.Http;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;
using TestApp.E2E.Tests.Fixtures;

namespace TestApp.E2E.Tests.Tests;

[UITest]
public partial class ProxyTests : BrowserTest
{
    // The URLs that the app generates, such as redirections, must be on the origin that the browser uses.
    [TestMethod]
    public async Task App_SeesTheProxyHost()
    {
        var server = await StartServerAsync<App>(TestRoot.Servers);
        using var client = new HttpClient();
        client.DefaultRequestHeaders.Add("X-Test-Backend", server.Id);

        var host = await client.GetStringAsync($"{server.TestUrl}/_test/request-host");

        Assert.AreEqual(new Uri(server.TestUrl).Authority, host);
    }
}
