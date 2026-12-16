// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class ServerLogTests
{
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(100);

    [Fact]
    public async Task GetEntriesAsync_ReturnsTheEntriesThatTheAppLoggedAfterTheTestStarted()
    {
        var source = new FakeSource();
        source.Log(LogLevel.Information, "Before the test");
        var log = await source.CreateLogAsync();

        source.Log(LogLevel.Information, "During the test", eventName: "SomethingHappened", properties: new() { ["Id"] = "42" });

        var entry = Assert.Single(await log.GetEntriesAsync());
        Assert.Equal("During the test", entry.Message);
        Assert.Equal("SomethingHappened", entry.EventId.Name);
        Assert.Equal("42", entry.Properties["Id"]);
        Assert.True(entry.IsFromTest);
    }

    [Fact]
    public async Task WaitForEventAsync_ReturnsAnEventThatWasLoggedBeforeTheWait()
    {
        var source = new FakeSource();
        var log = await source.CreateLogAsync();
        source.Log(LogLevel.Debug, "Terminated", eventName: "CircuitTerminatedGracefully");

        var entry = await log.WaitForEventAsync("CircuitTerminatedGracefully", ShortTimeout);

        Assert.Equal("Terminated", entry.Message);
    }

    [Fact]
    public async Task WaitForEventAsync_WaitsForAnEventThatIsLoggedLater()
    {
        var source = new FakeSource();
        var log = await source.CreateLogAsync();

        var wait = log.WaitForEventAsync("CircuitTerminatedGracefully");
        Assert.False(wait.IsCompleted);
        source.Log(LogLevel.Debug, "Something else", eventName: "Other");
        source.Log(LogLevel.Debug, "Terminated", eventName: "CircuitTerminatedGracefully");

        Assert.Equal("Terminated", (await wait).Message);
    }

    [Fact]
    public async Task WaitForEntryAsync_ListsTheRecentEntriesWhenItTimesOut()
    {
        var source = new FakeSource();
        var log = await source.CreateLogAsync();
        source.Log(LogLevel.Information, "Connected");

        var exception = await Assert.ThrowsAsync<TimeoutException>(() => log.WaitForEntryAsync("Disconnected", ShortTimeout));

        Assert.Contains("didn't log an entry containing \"Disconnected\"", exception.Message, StringComparison.Ordinal);
        Assert.Contains("[Information] Test.Category[0] Connected", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClearAsync_HidesEarlierEntriesFromReadsAndWaits()
    {
        var source = new FakeSource();
        var log = await source.CreateLogAsync();
        source.Log(LogLevel.Information, "Disconnected");

        await log.ClearAsync();

        Assert.Empty(await log.GetEntriesAsync());
        await Assert.ThrowsAsync<TimeoutException>(() => log.WaitForEntryAsync("Disconnected", ShortTimeout));
    }

    [Fact]
    public async Task ErrorsForTheTestAreUnexpectedUnlessTheTestAllowsThem()
    {
        var source = new FakeSource();
        var log = await source.CreateLogAsync();
        source.Log(LogLevel.Error, "Unhandled exception in circuit", exception: "System.InvalidOperationException: Boom");
        source.Log(LogLevel.Critical, "Expected failure");
        source.Log(LogLevel.Error, "Another test's error", isFromTest: false);
        source.Log(LogLevel.Warning, "Not an error");

        log.AllowErrors("Expected failure");

        var error = Assert.Single(await log.GetUnexpectedErrorsAsync());
        Assert.Equal("Unhandled exception in circuit", error.Message);
        log.AllowErrors("InvalidOperationException");
        Assert.Empty(await log.GetUnexpectedErrorsAsync());
    }

    [Fact]
    public async Task WaitForErrorAsync_ExpectsEveryMatchingError()
    {
        var source = new FakeSource();
        var log = await source.CreateLogAsync();
        source.Log(LogLevel.Error, "The circuit failed");

        await log.WaitForErrorAsync("The circuit", ShortTimeout);
        source.Log(LogLevel.Error, "The circuit failed again");

        Assert.Empty(await log.GetUnexpectedErrorsAsync());
    }

    [Fact]
    public async Task RegexOverloads_MatchTheMessageOrTheException()
    {
        var source = new FakeSource();
        var log = await source.CreateLogAsync();
        source.Log(LogLevel.Information, "Order 42 shipped");
        source.Log(LogLevel.Error, "The request failed", exception: "System.TimeoutException: The payment gateway timed out");

        Assert.Equal("Order 42 shipped", (await log.WaitForEntryAsync(new Regex(@"Order \d+ shipped"), ShortTimeout)).Message);
        Assert.Equal("The request failed", (await log.WaitForErrorAsync(new Regex("gateway timed? out"), ShortTimeout)).Message);
        var entry = await log.RunAndWaitForEntryAsync(
            () =>
            {
                source.Log(LogLevel.Information, "Order 43 shipped");
                return Task.CompletedTask;
            },
            new Regex(@"Order \d+ shipped"),
            ShortTimeout);

        Assert.Equal("Order 43 shipped", entry.Message);
        Assert.Empty(await log.GetUnexpectedErrorsAsync());
    }

    [Fact]
    public async Task AllowErrors_WithARegex_ExpectsTheMatchingErrors()
    {
        var source = new FakeSource();
        var log = await source.CreateLogAsync();
        log.AllowErrors(new Regex("^Expected"));
        source.Log(LogLevel.Error, "Expected failure");
        source.Log(LogLevel.Error, "Not Expected failure");

        Assert.Equal("Not Expected failure", Assert.Single(await log.GetUnexpectedErrorsAsync()).Message);
    }
    [Fact]
    public async Task WaitForEntryAsync_DoesNotExpectTheErrorThatItFinds()
    {
        var source = new FakeSource();
        var log = await source.CreateLogAsync();
        source.Log(LogLevel.Error, "The circuit failed");

        await log.WaitForEntryAsync("The circuit", ShortTimeout);

        Assert.Single(await log.GetUnexpectedErrorsAsync());
    }

    [Fact]
    public async Task AssertNoUnexpectedErrorsAsync_ChecksSinceTheLastClear_TheEndOfTestCheckChecksEverything()
    {
        var source = new FakeSource();
        var log = await source.CreateLogAsync();
        source.Log(LogLevel.Error, "Before clear");
        await log.ClearAsync();
        source.Log(LogLevel.Information, "After clear");

        await log.AssertNoUnexpectedErrorsAsync();
        Assert.Equal("Before clear", Assert.Single(await log.GetUnexpectedErrorsAsync()).Message);

        source.Log(LogLevel.Error, "After clear");
        var exception = await Assert.ThrowsAnyAsync<Exception>(() => log.AssertNoUnexpectedErrorsAsync());
        Assert.Contains("The app 'TestApp' logged 1 unexpected error for the test:", exception.Message, StringComparison.Ordinal);
        Assert.Contains("[Error] Test.Category[0] After clear", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Before clear", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnexpectedErrors_FailAPassingTest_AndAreOnlyWrittenForAFailedTest()
    {
        var output = new StringWriter();

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => UnexpectedErrors.ReportAsync([Report("browser errors"), Report("server errors")], testMethodPassed: true, output));
        await UnexpectedErrors.ReportAsync([Report("server errors")], testMethodPassed: false, output);
        await UnexpectedErrors.ReportAsync([], testMethodPassed: true, output);

        Assert.Equal($"browser errors{Environment.NewLine}{Environment.NewLine}server errors", exception.Message);
        Assert.Equal($"server errors{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void UnexpectedErrors_AreSummarizedByTheirFirstLines()
    {
        string[] errors =
        [
            "[Error] Test.Category[0] The request failed.\n    System.InvalidOperationException: The session cannot be established.\n       at Test.Run()\n    --- End of stack trace from previous location ---",
            "[error] " + new string('x', 400),
            .. Enumerable.Range(1, 5).Select(i => $"[error] Error {i}"),
        ];

        var summary = UnexpectedErrors.Summarize("The app 'TestApp'", errors);

        Assert.Equal(
            [
                "The app 'TestApp' also logged 7 unexpected errors during the test:",
                "  [Error] Test.Category[0] The request failed.",
                "    System.InvalidOperationException: The session cannot be established.",
                "  [error] " + new string('x', 292) + "...",
                "  [error] Error 1",
                "  [error] Error 2",
                "  [error] Error 3",
                "  ... and 2 more",
            ],
            summary.Split(Environment.NewLine));
    }

    private static UnexpectedErrorsReport Report(string text) => new(text, text);

    // Stands in for the app: it answers reads like ServerLogRecorder, including waits that end when the app logs.
    private sealed class FakeSource : IServerLogSource
    {
        private readonly object _lock = new();
        private readonly List<(ServerLogEntry Entry, bool IsFromTest)> _entries = new();
        private TaskCompletionSource _logged = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string AppName => "TestApp";

        public async Task<ServerLog> CreateLogAsync(ServerLogScope scope = ServerLogScope.Test)
            => new(this, "session", scope, await GetCursorAsync(CancellationToken.None));

        public void Log(
            LogLevel level,
            string message,
            string eventName = null,
            string exception = null,
            bool isFromTest = true,
            Dictionary<string, string> properties = null)
        {
            TaskCompletionSource logged;
            lock (_lock)
            {
                var entry = new ServerLogEntry(
                    _entries.Count + 1,
                    DateTimeOffset.UtcNow,
                    level,
                    "Test.Category",
                    new EventId(0, eventName),
                    message,
                    exception,
                    isFromTest,
                    properties ?? new Dictionary<string, string>());
                _entries.Add((entry, isFromTest));
                logged = _logged;
                _logged = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            logged.TrySetResult();
        }

        public Task<long> GetCursorAsync(CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                return Task.FromResult((long)_entries.Count);
            }
        }

        public async Task<ServerLogPage> ReadAsync(long after, string session, ServerLogScope scope, TimeSpan wait, CancellationToken cancellationToken)
        {
            var deadline = DateTime.UtcNow + wait;
            while (true)
            {
                Task logged;
                List<ServerLogEntry> matches;
                long next;
                lock (_lock)
                {
                    matches = _entries
                        .Skip((int)after)
                        .Where(entry => scope is ServerLogScope.App || entry.IsFromTest)
                        .Select(entry => entry.Entry)
                        .ToList();
                    next = _entries.Count;
                    logged = _logged.Task;
                }

                var remaining = deadline - DateTime.UtcNow;
                if (matches.Count > 0 || remaining <= TimeSpan.Zero)
                {
                    return new ServerLogPage(next, matches);
                }

                try
                {
                    await logged.WaitAsync(remaining, cancellationToken);
                }
                catch (TimeoutException)
                {
                }

                after = next;
            }
        }
    }
}
