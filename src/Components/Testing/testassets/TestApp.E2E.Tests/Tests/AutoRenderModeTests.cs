// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;
using TestApp.E2E.Tests.Fixtures;

namespace TestApp.E2E.Tests.Tests;

// Tests for the Interactive Auto render mode support. They also detect changes to the framework behavior that the
// support depends on, such as how blazor.web.js remembers downloaded WebAssembly resources.
[UITest]
public partial class AutoRenderModeTests : BrowserTest
{
    private ServerInstance _server = null!;
    private IBrowserContext _context = null!;
    private IPage _page = null!;

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        _server = await StartServerAsync<App>(TestRoot.Servers);
        _context = await NewContext(new BrowserNewContextOptions().WithServerRouting(_server));
        _page = await _context.NewPageAsync();
    }

    [TestMethod]
    public async Task FirstVisit_UsesServer_ThenWebAssemblyOnceResourcesAreCached()
    {
        await _context.PrepareAutoRenderModeVisitAsync(_server, AutoRenderModeVisit.FirstVisit);

        await _page.GotoAsync($"{_server.TestUrl}/auto-counter");
        await Expect(_page.Locator("#renderer")).ToHaveTextAsync("Server");

        await _page.WaitForAutoRenderModeResourcesCachedAsync();
        await _page.ReloadAsync();
        await Expect(_page.Locator("#renderer")).ToHaveTextAsync("WebAssembly");
    }

    [TestMethod]
    public async Task ReturningVisit_UsesWebAssembly()
    {
        await _context.PrepareAutoRenderModeVisitAsync(_server, AutoRenderModeVisit.ReturningVisit, "/auto-counter");

        await _page.GotoAsync($"{_server.TestUrl}/auto-counter");
        await Expect(_page.Locator("#renderer")).ToHaveTextAsync("WebAssembly");
    }

    [TestMethod]
    public async Task ReturningVisit_ReusesWarmUpForTheSameServer()
    {
        await _context.PrepareAutoRenderModeVisitAsync(_server, AutoRenderModeVisit.ReturningVisit, "/auto-counter");

        // The static page can't warm up the app, so the preparation only succeeds when it reuses the earlier warm-up.
        var otherContext = await NewContext(new BrowserNewContextOptions().WithServerRouting(_server));
        await otherContext.PrepareAutoRenderModeVisitAsync(_server, AutoRenderModeVisit.ReturningVisit, "/static-info");

        var otherPage = await otherContext.NewPageAsync();
        await otherPage.GotoAsync($"{_server.TestUrl}/auto-counter");
        await Expect(otherPage.Locator("#renderer")).ToHaveTextAsync("WebAssembly");
    }

    [TestMethod]
    public async Task ReturningVisitAfterAppUpdate_UsesServer_ThenWebAssemblyOnceResourcesAreCached()
    {
        await _context.PrepareAutoRenderModeVisitAsync(_server, AutoRenderModeVisit.ReturningVisitAfterAppUpdate);

        await _page.GotoAsync($"{_server.TestUrl}/auto-counter");
        await Expect(_page.Locator("#renderer")).ToHaveTextAsync("Server");

        await _page.WaitForAutoRenderModeResourcesCachedAsync();
        await _page.ReloadAsync();
        await Expect(_page.Locator("#renderer")).ToHaveTextAsync("WebAssembly");
    }

    [TestMethod]
    public async Task FirstVisit_ForgetsResourcesCachedByAnEarlierVisit()
    {
        await _context.PrepareAutoRenderModeVisitAsync(_server, AutoRenderModeVisit.ReturningVisit, "/auto-counter");
        await _page.GotoAsync($"{_server.TestUrl}/auto-counter");
        await Expect(_page.Locator("#renderer")).ToHaveTextAsync("WebAssembly");

        await _context.PrepareAutoRenderModeVisitAsync(_server, AutoRenderModeVisit.FirstVisit);
        await _page.ReloadAsync();
        await Expect(_page.Locator("#renderer")).ToHaveTextAsync("Server");
    }

    [TestMethod]
    public async Task DownloadLock_FirstVisit_ServerStaysInteractiveWhileDownloadsAreHeld()
    {
        await _context.PrepareAutoRenderModeVisitAsync(_server, AutoRenderModeVisit.FirstVisit);
        await using var downloads = await WebAssemblyDownloadLock.CreateAsync(_page);

        await _page.GotoAsync($"{_server.TestUrl}/auto-counter");
        await downloads.WaitForDownloadRequestAsync();
        await Expect(_page.Locator("#renderer")).ToHaveTextAsync("Server");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Click me" }).ClickAsync();
        await Expect(_page.Locator("p[role='status']")).ToHaveTextAsync("Current count: 1");

        await downloads.ReleaseAsync();
        await _page.WaitForAutoRenderModeResourcesCachedAsync();
    }

    [TestMethod]
    public async Task DownloadLock_ReturningVisit_WebAssemblyStartsOnlyAfterRelease()
    {
        await _context.PrepareAutoRenderModeVisitAsync(_server, AutoRenderModeVisit.ReturningVisit, "/auto-counter");
        await using var downloads = await WebAssemblyDownloadLock.CreateAsync(_page);

        await _page.GotoAsync($"{_server.TestUrl}/auto-counter");
        await downloads.WaitForDownloadRequestAsync();

        // Auto waits for WebAssembly on a returning visit, so the page stays prerendered.
        await Expect(_page.Locator("#renderer")).ToHaveTextAsync("Static");

        await downloads.ReleaseAsync();
        await Expect(_page.Locator("#renderer")).ToHaveTextAsync("WebAssembly");
    }
}
