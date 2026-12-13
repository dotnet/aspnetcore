// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SlimBuilderTestApp;

namespace TestApp.E2E.Tests.Tests;

// An app that uses WebApplication.CreateSlimBuilder, which doesn't run hosting startups. The test infrastructure joins the
// app's host when the app builds it.
[TestClass]
public partial class SlimBuilderTests : BrowserTest
{
    [TestMethod]
    public async Task StartsTheApp_AndRecordsItsServerLog()
    {
        var app = await StartAppAsync<SlimBuilderTestApp.Program>();
        var page = await OpenPageAsync(app);

        await Expect(page.Locator("#greeting")).ToHaveTextAsync("Hello, app!");
        var entry = await GetServerLog(app).WaitForEntryAsync("Greeting app.");
        Assert.IsTrue(entry.IsFromTest);
    }

    [TestMethod]
    public async Task AppliesTheTestsServiceOverrides()
    {
        var app = await StartAppAsync<SlimBuilderTestApp.Program>(
            options => options.ConfigureTestServices(static services => services.AddSingleton<Greeting, TestGreeting>()));
        var page = await OpenPageAsync(app);

        await Expect(page.Locator("#greeting")).ToHaveTextAsync("Hello, test!");
    }

    private async Task<IPage> OpenPageAsync(AppInstance app)
    {
        var context = await NewAppContextAsync(app);
        var page = await context.NewPageAsync();
        await page.GotoAsync(app.Url);
        return page;
    }

    private sealed class TestGreeting : Greeting
    {
        public override string Name => "test";
    }
}
