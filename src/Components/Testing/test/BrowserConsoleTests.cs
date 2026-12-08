// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Playwright;
using Moq;

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class BrowserConsoleTests
{
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(50);

    [Theory]
    [InlineData("error", BrowserConsoleLevel.Error)]
    [InlineData("assert", BrowserConsoleLevel.Error)]
    [InlineData("warning", BrowserConsoleLevel.Warning)]
    [InlineData("log", BrowserConsoleLevel.Info)]
    [InlineData("info", BrowserConsoleLevel.Info)]
    [InlineData("debug", BrowserConsoleLevel.Verbose)]
    public async Task RecordsConsoleMessagesWithTheirLevel(string type, BrowserConsoleLevel level)
    {
        var context = new FakeContext();

        context.Log(type, "message", location: "https://app/page.js");

        var message = Assert.Single(await context.Console.GetMessagesAsync());
        Assert.Equal(level, message.Level);
        Assert.Equal(type, message.Type);
        Assert.Equal("message", message.Text);
        Assert.Equal("https://app/page.js", message.Location);
        Assert.False(message.IsUncaughtException);
    }

    [Fact]
    public async Task RecordsUncaughtExceptionsAsErrors()
    {
        var context = new FakeContext();

        context.Throw("Error: Boom", new WebErrorLocation { Url = "https://app/page.js", Line = 3, Column = 7 });

        var message = Assert.Single(await context.Console.GetMessagesAsync());
        Assert.Equal(BrowserConsoleLevel.Error, message.Level);
        Assert.True(message.IsUncaughtException);
        Assert.Equal("Error: Boom", message.Text);
        Assert.Equal("https://app/page.js:3:7", message.Location);
    }

    [Fact]
    public async Task WaitForMessageAsync_ReturnsAMessageThatWasLoggedBeforeTheWait()
    {
        var context = new FakeContext();
        context.Log("log", "Counter was disposed");

        var message = await context.Console.WaitForMessageAsync("was disposed", ShortTimeout);

        Assert.Equal("Counter was disposed", message.Text);
    }

    [Fact]
    public async Task WaitForMessageAsync_WaitsForAMessageThatIsLoggedLater()
    {
        var context = new FakeContext();

        var wait = context.Console.WaitForMessageAsync(new Regex("^Counter \\d was disposed$"));
        Assert.False(wait.IsCompleted);
        context.Log("log", "Something else");
        context.Log("log", "Counter 1 was disposed");

        Assert.Equal("Counter 1 was disposed", (await wait).Text);
    }

    [Fact]
    public async Task WaitForMessageAsync_ListsTheRecentMessagesWhenItTimesOut()
    {
        var context = new FakeContext();
        context.Log("info", "Connected");

        var exception = await Assert.ThrowsAsync<TimeoutException>(() => context.Console.WaitForMessageAsync("Disconnected", ShortTimeout));

        Assert.Contains("didn't log a message containing \"Disconnected\"", exception.Message, StringComparison.Ordinal);
        Assert.Contains("[info] Connected", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClearAsync_HidesEarlierMessagesFromReadsAndWaits()
    {
        var context = new FakeContext();
        context.Log("info", "Connection disconnected.");

        await context.Console.ClearAsync();

        Assert.Empty(await context.Console.GetMessagesAsync());
        await Assert.ThrowsAsync<TimeoutException>(() => context.Console.WaitForMessageAsync("Connection disconnected.", ShortTimeout));
        context.Log("info", "Connection disconnected.");
        await context.Console.WaitForMessageAsync("Connection disconnected.", ShortTimeout);
    }

    [Fact]
    public async Task ErrorsAreUnexpectedUnlessTheTestAllowsThem()
    {
        var context = new FakeContext();
        context.Log("error", "Failed to load resource: 404");
        context.Log("error", "Unhandled exception rendering component");
        context.Throw("TypeError: x is undefined");
        context.Log("warning", "Not an error");

        context.Console.AllowErrors("Failed to load resource");
        context.Console.AllowErrors(new Regex("^TypeError"));

        var error = Assert.Single(await context.Console.GetUnexpectedErrorsAsync());
        Assert.Equal("Unhandled exception rendering component", error.Text);
    }

    [Fact]
    public async Task WaitForErrorAsync_ExpectsEveryMatchingError()
    {
        var context = new FakeContext();
        context.Log("error", "Error: The circuit failed");

        await context.Console.WaitForErrorAsync("The circuit", ShortTimeout);
        context.Log("error", "Error: The circuit failed again");

        Assert.Empty(await context.Console.GetUnexpectedErrorsAsync());
    }

    [Fact]
    public async Task WaitForErrorAsync_DoesNotReturnMessagesThatAreNotErrors()
    {
        var context = new FakeContext();
        context.Log("info", "The circuit is fine");

        await Assert.ThrowsAsync<TimeoutException>(() => context.Console.WaitForErrorAsync("The circuit", ShortTimeout));
    }

    [Fact]
    public async Task WaitForMessageAsync_DoesNotExpectTheErrorThatItFinds()
    {
        var context = new FakeContext();
        context.Log("error", "Error: The circuit failed");

        await context.Console.WaitForMessageAsync("The circuit", ShortTimeout);

        Assert.Single(await context.Console.GetUnexpectedErrorsAsync());
    }

    [Fact]
    public async Task AssertNoUnexpectedErrorsAsync_ChecksSinceTheLastClear_TheEndOfTestCheckChecksEverything()
    {
        var context = new FakeContext();
        context.Log("error", "Before clear");
        await context.Console.ClearAsync();
        context.Log("info", "After clear");

        await context.Console.AssertNoUnexpectedErrorsAsync();
        Assert.Equal("Before clear", Assert.Single(await context.Console.GetUnexpectedErrorsAsync()).Text);

        context.Log("error", "After clear");
        var exception = await Assert.ThrowsAnyAsync<Exception>(() => context.Console.AssertNoUnexpectedErrorsAsync());
        Assert.Contains("The browser logged 1 unexpected error:", exception.Message, StringComparison.Ordinal);
        Assert.Contains("[error] After clear", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Before clear", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EndOfTestCheck_FailsAPassingTestWithUnexpectedErrors()
    {
        var context = new FakeContext();
        context.Log("error", "Unexpected");
        context.Log("error", "Expected");
        context.Console.AllowErrors("Expected");
        var output = new StringWriter();

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => ReportAsync(context.Console, testMethodPassed: true, output));

        Assert.Contains("[error] Unexpected", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("[error] Expected", exception.Message, StringComparison.Ordinal);
        Assert.Empty(output.ToString());
    }

    [Fact]
    public async Task EndOfTestCheck_OnlyReportsTheErrorsOfAFailedTest()
    {
        var context = new FakeContext();
        context.Log("error", "Unexpected");
        var output = new StringWriter();

        await ReportAsync(context.Console, testMethodPassed: false, output);

        Assert.Contains("[error] Unexpected", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EndOfTestCheck_PassesWithoutUnexpectedErrors()
    {
        var context = new FakeContext();
        context.Log("warning", "Just a warning");
        var output = new StringWriter();

        await ReportAsync(context.Console, testMethodPassed: true, output);

        Assert.Empty(output.ToString());
    }

    [Fact]
    public void GetBrowserConsole_ReturnsTheSameConsoleForAContext()
    {
        var context = new FakeContext();

        Assert.Same(context.Console, context.Object.GetBrowserConsole());
    }

    [Fact]
    public void GetBrowserConsole_ThrowsWhenTheContextAlreadyHasPages()
    {
        var context = new Mock<IBrowserContext>();
        context.SetupGet(c => c.Pages).Returns([Mock.Of<IPage>()]);

        var exception = Assert.Throws<InvalidOperationException>(() => context.Object.GetBrowserConsole());

        Assert.Contains("already has pages", exception.Message, StringComparison.Ordinal);
    }

    // What the end-of-test check does with a console's errors.
    private static async Task ReportAsync(BrowserConsole console, bool testMethodPassed, TextWriter output)
    {
        var errors = await console.GetUnexpectedErrorsAsync();
        await UnexpectedErrors.ReportAsync(errors.Count > 0 ? [BrowserConsole.FormatUnexpectedErrors(errors)] : [], testMethodPassed, output);
    }

    private sealed class FakeContext
    {
        private readonly Mock<IBrowserContext> _context = new();

        public FakeContext()
        {
            _context.SetupGet(c => c.Pages).Returns([]);
            Console = _context.Object.GetBrowserConsole();
        }

        public IBrowserContext Object => _context.Object;

        public BrowserConsole Console { get; }

        public void Log(string type, string text, string location = "")
        {
            var message = new Mock<IConsoleMessage>();
            message.SetupGet(m => m.Type).Returns(type);
            message.SetupGet(m => m.Text).Returns(text);
            message.SetupGet(m => m.Location).Returns(location);
            _context.Raise(c => c.Console += null, _context.Object, message.Object);
        }

        public void Throw(string error, WebErrorLocation location = null)
        {
            var webError = new Mock<IWebError>();
            webError.SetupGet(e => e.Error).Returns(error);
            webError.SetupGet(e => e.Location).Returns(location ?? new WebErrorLocation());
            _context.Raise(c => c.WebError += null, _context.Object, webError.Object);
        }
    }
}
