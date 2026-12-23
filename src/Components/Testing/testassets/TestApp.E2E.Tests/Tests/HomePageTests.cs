// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

[UITest]
public partial class HomePageTests : PageTest<App>
{
    [TestMethod]
    public async Task HomePage_DisplaysTitle()
    {
        await Page.GotoAsync("/");

        await Expect(Page).ToHaveTitleAsync("Home");
    }

    [TestMethod]
    public async Task HomePage_HasHelloWorldHeading()
    {
        await Page.GotoAsync("/");

        var heading = Page.Locator("h1");
        await Expect(heading).ToHaveTextAsync("Hello, world!");
    }

    [TestMethod]
    public async Task CounterPage_IncrementsOnClick()
    {
        await Page.GotoAsync("/counter");

        var button = Page.GetByRole(AriaRole.Button, new() { Name = "Click me" });
        await Expect(button).ToBeVisibleAsync();

        await Page.WaitForInteractiveAsync("button.btn-primary");

        await button.ClickAsync();

        var countLocator = Page.Locator("p[role='status']");
        await Expect(countLocator).ToHaveTextAsync("Current count: 1");
    }
}
