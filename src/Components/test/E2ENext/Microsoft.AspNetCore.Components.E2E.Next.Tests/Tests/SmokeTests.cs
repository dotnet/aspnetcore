// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.WebApp.Components;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Fixtures;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Tests;

[UITest]
public partial class SmokeTests : BrowserTest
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
    public async Task StaticPage_Renders()
    {
        await _page.GotoAsync(_server.TestUrl);

        await Expect(_page).ToHaveTitleAsync("Home");
        await Expect(_page.Locator("h1")).ToHaveTextAsync("Hello, world!");
    }

    [TestMethod]
    public async Task InteractiveServerCounter_IncrementsOnClick()
    {
        await _page.GotoAsync($"{_server.TestUrl}/counter");
        await _page.WaitForInteractiveAsync("button.btn-primary");

        await _page.GetByRole(AriaRole.Button, new() { Name = "Click me" }).ClickAsync();

        await Expect(_page.Locator("p[role='status']")).ToHaveTextAsync("Current count: 1");
    }
}
