// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

// Tests of the app that PageTest<TApp> starts for each test, with the options that the test declares. The class doesn't
// use TestRoot: the base class starts the app with the factory that the test assembly shares.
[UITest]
[AppConfiguration(ClassKey, "class")]
public partial class PageTestWithAppTests : PageTest<App>
{
    private const string ClassKey = "PageTestWithAppTests:Class";
    private const string ComputedKey = "PageTestWithAppTests:Computed";
    private const string MethodKey = "PageTestWithAppTests:Method";
    private const string SwitchName = "TestApp.E2E.Tests.PageTestWithAppSwitch";

    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.Configuration[ComputedKey] = "computed";
        return Task.CompletedTask;
    }

    [TestMethod]
    public async Task Page_NavigatesWithinTheApp()
    {
        await Page.GotoAsync("/server-counter");
        await Page.WaitForBlazorReadyAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Click me" }).ClickAsync();

        await Expect(Page.Locator("p[role='status']")).ToHaveTextAsync("Current count: 1");
    }

    [TestMethod]
    [AppConfiguration(MethodKey, "method")]
    public async Task App_StartsWithTheDeclaredAndComputedOptions()
    {
        foreach (var (key, expected) in new[] { (ClassKey, "class"), (ComputedKey, "computed"), (MethodKey, "method") })
        {
            await Page.GotoAsync($"/_test/configuration/{key}");
            await Expect(Page.Locator("body")).ToHaveTextAsync(expected);
        }

        StringAssert.Contains(Options.ToString(), $"{MethodKey}=method");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [AppContextSwitch(SwitchName, FromParameter = nameof(isEnabled))]
    public async Task App_StartsWithTheOptionsOfTheDataRow(bool isEnabled)
    {
        await Page.GotoAsync($"/_test/appcontext-switch/{SwitchName}");

        await Expect(Page.Locator("body")).ToHaveTextAsync(isEnabled ? "true" : "false");
    }

    [TestMethod]
    public async Task ServerLog_ContainsWhatTheAppLoggedForTheTest()
    {
        await Page.GotoAsync("/logging/Information?message=from-page-test");

        var entry = await ServerLog.WaitForEntryAsync("Logged on request: from-page-test");
        Assert.IsTrue(entry.IsFromTest);
    }

    [TestMethod]
    public async Task NewAppContextAsync_CreatesAnotherContextForTheApp()
    {
        var otherContext = await NewAppContextAsync();
        var otherPage = await otherContext.NewPageAsync();

        await otherPage.GotoAsync("/server-counter");
        await otherPage.WaitForBlazorReadyAsync();
        await otherPage.GetByRole(AriaRole.Button, new() { Name = "Click me" }).ClickAsync();

        await Expect(otherPage.Locator("p[role='status']")).ToHaveTextAsync("Current count: 1");
    }

    // Enhanced navigation keeps the layout's elements, unless the 'ssr.disableDomPreservation' start option turns it off.
    [TestMethod]
    [BlazorStartOption("ssr.disableDomPreservation", true)]
    public async Task BlazorStartOption_AppliesToThePages()
    {
        await Page.GotoAsync("/");
        await Page.WaitForBlazorReadyAsync();
        await Page.EvaluateAsync("() => document.querySelector('nav').__originalNav = true");

        await Page.GetByRole(AriaRole.Link, new() { Name = "Static Info" }).ClickAsync();
        await Expect(Page.Locator("h1")).ToHaveTextAsync("Static Info");

        Assert.IsFalse(await Page.EvaluateAsync<bool>("() => document.querySelector('nav').__originalNav === true"));
    }
}
