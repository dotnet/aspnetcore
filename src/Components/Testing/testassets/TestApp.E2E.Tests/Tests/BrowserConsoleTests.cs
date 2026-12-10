// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;
using TestApp.E2E.Tests.Fixtures;

namespace TestApp.E2E.Tests.Tests;

// The test base classes record the console of the contexts that they create, and fail the test at the end if the
// console logged an error that the test doesn't expect. Tests here that log errors pass only because they expect them.
[UITest]
public partial class BrowserConsoleTests : BrowserTest
{
    private ServerInstance _server = null!;
    private IBrowserContext _context = null!;
    private IPage _page = null!;

    private BrowserConsole BrowserConsole => _context.GetBrowserConsole();

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        _server = await StartServerAsync<App>(TestRoot.Servers);
        _context = await NewContext(new BrowserNewContextOptions().WithServerRouting(_server));
        _page = await _context.NewPageAsync();
        await _page.GotoAsync(_server.TestUrl);
    }

    [TestMethod]
    public async Task RecordsTheConsoleOfEveryPageInTheContext()
    {
        await _page.EvaluateAsync("() => { console.debug('debug'); console.log('log'); console.warn('warning'); }");
        var secondPage = await _context.NewPageAsync();
        await secondPage.GotoAsync(_server.TestUrl);
        await secondPage.EvaluateAsync("() => console.info('info from the second page')");

        var messages = (await BrowserConsole.GetMessagesAsync())
            .Select(message => (message.Level, message.Type, message.Text, message.Page))
            .ToArray();

        CollectionAssert.AreEqual(
            new[]
            {
                (BrowserConsoleLevel.Verbose, "debug", "debug", _page),
                (BrowserConsoleLevel.Info, "log", "log", _page),
                (BrowserConsoleLevel.Warning, "warning", "warning", _page),
                (BrowserConsoleLevel.Info, "info", "info from the second page", secondPage),
            },
            messages);
    }

    [TestMethod]
    public async Task WaitForMessageAsync_WaitsForAMessageThatThePageLogsLater()
    {
        await _page.EvaluateAsync("() => setTimeout(() => console.log('logged later'), 200)");

        var message = await BrowserConsole.WaitForMessageAsync("logged later");

        Assert.AreSame(_page, message.Page);
    }

    [TestMethod]
    public async Task RunAndWaitForMessageAsync_SeesOnlyWhatTheConsoleLogsFromTheAction()
    {
        await _page.EvaluateAsync("() => console.log('step 1')");

        var message = await BrowserConsole.RunAndWaitForMessageAsync(() => _page.EvaluateAsync("() => console.log('step 2')"), "step");

        Assert.AreEqual("step 2", message.Text);
    }

    [TestMethod]
    public async Task RunAndWaitForErrorAsync_ExpectsTheErrorFromTheAction()
    {
        await _page.EvaluateAsync("() => console.error('Failed once')");
        await BrowserConsole.WaitForErrorAsync("Failed");

        var error = await BrowserConsole.RunAndWaitForErrorAsync(() => _page.EvaluateAsync("() => console.error('Failed again')"), "Failed");

        Assert.AreEqual("Failed again", error.Text);
    }

    [TestMethod]
    public async Task RecordsUncaughtExceptionsAndFailedRequestsAsErrors()
    {
        await _page.EvaluateAsync("() => { setTimeout(() => { throw new Error('Thrown on purpose'); }); fetch('/does-not-exist'); }");

        var exception = await BrowserConsole.WaitForErrorAsync("Thrown on purpose");
        var failedRequest = await BrowserConsole.WaitForErrorAsync("404");

        Assert.IsTrue(exception.IsUncaughtException);
        Assert.AreEqual("error", failedRequest.Type);
    }

    [TestMethod]
    public async Task AssertNoUnexpectedErrorsAsync_FailsForAnErrorThatTheTestDoesNotExpect()
    {
        await _page.EvaluateAsync("() => console.error('Not expected')");

        var exception = await Assert.ThrowsAsync<Exception>(() => BrowserConsole.AssertNoUnexpectedErrorsAsync());
        StringAssert.Contains(exception.Message, "[error] Not expected");

        BrowserConsole.AllowErrors("Not expected");
        await BrowserConsole.AssertNoUnexpectedErrorsAsync();
    }

    // A browser with a visible window requests /favicon.ico for a page that doesn't declare an icon, and the app has
    // none. A headless browser doesn't, so the test requests it, which logs the same error.
    [TestMethod]
    public async Task AssertNoUnexpectedErrorsAsync_ExpectsAFailedFaviconRequest()
    {
        var error = await BrowserConsole.RunAndWaitForMessageAsync(
            () => _page.EvaluateAsync("() => fetch('/favicon.ico')"),
            "404");

        StringAssert.Contains(error.Location, "/favicon.ico");
        await BrowserConsole.AssertNoUnexpectedErrorsAsync();
    }

    [TestMethod]
    [AllowErrors("Expected by the attribute")]
    public async Task AllowErrors_ExpectsTheErrorsForTheTest()
    {
        await _page.EvaluateAsync("() => console.error('Expected by the attribute')");

        await BrowserConsole.WaitForMessageAsync("Expected by the attribute");
        await BrowserConsole.AssertNoUnexpectedErrorsAsync();
    }
}
