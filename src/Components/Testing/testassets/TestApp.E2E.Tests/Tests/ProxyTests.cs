// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

[UITest]
public partial class ProxyTests : BrowserTest
{
    // The URLs that the app generates, such as redirections, must be on the origin that the browser uses.
    [TestMethod]
    public async Task App_SeesTheProxyHost()
    {
        var app = await StartAppAsync<App>();
        var context = await NewContext(new BrowserNewContextOptions().WithServerRouting(app));

        var response = await context.APIRequest.GetAsync($"{app.Url}/_test/request-host");

        Assert.AreEqual(new Uri(app.Url).Authority, await response.TextAsync());
    }
}
