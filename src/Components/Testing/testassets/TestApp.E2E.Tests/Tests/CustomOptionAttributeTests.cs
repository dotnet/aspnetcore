// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;
using TestApp.E2E.Tests.ServiceOverrides;

namespace TestApp.E2E.Tests.Tests;

// Tests of a server with two service overrides, one that a custom option attribute declares and one that
// ConfigureServerAsync adds.
[UITest]
[FakeWeather]
public partial class CustomOptionAttributeTests : PageTest<App>
{
    protected override Task ConfigureServerAsync(TestOptions options)
    {
        options.Server.ConfigureServices(TestOverrides.AddResponseHeader);
        return Task.CompletedTask;
    }

    [TestMethod]
    public async Task Server_AppliesTheOverridesOfTheAttributeAndOfConfigureServerAsync()
    {
        var response = await Page.GotoAsync("/weather");

        Assert.AreEqual("applied", await response!.HeaderValueAsync(TestOverrides.ResponseHeader));
        await Expect(Page.Locator("table.table td", new() { HasText = "TestWeather" })).ToBeVisibleAsync();
    }

    // The recipe for an option that is code: an attribute named after what the test gets.
    private sealed class FakeWeatherAttribute : TestOptionAttribute
    {
        public override void Apply(TestOptions options, UITestCase testCase)
            => options.Server.ConfigureServices(TestOverrides.FakeWeather);
    }
}
