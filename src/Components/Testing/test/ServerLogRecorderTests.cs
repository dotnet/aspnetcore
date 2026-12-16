// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class ServerLogRecorderTests
{
    [Fact]
    public async Task AttributesEntriesToTheTestWhoseRequestLoggedThem()
    {
        var app = new App();
        app.Recorder.SetRequestSession("request-1", "test-a");

        app.LogInRequest("request-1", "/counter", LogLevel.Information, "Handled by test A");
        app.Logger.LogInformation("Background work");

        var testA = await app.ReadAsync(after: 0, session: "test-a");
        Assert.Equal("Handled by test A", Assert.Single(testA.Entries).Message);
        Assert.True(testA.Entries[0].IsFromTest);
        Assert.Empty((await app.ReadAsync(after: 0, session: "test-b")).Entries);

        var appScope = await app.ReadAsync(after: 0, session: "test-b", scope: "app");
        Assert.Equal(["Handled by test A", "Background work"], appScope.Entries.Select(entry => entry.Message));
        Assert.All(appScope.Entries, entry => Assert.False(entry.IsFromTest));
    }

    [Fact]
    public async Task AttributesWhatTheAppLoggedBeforeItKnewTheRequestsSession()
    {
        var app = new App();

        // The hosting layer logs the start of a request before the test infrastructure's middleware sees its session.
        app.LogInRequest("request-1", "/counter", LogLevel.Information, "Request starting");
        app.Recorder.SetRequestSession("request-1", "test-a");

        Assert.True(Assert.Single((await app.ReadAsync(after: 0, session: "test-a")).Entries).IsFromTest);
    }

    [Fact]
    public async Task DoesNotRecordTheTestInfrastructuresOwnRequests()
    {
        var app = new App();

        app.LogInRequest("request-1", "/_test/log", LogLevel.Information, "Request starting");

        Assert.Empty((await app.ReadAsync(after: 0, session: "test-a", scope: "app")).Entries);
    }

    [Fact]
    public async Task AppDedicatedToATestAttributesEverythingItLogsToTheTest()
    {
        var app = new App(dedicatedTestSession: "test-a");

        app.LogInRequest("request-1", "/counter", LogLevel.Information, "Request without a session");
        app.Logger.LogError("Finalizer");

        var testA = await app.ReadAsync(after: 0, session: "test-a");
        Assert.Equal(["Request without a session", "Finalizer"], testA.Entries.Select(entry => entry.Message));
        Assert.All(testA.Entries, entry => Assert.True(entry.IsFromTest));
    }

    [Fact]
    public async Task RecordsTheEntrysEventExceptionAndProperties()
    {
        var app = new App();
        app.Recorder.SetRequestSession("request-1", "test-a");

        app.LogInRequest("request-1", "/", LogLevel.Error, "Circuit {CircuitId} failed", new EventId(7, "CircuitFailed"), new InvalidOperationException("Boom"), "abc");

        var entry = Assert.Single((await app.ReadAsync(after: 0, session: "test-a")).Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal("Test.Category", entry.Category);
        Assert.Equal(new EventId(7, "CircuitFailed"), entry.EventId);
        Assert.Equal("Circuit abc failed", entry.Message);
        Assert.Contains("System.InvalidOperationException: Boom", entry.Exception, StringComparison.Ordinal);
        Assert.Equal("abc", Assert.Single(entry.Properties).Value);
    }

    [Fact]
    public async Task RecordsWhenTheAppLoggedTheEntry()
    {
        var app = new App();
        app.Recorder.SetRequestSession("request-1", "test-a");

        var before = DateTimeOffset.UtcNow;
        app.LogInRequest("request-1", "/", LogLevel.Information, "Handled by test A");
        var after = DateTimeOffset.UtcNow;

        var entry = Assert.Single((await app.ReadAsync(after: 0, session: "test-a")).Entries);
        Assert.InRange(entry.Timestamp, before, after);
        Assert.Equal(TimeSpan.Zero, entry.Timestamp.Offset);
    }

    [Fact]
    public async Task ReadWaitsUntilTheAppLogsAnEntryForTheTest()
    {
        var app = new App();
        app.Recorder.SetRequestSession("request-1", "test-a");
        app.Recorder.SetRequestSession("request-2", "test-b");

        var read = app.ReadAsync(after: 0, session: "test-a", waitMs: 10_000);
        app.LogInRequest("request-2", "/", LogLevel.Information, "Handled by test B");
        app.LogInRequest("request-1", "/", LogLevel.Information, "Handled by test A");

        // A read that returned for test B's entry would have no entries.
        var page = await read.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal("Handled by test A", Assert.Single(page.Entries).Message);
        Assert.Equal(2, page.Next);
    }

    [Fact]
    public async Task ReadReturnsTheCursorWhenTheWaitEndsWithoutEntries()
    {
        var app = new App();
        app.Logger.LogInformation("Background work");

        var page = await app.ReadAsync(after: 0, session: "test-a", waitMs: 20);

        Assert.Empty(page.Entries);
        Assert.Equal(1, page.Next);
    }

    [Fact]
    public async Task ReadFailsForEntriesThatTheAppDropped()
    {
        var app = new App();
        for (var i = 0; i <= 100_000; i++)
        {
            app.Logger.LogInformation("Entry");
        }

        var read = await app.Recorder.ReadAsync(after: 0, "test-a", appScope: true, TimeSpan.Zero, CancellationToken.None);

        Assert.Equal(410, read.StatusCode);
    }

    private sealed class App
    {
        private readonly IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

        public App(string dedicatedTestSession = null)
        {
            Recorder = new(dedicatedTestSession);
            var provider = new ServerLogProvider(Recorder);
            provider.SetScopeProvider(_scopes);
            Logger = provider.CreateLogger("Test.Category");
        }

        public ServerLogRecorder Recorder { get; }

        public ILogger Logger { get; }

        public void LogInRequest(string requestId, string path, LogLevel level, string message, EventId eventId = default, Exception exception = null, params object[] args)
        {
            // The hosting layer starts this scope for each request.
            using (_scopes.Push(new List<KeyValuePair<string, object>> { new("RequestId", requestId), new("RequestPath", path) }))
            {
                Logger.Log(level, eventId, exception, message, args);
            }
        }

        public async Task<ServerLogPage> ReadAsync(long after, string session, string scope = "test", int waitMs = 0)
        {
            var read = await Recorder.ReadAsync(after, session, appScope: scope == "app", TimeSpan.FromMilliseconds(waitMs), CancellationToken.None);
            Assert.Equal(200, read.StatusCode);
            using var document = JsonDocument.Parse(read.Body);
            return HttpServerLogSource.Parse(document.RootElement);
        }
    }
}
