// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

// The pages are prerendered, so their buttons show before Blazor handles their clicks. The tests hold what an interactive
// renderer needs, the circuit's connection or the WebAssembly runtime, to show that the waits don't finish too early.
[TestClass]
public partial class ReadinessTests : BrowserTest
{
    private static readonly TimeSpan NotReadyTimeout = TimeSpan.FromMilliseconds(500);

    private AppInstance _server = null!;
    private IPage _page = null!;

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        _server = await StartAppAsync<App>();
        var context = await NewAppContextAsync(_server);
        _page = await context.NewPageAsync();
    }

    [TestMethod]
    public async Task GotoAndWaitForBlazorReadyAsync_WaitsForThePageToBeReady()
    {
        await using var negotiation = await ResourceLock.CreateAsync(_page, new Regex("/_blazor/negotiate"));
        await Assert.ThrowsExactlyAsync<TimeoutException>(
            () => _page.GotoAndWaitForBlazorReadyAsync($"{_server.Url}/server-counter", NotReadyTimeout));

        await negotiation.ReleaseAsync();
        var response = await _page.GotoAndWaitForBlazorReadyAsync($"{_server.Url}/server-counter");
        Assert.AreEqual(200, response?.Status);
        await _page.GetByRole(AriaRole.Button, new() { Name = "Click me" }).ClickAsync();
        await Expect(_page.Locator("p[role='status']")).ToHaveTextAsync("Current count: 1");
    }

    [TestMethod]
    public async Task WaitForBlazorReadyAsync_WaitsForTheCircuit()
    {
        await using var negotiation = await ResourceLock.CreateAsync(_page, new Regex("/_blazor/negotiate"));
        await _page.GotoAsync($"{_server.Url}/server-counter");
        await negotiation.WaitForRequestAsync();

        var exception = await Assert.ThrowsExactlyAsync<TimeoutException>(() => _page.WaitForBlazorReadyAsync(NotReadyTimeout));
        StringAssert.Contains(exception.Message, "The Server component hasn't rendered interactively.");

        await negotiation.ReleaseAsync();
        await _page.WaitForBlazorReadyAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Click me" }).ClickAsync();
        await Expect(_page.Locator("p[role='status']")).ToHaveTextAsync("Current count: 1");
    }

    [TestMethod]
    public async Task WaitForBlazorReadyAsync_WaitsForTheWebAssemblyRuntime()
    {
        await using var download = await WebAssemblyDownloadLock.CreateAsync(_page);
        await _page.GotoAsync($"{_server.Url}/wasm-counter");
        await download.WaitForRequestAsync();

        var exception = await Assert.ThrowsExactlyAsync<TimeoutException>(() => _page.WaitForBlazorReadyAsync(NotReadyTimeout));
        StringAssert.Contains(exception.Message, "The WebAssembly component 'TestApp.Client.Pages.WasmCounter' hasn't rendered interactively.");

        await download.ReleaseAsync();
        await _page.WaitForBlazorReadyAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Click me" }).ClickAsync();
        await Expect(_page.Locator("p[role='status']")).ToHaveTextAsync("Current count: 1");
    }

    [TestMethod]
    public async Task WaitForBlazorReadyAsync_WaitsForBlazorToStart()
    {
        // The page has no interactive components, so only Blazor's start makes its links enhanced.
        await _page.Context.ConfigureBlazorStartAsync(new BlazorStartOptions { StartManually = true });
        await _page.GotoAsync($"{_server.Url}/static-info");

        var exception = await Assert.ThrowsExactlyAsync<TimeoutException>(() => _page.WaitForBlazorReadyAsync(NotReadyTimeout));
        StringAssert.Contains(exception.Message, "Blazor hasn't started.");

        await _page.StartBlazorAsync();
        await _page.WaitForBlazorReadyAsync();
        var navigation = await _page.RunAndWaitForBlazorNavigationAsync(
            () => _page.GetByRole(AriaRole.Link, new() { Name = "Counter", Exact = true }).ClickAsync());
        Assert.AreEqual(BlazorNavigationKind.Enhanced, navigation.Kind);
    }

    [TestMethod]
    public async Task WaitForBlazorReadyAsync_WaitsForTheJavaScriptInitializers()
    {
        // The page has no interactive components, so only the app's JavaScript initializer, which the test holds, keeps it
        // from being ready once Blazor has started.
        await using var initializer = await ResourceLock.CreateAsync(_page, new Regex(@"\.lib\.module\.js$"));
        await _page.GotoAsync($"{_server.Url}/static-info", new() { WaitUntil = WaitUntilState.Commit });
        await initializer.WaitForRequestAsync();

        var exception = await Assert.ThrowsExactlyAsync<TimeoutException>(() => _page.WaitForBlazorReadyAsync(NotReadyTimeout));
        StringAssert.Contains(exception.Message, "Blazor hasn't finished running the app's JavaScript initializers.");

        await initializer.ReleaseAsync();
        await _page.WaitForBlazorReadyAsync();
    }

    [TestMethod]
    public async Task WaitForBlazorReadyAsync_WaitsForTheCircuitToReconnect()
    {
        await _page.GotoAsync($"{_server.Url}/server-counter");
        await _page.WaitForBlazorReadyAsync();
        var button = _page.GetByRole(AriaRole.Button, new() { Name = "Click me" });
        await button.ClickAsync();
        await Expect(_page.Locator("p[role='status']")).ToHaveTextAsync("Current count: 1");

        await using var disconnection = await _page.DisconnectCircuitAsync();

        var exception = await Assert.ThrowsExactlyAsync<TimeoutException>(() => _page.WaitForBlazorReadyAsync(NotReadyTimeout));
        StringAssert.Contains(exception.Message, "The circuit is disconnected, and Blazor shows its reconnection UI");
        await Assert.ThrowsExactlyAsync<TimeoutException>(() => button.WaitForInteractiveAsync(NotReadyTimeout));

        await disconnection.ReconnectAsync();
        await button.ClickAsync();
        await Expect(_page.Locator("p[role='status']")).ToHaveTextAsync("Current count: 2");
    }

    [TestMethod]
    public async Task WaitForBlazorStartedAsync_FailsForAPageWithoutBlazor()
    {
        await _page.GotoAsync($"{_server.Url}/_test/request-host");

        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => _page.WaitForBlazorStartedAsync(NotReadyTimeout));
        StringAssert.Contains(exception.Message, "without a Blazor script");
    }

    [TestMethod]
    public async Task WaitForInteractiveAsync_WaitsOnlyForTheElementsComponent()
    {
        await using var download = await WebAssemblyDownloadLock.CreateAsync(_page);
        await _page.GotoAsync($"{_server.Url}/mixed-counters");
        await download.WaitForRequestAsync();

        var serverButton = _page.Locator("#server-counter button");
        await serverButton.WaitForInteractiveAsync();
        await serverButton.ClickAsync();
        await Expect(_page.Locator("#server-counter p[role='status']")).ToHaveTextAsync("Current count: 1");

        var webAssemblyButton = _page.Locator("#wasm-counter button");
        await Assert.ThrowsExactlyAsync<TimeoutException>(() => webAssemblyButton.WaitForInteractiveAsync(NotReadyTimeout));

        await download.ReleaseAsync();
        await webAssemblyButton.WaitForInteractiveAsync();
        await webAssemblyButton.ClickAsync();
        await Expect(_page.Locator("#wasm-counter p[role='status']")).ToHaveTextAsync("Current count: 1");
    }

    [TestMethod]
    [DataRow("server-counter")]
    [DataRow("wasm-counter")]
    public async Task RunAndWaitForBlazorEventsAsync_ReturnsTheEventsOnceThePageShowsWhatTheyRendered(string path)
    {
        await _page.GotoAndWaitForBlazorReadyAsync($"{_server.Url}/{path}");

        var events = await _page.RunAndWaitForBlazorEventsAsync(() => _page.GetByRole(AriaRole.Button, new() { Name = "Click me" }).ClickAsync());

        CollectionAssert.AreEqual(new[] { "click" }, events.ToArray());
        Assert.AreEqual("Current count: 1", await _page.Locator("p[role='status']").TextContentAsync());
    }

    [TestMethod]
    public async Task RunAndWaitForBlazorEventsAsync_ReturnsNoEventsForAnElementWithoutHandlers()
    {
        await _page.GotoAndWaitForBlazorReadyAsync($"{_server.Url}/server-counter");

        var events = await _page.RunAndWaitForBlazorEventsAsync(() => _page.Locator("p[role='status']").ClickAsync());

        Assert.IsEmpty(events);
    }

    [TestMethod]
    public async Task WaitForInteractiveRouterAsync_WaitsUntilBlazorHandlesThePagesNavigations()
    {
        await _page.GotoAndWaitForBlazorReadyAsync($"{_server.Url}/navigation-interception");
        await Assert.ThrowsExactlyAsync<TimeoutException>(() => _page.WaitForInteractiveRouterAsync(NotReadyTimeout));

        await _page.RunAndWaitForBlazorEventsAsync(
            () => _page.GetByRole(AriaRole.Button, new() { Name = "Handle navigations" }).ClickAsync());
        await _page.WaitForInteractiveRouterAsync();

        var navigation = await _page.RunAndWaitForBlazorNavigationAsync(
            () => _page.GetByRole(AriaRole.Link, new() { Name = "Next" }).ClickAsync());
        Assert.AreEqual(BlazorNavigationKind.SameDocument, navigation.Kind);
    }

    [TestMethod]
    public async Task RunAndWaitForBlazorEventsAsync_LeavesAFailedDispatchUncaught()
    {
        await _page.GotoAndWaitForBlazorReadyAsync($"{_server.Url}/server-counter");

        // Dispatches an event that fails in .NET, like one that a framework bug makes throw. Blazor doesn't handle the
        // failure, so the browser reports it as uncaught, and the wait must not hide it.
        var events = await _page.RunAndWaitForBlazorEventsAsync(() => _page.EvaluateAsync("""
            () => {
                const dispatcher = { invokeDotNetMethodAsync: () => Promise.reject(new Error('Dispatch failed on purpose')) };
                new DotNet.DotNetObject(0, dispatcher).invokeMethodAsync('DispatchEventAsync', { eventName: 'click' }, {});
            }
            """));

        CollectionAssert.AreEqual(new[] { "click" }, events.ToArray());
        var error = await _page.Context.GetBrowserConsole().WaitForErrorAsync("Dispatch failed on purpose");
        Assert.IsTrue(error.IsUncaughtException);
    }

    [TestMethod]
    public async Task RunAndWaitForBlazorNavigationAsync_WaitsForTheComponentsOfTheNewPage()
    {
        await _page.GotoAsync(_server.Url);
        await _page.WaitForBlazorReadyAsync();

        await using var negotiation = await ResourceLock.CreateAsync(_page, new Regex("/_blazor/negotiate"));
        var counterLink = _page.GetByRole(AriaRole.Link, new() { Name = "Counter", Exact = true });
        var exception = await Assert.ThrowsExactlyAsync<TimeoutException>(
            () => _page.RunAndWaitForBlazorNavigationAsync(() => counterLink.ClickAsync(), NotReadyTimeout));
        StringAssert.Contains(exception.Message, "The page that the action navigated to wasn't ready");

        await negotiation.ReleaseAsync();
        await _page.WaitForBlazorReadyAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Click me" }).ClickAsync();
        await Expect(_page.Locator("p[role='status']")).ToHaveTextAsync("Current count: 1");
    }

    [TestMethod]
    public async Task RunAndWaitForBlazorNavigationAsync_ReportsTheKindOfNavigation()
    {
        await _page.GotoAsync(_server.Url);
        await _page.WaitForBlazorReadyAsync();

        var enhanced = await _page.RunAndWaitForBlazorNavigationAsync(
            () => _page.GetByRole(AriaRole.Link, new() { Name = "Static Info" }).ClickAsync());
        var fullPageLoad = await _page.RunAndWaitForBlazorNavigationAsync(() => _page.GotoAsync($"{_server.Url}/weather"));
        var sameDocument = await _page.RunAndWaitForBlazorNavigationAsync(() => _page.EvaluateAsync("() => location.hash = 'details'"));

        Assert.AreEqual(BlazorNavigationKind.Enhanced, enhanced.Kind);
        StringAssert.EndsWith(enhanced.Url, "/static-info");
        Assert.AreEqual(BlazorNavigationKind.FullPageLoad, fullPageLoad.Kind);
        StringAssert.EndsWith(fullPageLoad.Url, "/weather");
        Assert.AreEqual(BlazorNavigationKind.SameDocument, sameDocument.Kind);
        StringAssert.EndsWith(sameDocument.Url, "/weather#details");
    }

    [TestMethod]
    public async Task RunAndWaitForBlazorNavigationAsync_WaitsForTheFullPageLoadThatAnEnhancedNavigationFallsBackTo()
    {
        await _page.GotoAsync($"{_server.Url}/static-info");
        await _page.WaitForBlazorReadyAsync();

        // The endpoint doesn't render a Blazor page, so enhanced navigation loads it in full.
        await _page.EvaluateAsync("() => document.body.insertAdjacentHTML('beforeend', '<a id=\"plain-text\" href=\"logging/Information?message=fallback\">Plain text</a>')");
        var navigation = await _page.RunAndWaitForBlazorNavigationAsync(() => _page.Locator("#plain-text").ClickAsync());

        Assert.AreEqual(BlazorNavigationKind.FullPageLoad, navigation.Kind);
        await Expect(_page.Locator("body")).ToHaveTextAsync("Logged");
    }

    [TestMethod]
    public async Task WaitForBlazorReadyAsync_IsReadyAfterALinkDownloadsAFile()
    {
        await _page.GotoAsync($"{_server.Url}/static-info");
        await _page.WaitForBlazorReadyAsync();

        // Enhanced navigation falls back to loading the link in full, which downloads the file and keeps the page.
        await _page.EvaluateAsync("() => document.body.insertAdjacentHTML('beforeend', '<a id=\"download\" href=\"download\">Download</a>')");
        var download = await _page.RunAndWaitForDownloadAsync(() => _page.Locator("#download").ClickAsync());
        Assert.AreEqual("downloaded.txt", download.SuggestedFilename);

        await _page.WaitForBlazorReadyAsync(TimeSpan.FromSeconds(5));
    }

    [TestMethod]
    public async Task RunAndWaitForBlazorNavigationAsync_ReportsAReloadAsAFullPageLoad()
    {
        await _page.GotoAsync($"{_server.Url}/static-info");
        await _page.WaitForBlazorReadyAsync();

        var navigation = await _page.RunAndWaitForBlazorNavigationAsync(
            () => _page.EvaluateAsync("() => Blazor.navigateTo(location.href, { forceLoad: true, replaceHistoryEntry: true })"));

        Assert.AreEqual(BlazorNavigationKind.FullPageLoad, navigation.Kind);
        StringAssert.EndsWith(navigation.Url, "/static-info");
    }

    [TestMethod]
    public async Task RunAndWaitForBlazorNavigationAsync_IgnoresTheUrlChangeBeforeAPageLoad()
    {
        await _page.GotoAsync($"{_server.Url}/static-info");
        await _page.WaitForBlazorReadyAsync();

        // To reload the current URL, Blazor changes the URL in the document first. Reloading a URL that downloads a file
        // keeps the document with the changed URL, as a slow page load does until the new document replaces it.
        await _page.EvaluateAsync("() => history.replaceState(null, '', 'download')");
        var exception = await Assert.ThrowsExactlyAsync<TimeoutException>(() => _page.RunAndWaitForBlazorNavigationAsync(
            () => _page.RunAndWaitForDownloadAsync(
                () => _page.EvaluateAsync("() => Blazor.navigateTo(location.href, { forceLoad: true, replaceHistoryEntry: true })")),
            NotReadyTimeout));

        StringAssert.Contains(exception.Message, "A page load started, but the browser kept the document");
    }

    [TestMethod]
    public async Task RunAndWaitForBlazorNavigationAsync_FailsWhenTheActionDoesNotNavigate()
    {
        await _page.GotoAsync($"{_server.Url}/static-info");

        var exception = await Assert.ThrowsExactlyAsync<TimeoutException>(
            () => _page.RunAndWaitForBlazorNavigationAsync(() => Task.CompletedTask, NotReadyTimeout));

        StringAssert.Contains(exception.Message, "The action didn't navigate within 0.5 seconds.");
    }

    [TestMethod]
    public async Task RunAndWaitForBlazorNavigationAsync_ListsTheFieldsThatFailValidation_WhenTheActionDoesNotNavigate()
    {
        await _page.GotoAndWaitForBlazorReadyAsync($"{_server.Url}/client-validation");

        // Blazor's client validation stops the submit of the form, whose field is empty.
        var exception = await Assert.ThrowsExactlyAsync<TimeoutException>(() => _page.RunAndWaitForBlazorNavigationAsync(
            () => _page.GetByRole(AriaRole.Button, new() { Name = "Submit" }).ClickAsync(),
            NotReadyTimeout));

        StringAssert.Contains(exception.Message, "The action didn't navigate within 0.5 seconds.");
        StringAssert.Contains(exception.Message, "input[name=\"Form.Name\"]: Name is required.");
    }
}
