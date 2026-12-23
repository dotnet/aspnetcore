// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;
using TestApp.E2E.Tests.ServiceOverrides;

namespace TestApp.E2E.Tests.Tests;

// Tests that run against the app with the FakeWeather service override.
[UITest]
public partial class WeatherServiceOverrideTests : PageTest<App>
{
    protected override Task ConfigureServerAsync(TestOptions options)
    {
        options.Server.ConfigureServices<TestOverrides>(nameof(TestOverrides.FakeWeather));
        return Task.CompletedTask;
    }

    [TestMethod]
    public async Task WeatherPage_ShowsFakeData()
    {
        await Page.GotoAsync("/weather");

        var table = Page.Locator("table.table");
        await Expect(table).ToBeVisibleAsync();

        var summaryCell = table.Locator("td", new() { HasText = "TestWeather" });
        await Expect(summaryCell).ToBeVisibleAsync();

        var tempCell = table.Locator("td", new() { HasText = "42" });
        await Expect(tempCell).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task WeatherPage_ShowsExactlyOneRow()
    {
        await Page.GotoAsync("/weather");

        var table = Page.Locator("table.table");
        await Expect(table).ToBeVisibleAsync();

        var rows = table.Locator("tbody tr");
        await Expect(rows).ToHaveCountAsync(1);
    }
}
