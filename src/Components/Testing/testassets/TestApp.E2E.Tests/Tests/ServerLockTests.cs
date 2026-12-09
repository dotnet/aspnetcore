// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;
using TestApp.E2E.Tests.ServiceOverrides;
using TestApp.Services;

namespace TestApp.E2E.Tests.Tests;

// Locks that a test holds on the app's code: the weather service waits for the test to release its lock, in requests
// and in circuits.
[UITest]
public partial class ServerLockTests : PageTest<App>
{
    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.ConfigureServices(static services => services.AddScoped<IWeatherService, LockableWeatherService>());
        return Task.CompletedTask;
    }

    [TestMethod]
    public async Task StreamingPage_ShowsLoadingUntilTheTestReleasesTheLock()
    {
        var weatherData = GetServerLock(LockableWeatherService.LockName);

        // The page streams the forecasts in its response, so it doesn't load until the lock is released.
        await Page.GotoAsync("/weather", new() { WaitUntil = WaitUntilState.Commit });
        await weatherData.WaitUntilReachedAsync();
        await Expect(Page.GetByText("Loading...")).ToBeVisibleAsync();

        await weatherData.ReleaseAsync();
        await Expect(Page.Locator("table.table tbody tr")).ToHaveCountAsync(2);
        await Expect(Page.Locator("table.table")).ToContainTextAsync("TestSunny");
    }

    [TestMethod]
    public async Task InteractiveServerPage_ShowsLoadingUntilTheTestReleasesTheLock()
    {
        var weatherData = GetServerLock(LockableWeatherService.LockName);
        await Page.GotoAndWaitForBlazorReadyAsync("/server-weather");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Load forecasts" }).ClickAsync();
        await weatherData.WaitUntilReachedAsync();
        await Expect(Page.GetByText("Loading...")).ToBeVisibleAsync();

        await weatherData.ReleaseAsync();
        await Expect(Page.Locator("table.table tbody tr")).ToHaveCountAsync(2);
    }

    [TestMethod]
    public async Task RunAndWaitForBlazorEventsAsync_WaitsForTheWorkThatTheHandlerAwaits()
    {
        var weatherData = GetServerLock(LockableWeatherService.LockName);
        await Page.GotoAndWaitForBlazorReadyAsync("/server-weather");

        var events = Page.RunAndWaitForBlazorEventsAsync(() => Page.GetByRole(AriaRole.Button, new() { Name = "Load forecasts" }).ClickAsync());
        await weatherData.WaitUntilReachedAsync();
        await weatherData.ReleaseAsync();

        CollectionAssert.AreEqual(new[] { "click" }, (await events).ToArray());
        Assert.AreEqual(2, await Page.Locator("table.table tbody tr").CountAsync());
    }

    [TestMethod]
    public async Task WaitUntilReachedAsync_FailsWhenTheAppDoesNotReachTheLock()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/server-weather");

        var exception = await Assert.ThrowsExactlyAsync<TimeoutException>(
            () => GetServerLock(LockableWeatherService.LockName).WaitUntilReachedAsync(TimeSpan.FromMilliseconds(200)));
        StringAssert.Contains(exception.Message, $"didn't reach the lock '{LockableWeatherService.LockName}'");
    }

    [TestMethod]
    public async Task WaitForBlazorStartedAsync_ReturnsWhileTheTestHoldsTheStreamingResponse()
    {
        var weatherData = GetServerLock(LockableWeatherService.LockName);
        await using var blazorScript = await ResourceLock.CreateAsync(Page, new Regex(@"/_framework/blazor\.web\."));
        await Page.GotoAsync("/weather", new() { WaitUntil = WaitUntilState.Commit });
        await weatherData.WaitUntilReachedAsync();
        await blazorScript.WaitForRequestAsync();

        var exception = await Assert.ThrowsExactlyAsync<TimeoutException>(() => Page.WaitForBlazorStartedAsync(TimeSpan.FromMilliseconds(500)));
        StringAssert.Contains(exception.Message, "Blazor hasn't started.");

        await blazorScript.ReleaseAsync();
        await Page.WaitForBlazorStartedAsync();

        // Blazor handles the page's links while the response streams, so the navigation keeps the document.
        var document = await Page.EvaluateAsync<double>("() => performance.timeOrigin");
        await Page.GetByRole(AriaRole.Link, new() { Name = "Counter", Exact = true }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Counter", Level = 1 })).ToBeVisibleAsync();
        Assert.AreEqual(document, await Page.EvaluateAsync<double>("() => performance.timeOrigin"));
    }
}