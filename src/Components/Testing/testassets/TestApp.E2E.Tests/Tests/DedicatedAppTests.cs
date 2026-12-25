// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

// Apps that only one test uses, so what the app does outside of requests belongs to that test.
public partial class DedicatedAppTests : BrowserTest
{
    [TestMethod]
    public async Task DedicatedApp_IsOnlyTheTests()
    {
        var shared = await StartAppAsync<App>();
        var dedicated = await StartAppAsync<App>(options => options.Dedicated = true);

        Assert.AreNotSame(shared, dedicated);
        Assert.AreSame(dedicated, await StartAppAsync<App>(options => options.Dedicated = true));
    }
}
