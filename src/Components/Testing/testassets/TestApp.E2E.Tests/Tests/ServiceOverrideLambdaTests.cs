// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;
using TestApp.E2E.Tests.ServiceOverrides;
using TestApp.Services;

namespace TestApp.E2E.Tests.Tests;

// Tests of an app whose services the test overrides with a lambda, which runs in the app's process.
[UITest]
public partial class ServiceOverrideLambdaTests : PageTest<App>
{
    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.ConfigureServices(static services => services.AddSingleton<IWeatherService, FakeWeatherService>());
        return Task.CompletedTask;
    }

    [TestMethod]
    public async Task WeatherPage_ShowsTheDataOfTheOverride()
    {
        await Page.GotoAsync("/weather");

        await Expect(Page.Locator("table.table td", new() { HasText = "TestWeather" })).ToBeVisibleAsync();
    }
}
