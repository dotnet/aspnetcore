// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;
using TestApp.E2E.Tests.ServiceOverrides;

namespace TestApp.E2E.Tests.Tests;

// Tests of an app with two service overrides, one that a class attribute declares and one that ConfigureAppAsync adds.
[UITest]
[ServiceOverride(typeof(TestOverrides), nameof(TestOverrides.FakeWeather))]
public partial class ServiceOverrideAttributeTests : PageTest<App>
{
    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.ConfigureServices(TestOverrides.AddResponseHeader);
        return Task.CompletedTask;
    }

    [TestMethod]
    public async Task App_AppliesTheOverridesOfTheAttributeAndOfConfigureAppAsync()
    {
        var response = await Page.GotoAsync("/weather");

        Assert.AreEqual("applied", await response!.HeaderValueAsync(TestOverrides.ResponseHeader));
        await Expect(Page.Locator("table.table td", new() { HasText = "TestWeather" })).ToBeVisibleAsync();
    }
}
