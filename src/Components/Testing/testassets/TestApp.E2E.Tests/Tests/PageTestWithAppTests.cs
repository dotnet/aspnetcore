// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

// Tests of the server that PageTest<TApp> starts for each test, with the options that the test declares and sets. The
// test assembly has no fixture that owns a server factory.
[UITest]
[ServerConfiguration(ClassKey, "class")]
public partial class PageTestWithAppTests : PageTest<App>
{
    private const string ClassKey = "PageTestWithAppTests:Class";
    private const string ConfiguredKey = "PageTestWithAppTests:Configured";
    private const string MethodKey = "PageTestWithAppTests:Method";
    private const string SwitchName = "TestApp.E2E.Tests.PageTestWithAppSwitch";

    protected override Task ConfigureServerAsync(TestOptions options)
    {
        options.Server.Configuration[ConfiguredKey] = "configured";
        return Task.CompletedTask;
    }

    [TestMethod]
    public async Task Page_NavigatesWithinTheServer()
    {
        await Page.GotoAsync("/server-counter");
        await Page.WaitForInteractiveAsync("button.btn-primary");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Click me" }).ClickAsync();

        await Expect(Page.Locator("p[role='status']")).ToHaveTextAsync("Current count: 1");
    }

    [TestMethod]
    public async Task Server_StartsWithTheOptionsThatConfigureServerAsyncSets()
    {
        await Page.GotoAsync($"/_test/configuration/{ConfiguredKey}");

        await Expect(Page.Locator("body")).ToHaveTextAsync("configured");
        Assert.AreEqual("configured", Options.Server.Configuration[ConfiguredKey]);
    }

    [TestMethod]
    [ServerConfiguration(MethodKey, "method")]
    public async Task Server_StartsWithTheDeclaredAndConfiguredOptions()
    {
        foreach (var (key, expected) in new[] { (ClassKey, "class"), (ConfiguredKey, "configured"), (MethodKey, "method") })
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
    public async Task Server_StartsWithTheOptionsOfTheDataRow(bool isEnabled)
    {
        await Page.GotoAsync($"/_test/appcontext-switch/{SwitchName}");

        await Expect(Page.Locator("body")).ToHaveTextAsync(isEnabled ? "true" : "false");
    }

    [TestMethod]
    public async Task Server_IsSharedWithTestsThatHaveTheSameOptions()
    {
        var sameOptions = await StartServerAsync<App>(options =>
        {
            options.Configuration[ClassKey] = "class";
            options.Configuration[ConfiguredKey] = "configured";
        });
        var otherOptions = await StartServerAsync<App>(options => options.Configuration[ConfiguredKey] = "other");

        Assert.AreSame(Server, sameOptions);
        Assert.AreNotSame(Server, otherOptions);
        Assert.IsFalse(Server.IsDedicated);
    }

    [TestMethod]
    [DedicatedServer]
    public async Task DedicatedServer_GivesTheTestAServerOfItsOwn()
    {
        var shared = await StartServerAsync<App>(options =>
        {
            options.Configuration[ClassKey] = "class";
            options.Configuration[ConfiguredKey] = "configured";
        });

        Assert.IsTrue(Server.IsDedicated);
        Assert.AreNotSame(shared, Server);
        await Page.GotoAsync($"/_test/configuration/{ClassKey}");
        await Expect(Page.Locator("body")).ToHaveTextAsync("class");
    }

    [TestMethod]
    public async Task NewTracedContextAsync_CreatesAnotherContextForTheServer()
    {
        var otherContext = await NewTracedContextAsync();
        var otherPage = await otherContext.NewPageAsync();

        await otherPage.GotoAsync($"/_test/configuration/{ConfiguredKey}");

        await Expect(otherPage.Locator("body")).ToHaveTextAsync("configured");
    }
}
