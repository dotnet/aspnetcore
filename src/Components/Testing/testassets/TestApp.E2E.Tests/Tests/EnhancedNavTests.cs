// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;
using TestApp.E2E.Tests.Fixtures;

namespace TestApp.E2E.Tests.Tests;

// Detecting enhanced navigation (DOM patching), which the readiness waits report.
[UITest]
public partial class EnhancedNavTests : BrowserTest
{
    private ServerInstance _server = null!;
    private IPage _page = null!;

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        _server = await StartServerAsync<App>(TestRoot.Servers);
        var context = await NewContext(new BrowserNewContextOptions().WithServerRouting(_server));
        _page = await context.NewPageAsync();
    }

    [TestMethod]
    public async Task NavLink_TriggersEnhancedNavigation_ToCounterPage()
    {
        await _page.GotoAsync(_server.TestUrl);
        await _page.WaitForBlazorReadyAsync();

        var enhancedNav = await _page.RunAndWaitForBlazorNavigationAsync(() => _page.GetByRole(AriaRole.Link, new() { Name = "Counter", Exact = true }).ClickAsync());
        Assert.AreEqual(BlazorNavigationKind.Enhanced, enhancedNav.Kind);

        var heading = _page.Locator("h1");
        await Expect(heading).ToHaveTextAsync("Counter");

        Assert.Contains("/counter", _page.Url);
    }

    [TestMethod]
    public async Task NavLink_TriggersEnhancedNavigation_ToWeatherPage()
    {
        await _page.GotoAsync(_server.TestUrl);
        await _page.WaitForBlazorReadyAsync();

        var enhancedNav = await _page.RunAndWaitForBlazorNavigationAsync(() => _page.GetByRole(AriaRole.Link, new() { Name = "Weather" }).ClickAsync());
        Assert.AreEqual(BlazorNavigationKind.Enhanced, enhancedNav.Kind);

        var heading = _page.Locator("h1");
        await Expect(heading).ToHaveTextAsync("Weather");

        Assert.Contains("/weather", _page.Url);
    }

    [TestMethod]
    public async Task SequentialEnhancedNav_PatchesDOMMultipleTimes()
    {
        await _page.GotoAsync(_server.TestUrl);
        await _page.WaitForBlazorReadyAsync();

        var nav1 = await _page.RunAndWaitForBlazorNavigationAsync(() => _page.GetByRole(AriaRole.Link, new() { Name = "Counter", Exact = true }).ClickAsync());
        Assert.AreEqual(BlazorNavigationKind.Enhanced, nav1.Kind);

        await Expect(_page.Locator("h1")).ToHaveTextAsync("Counter");

        var nav2 = await _page.RunAndWaitForBlazorNavigationAsync(() => _page.GetByRole(AriaRole.Link, new() { Name = "Weather" }).ClickAsync());
        Assert.AreEqual(BlazorNavigationKind.Enhanced, nav2.Kind);

        await Expect(_page.Locator("h1")).ToHaveTextAsync("Weather");

        var nav3 = await _page.RunAndWaitForBlazorNavigationAsync(() => _page.GetByRole(AriaRole.Link, new() { Name = "Home" }).ClickAsync());
        Assert.AreEqual(BlazorNavigationKind.Enhanced, nav3.Kind);

        await Expect(_page.Locator("h1")).ToHaveTextAsync("Hello, world!");
    }
}
