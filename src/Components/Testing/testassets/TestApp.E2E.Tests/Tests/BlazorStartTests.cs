// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;
using TestApp.E2E.Tests.Fixtures;

namespace TestApp.E2E.Tests.Tests;

[UITest]
public partial class BlazorStartTests : BrowserTest
{
    private ServerInstance _server = null!;
    private IBrowserContext _context = null!;

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        _server = await StartServerAsync<App>(TestRoot.Servers);
        _context = await NewContext(new BrowserNewContextOptions().WithServerRouting(_server));
    }

    // Enhanced navigation keeps the layout's elements. The 'ssr.disableDomPreservation' start option turns it off, so a
    // link loads a new document instead.
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ConfigureBlazorStart_PassesTheOptionsToBlazorStart(bool disableDomPreservation)
    {
        await _context.ConfigureBlazorStartAsync(new JsonObject
        {
            ["ssr"] = new JsonObject { ["disableDomPreservation"] = disableDomPreservation },
        });
        var page = await _context.NewPageAsync();
        await page.GotoAsync(_server.TestUrl);
        await page.WaitForBlazorReadyAsync();
        await page.EvaluateAsync("() => document.querySelector('nav').__originalNav = true");

        await page.GetByRole(AriaRole.Link, new() { Name = "Static Info" }).ClickAsync();
        await Expect(page.Locator("h1")).ToHaveTextAsync("Static Info");

        Assert.AreEqual(!disableDomPreservation, await page.EvaluateAsync<bool>("() => document.querySelector('nav').__originalNav === true"));
    }

    [TestMethod]
    public async Task StartBlazorAsync_StartsBlazorOnlyWhenTheTestDoes()
    {
        await _context.ConfigureBlazorStartAsync(startManually: true);
        var page = await _context.NewPageAsync();
        await page.GotoAsync($"{_server.TestUrl}/server-counter");

        // Blazor handles events only once it has started.
        var button = page.GetByRole(AriaRole.Button, new() { Name = "Click me" });
        var exception = await Assert.ThrowsExactlyAsync<TimeoutException>(() => button.WaitForInteractiveAsync(TimeSpan.FromMilliseconds(500)));
        StringAssert.Contains(exception.Message, "Blazor hasn't started.");

        await page.StartBlazorAsync();
        await button.WaitForInteractiveAsync();
        await button.ClickAsync();
        await Expect(page.Locator("p[role='status']")).ToHaveTextAsync("Current count: 1");
    }

    [TestMethod]
    public async Task ConfigureBlazorStart_CalledTwice_FailsClearly()
    {
        await _context.ConfigureBlazorStartAsync();

        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => _context.ConfigureBlazorStartAsync());

        StringAssert.Contains(exception.Message, "already configured");
    }
}
