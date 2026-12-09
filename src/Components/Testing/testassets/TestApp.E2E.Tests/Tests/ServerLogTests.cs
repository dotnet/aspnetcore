// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;
using TestApp.E2E.Tests.Fixtures;

namespace TestApp.E2E.Tests.Tests;

// The test base classes start a server log for each app that a test starts. The test fails if the app logs an error for
// the test's requests that the test doesn't expect, so tests here that log errors pass only because they expect them.
[UITest]
public partial class ServerLogTests : BrowserTest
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
    public async Task ContainsWhatTheAppLoggedForTheTestsRequests()
    {
        await _page.GotoAsync($"{_server.TestUrl}/logging/Information?message=hello");

        var entry = await GetServerLog(_server).WaitForEntryAsync("Logged on request: hello");

        Assert.IsTrue(entry.IsFromTest);
        Assert.AreEqual(LogLevel.Information, entry.Level);
        Assert.AreEqual("hello", entry.Properties["Message"]);
        Assert.AreEqual(typeof(App).FullName, entry.Category);
    }

    [TestMethod]
    public async Task OtherRequestsAreOnlyInTheAppScope()
    {
        // A context that the test base classes didn't create doesn't send the test's session.
        await using var otherContext = await Browser.NewContextAsync(new BrowserNewContextOptions().WithServerRouting(_server));
        var otherPage = await otherContext.NewPageAsync();
        await otherPage.GotoAsync($"{_server.TestUrl}/logging/Information?message=other");
        await _page.GotoAsync($"{_server.TestUrl}/logging/Information?message=mine");

        var appEntries = await GetServerLog(_server, ServerLogScope.App).GetEntriesAsync();
        var testEntries = await GetServerLog(_server).GetEntriesAsync();

        var other = appEntries.Single(entry => entry.Message == "Logged on request: other");
        Assert.IsFalse(other.IsFromTest);
        Assert.IsTrue(appEntries.Single(entry => entry.Message == "Logged on request: mine").IsFromTest);
        Assert.IsFalse(testEntries.Any(entry => entry.Message == "Logged on request: other"));
        Assert.IsTrue(testEntries.Any(entry => entry.Message == "Logged on request: mine"));
    }

    [TestMethod]
    public async Task RunAndWaitForEntryAsync_SeesOnlyWhatTheAppLogsFromTheAction()
    {
        var log = GetServerLog(_server);
        await _page.GotoAsync($"{_server.TestUrl}/logging/Information?message=step 1");
        await log.WaitForEntryAsync("Logged on request: step 1");

        var entry = await log.RunAndWaitForEntryAsync(
            () => _page.GotoAsync($"{_server.TestUrl}/logging/Information?message=step 2"),
            "Logged on request: step");

        Assert.AreEqual("step 2", entry.Properties["Message"]);
    }

    [TestMethod]
    public async Task ContainsTheRequestsThatTheTestSent()
    {
        await _page.GotoAsync($"{_server.TestUrl}/static-info");

        // The hosting layer logs the request before the test infrastructure sees which test sent it.
        var finished = await GetServerLog(_server).WaitForEntryAsync(
            entry => entry.Properties.GetValueOrDefault("Path") == "/static-info" && entry.Properties.ContainsKey("StatusCode"));

        Assert.AreEqual("200", finished.Properties["StatusCode"]);
    }

    [TestMethod]
    [AllowErrors("Expected by the attribute")]
    public async Task AllowErrors_ExpectsTheAppsErrorsForTheTest()
    {
        await _page.GotoAsync($"{_server.TestUrl}/logging/Error?message=Expected by the attribute");

        var log = GetServerLog(_server);
        await log.WaitForEntryAsync("Expected by the attribute");
        await log.AssertNoUnexpectedErrorsAsync();
    }

    [TestMethod]
    public async Task WaitForErrorAsync_ExpectsTheError()
    {
        await _page.GotoAsync($"{_server.TestUrl}/logging/Critical?message=Expected by the test");

        var error = await GetServerLog(_server).WaitForErrorAsync("Expected by the test");

        Assert.AreEqual(LogLevel.Critical, error.Level);
    }

    [TestMethod]
    public async Task AssertNoUnexpectedErrorsAsync_FailsForAnErrorThatTheTestDoesNotExpect()
    {
        var log = GetServerLog(_server);
        await _page.GotoAsync($"{_server.TestUrl}/logging/Error?message=Not expected");

        var exception = await Assert.ThrowsAsync<Exception>(() => log.AssertNoUnexpectedErrorsAsync());
        StringAssert.Contains(exception.Message, "Logged on request: Not expected");

        log.AllowErrors("Not expected");
        await log.AssertNoUnexpectedErrorsAsync();
    }
}
