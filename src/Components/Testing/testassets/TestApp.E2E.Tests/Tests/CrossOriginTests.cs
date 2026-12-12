// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

// The browser contexts reach the apps through the test proxy and identify the test with cookies, which don't change how
// the browser treats requests to other origins.
[TestClass]
public partial class CrossOriginTests : PageTest<App>
{
    // A page calls an API on another origin whose CORS policy allows only its own request headers, as a WebAssembly app
    // calls its API. The app's direct URL is another origin than the proxy's.
    [TestMethod]
    public async Task CallToAnotherOrigin_WorksWithTheApisCorsPolicy()
    {
        await Page.GotoAsync("/");

        var result = await Page.EvaluateAsync<string>(
            "async url => { const response = await fetch(url); return `${response.status} ${await response.text()}`; }",
            $"{App.DirectUrl}/api/ping");

        Assert.AreEqual("200 pong", result);
    }

    // Without the context's cookies, the proxy can't tell which app instance a request is for.
    [TestMethod]
    public async Task RequestWithoutTheTestCookies_GetsAnExplanation()
    {
        await Context.ClearCookiesAsync();

        var response = await Context.APIRequest.GetAsync(App.Url);

        Assert.AreEqual(400, response.Status);
        StringAssert.Contains(await response.TextAsync(), "ClearCookiesAsync");
    }
}
