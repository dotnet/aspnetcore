// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.E2E.Tests.Fixtures;
using TestApp.E2E.Tests.ServiceOverrides;

namespace TestApp.E2E.Tests.Tests;

// An app that uses WebApplication.CreateSlimBuilder, which doesn't run hosting startups. The test infrastructure joins the
// app's host when the app builds it.
[UITest]
public partial class SlimBuilderTests : BrowserTest
{
    [TestMethod]
    public async Task StartsTheApp()
    {
        var server = await StartServerAsync<SlimBuilderTestApp.Program>(TestRoot.Servers);
        var page = await OpenPageAsync(server);

        await Expect(page.Locator("#greeting")).ToHaveTextAsync("Hello, app!");
    }

    [TestMethod]
    public async Task AppliesTheServiceOverridesInOrder()
    {
        var server = await StartServerAsync<SlimBuilderTestApp.Program>(TestRoot.Servers, options =>
        {
            options.ConfigureServices<TestOverrides>(nameof(TestOverrides.AddFirstGreeting));
            options.ConfigureServices<TestOverrides>(nameof(TestOverrides.AddSecondGreeting));
        });
        var page = await OpenPageAsync(server);

        await Expect(page.Locator("#greeting")).ToHaveTextAsync("Hello, app, first, second!");
    }

    private async Task<IPage> OpenPageAsync(ServerInstance server)
    {
        var context = await NewContext(new BrowserNewContextOptions().WithServerRouting(server));
        var page = await context.NewPageAsync();
        await page.GotoAsync(server.TestUrl);
        return page;
    }
}
