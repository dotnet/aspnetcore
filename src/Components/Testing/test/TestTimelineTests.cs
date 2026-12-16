// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO.Compression;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class TestTimelineTests : IDisposable
{
    // The context started at 2026-01-02T03:04:05.000Z on the wall clock, at 500 ms on Playwright's monotonic clock.
    private const string ContextOptions = """{"version":8,"type":"context-options","origin":"library","browserName":"chromium","wallTime":1767323045000,"monotonicTime":500}""";
    private static readonly DateTimeOffset s_contextStart = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "TestTimelineTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void ReadTrace_PutsTheCallsOnTheWallClock()
    {
        var tracePath = WriteTrace(
            ContextOptions,
            """{"type":"before","callId":"call@1","startTime":1500,"class":"Frame","method":"goto","params":{"url":"/counter","timeout":30000}}""",
            // Snapshots of a call aren't calls.
            """{"type":"frame-snapshot","snapshot":{"callId":"call@1","snapshotName":"before@call@1","pageId":"page@1","frameUrl":"http://localhost/counter","html":["HTML",{},["BODY"]],"timestamp":1501}}""",
            """{"type":"after","callId":"call@1","endTime":1583.4}""",
            """{"type":"before","callId":"call@2","startTime":2000,"class":"Frame","method":"click","params":{"selector":"#increment","strict":true}}""",
            """{"type":"after","callId":"call@2","endTime":2020}""");

        var events = TestTimeline.ReadTrace(tracePath, "context-1", s_contextStart, s_contextStart);

        Assert.Equal(
            [
                new TimelineEvent(s_contextStart.AddSeconds(1), "context-1", "Frame.goto /counter (83 ms)"),
                new TimelineEvent(s_contextStart.AddSeconds(1.5), "context-1", "Frame.click #increment (20 ms)"),
            ],
            events);
    }

    [Fact]
    public void ReadTraceEvents_ReportsAFailedCallWhenItStartedAndFailed()
    {
        var events = ReadTraceEvents(
            ContextOptions,
            """{"type":"before","callId":"call@3","startTime":1500,"title":"Expect \"ToHaveTextAsync\"","class":"Frame","method":"expect","params":{"selector":"#status","expectedText":[{"string":"Done","ignoreCase":false}]}}""",
            """{"type":"log","callId":"call@3","time":1501,"message":"waiting for locator('#status')"}""",
            """{"type":"log","callId":"call@3","time":2000,"message":"  unexpected value \"Loading\""}""",
            """{"type":"after","callId":"call@3","endTime":6500,"error":{"message":"Expect failed","stack":"ExpectError: Expect failed"}}""");

        Assert.Equal(
            [
                new TimelineEvent(s_contextStart.AddSeconds(1), "context-1", "Expect \"ToHaveTextAsync\" #status expected \"Done\" started"),
                new TimelineEvent(s_contextStart.AddSeconds(6), "context-1",
                    "Expect \"ToHaveTextAsync\" #status expected \"Done\" FAILED after 5000 ms: Expect failed (last call log: unexpected value \"Loading\")"),
            ],
            events);
    }

    [Fact]
    public void ReadTraceEvents_ReportsACallThatDidNotFinish()
    {
        var events = ReadTraceEvents(
            ContextOptions,
            """{"type":"before","callId":"call@4","startTime":1500,"class":"Frame","method":"waitForSelector","params":{"selector":"#never"}}""");

        Assert.Equal([new TimelineEvent(s_contextStart.AddSeconds(1), "context-1", "Frame.waitForSelector #never (didn't finish)")], events);
    }

    [Fact]
    public void ReadTraceEvents_MovesTheTracesStartIntoWhenTheTestSawItStart()
    {
        // Playwright's coarser clock said that the trace started 16 ms before the test started it.
        var startedAfter = s_contextStart.AddMilliseconds(16);
        var events = new List<TimelineEvent>();
        TestTimeline.ReadTraceEvents(
            new StringReader(string.Join("\n",
                ContextOptions,
                """{"type":"before","callId":"call@2","startTime":1500,"class":"Frame","method":"click","params":{"selector":"#increment"}}""",
                """{"type":"after","callId":"call@2","endTime":1510}""")),
            "context-1",
            events,
            startedAfter,
            startedAfter.AddMilliseconds(4));

        Assert.Equal([new TimelineEvent(startedAfter.AddSeconds(1), "context-1", "Frame.click #increment (10 ms)")], events);
    }

    [Fact]
    public void Format_ListsTheEventsInOrderOfTimeSinceTheTestStarted()
    {
        var start = s_contextStart;
        var text = TestTimeline.Format("Tests.CounterTest.Increments", start,
        [
            new(start.AddSeconds(2.25), "console-1", "[error] Boom"),
            new(start, "test", "Started Increments"),
            new(start.AddSeconds(1.5), "server:App", "[Error] App.Category[1] Failed" + Environment.NewLine + "System.Exception: Failed"),
        ]);

        var lines = text.Split(Environment.NewLine);
        Assert.Equal("Timeline of Tests.CounterTest.Increments, in seconds since the test started at 2026-01-02T03:04:05.000Z.", lines[0]);
        Assert.Equal(
            [
                "   +0.000  test        Started Increments",
                "   +1.500  server:App  [Error] App.Category[1] Failed (more lines in the artifacts)",
                "   +2.250  console-1   [error] Boom",
            ],
            lines.SkipWhile(line => line.Length > 0).Skip(1).Where(line => line.Length > 0));
    }

    [Theory]
    [InlineData("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Information, true)]
    [InlineData("Microsoft.AspNetCore.Routing.EndpointMiddleware", LogLevel.Information, false)]
    [InlineData("Microsoft.AspNetCore.StaticAssets.StaticAssetsInvoker", LogLevel.Debug, false)]
    [InlineData("Microsoft.AspNetCore.StaticAssets.StaticAssetsInvoker", LogLevel.Warning, true)]
    [InlineData("Microsoft.AspNetCore.Routing.EndpointMiddlewareExtensions", LogLevel.Information, true)]
    public void Lists_LeavesOutTheDetailsOfRequestsBelowWarnings(string category, LogLevel level, bool expected)
    {
        var entry = new ServerLogEntry(1, DateTimeOffset.UtcNow, level, category, default, "Message", exception: null, isFromTest: true, new Dictionary<string, string>());

        Assert.Equal(expected, TestTimeline.Lists(entry));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static List<TimelineEvent> ReadTraceEvents(params string[] lines)
    {
        var events = new List<TimelineEvent>();
        TestTimeline.ReadTraceEvents(new StringReader(string.Join("\n", lines)), "context-1", events, s_contextStart, s_contextStart);
        return events;
    }

    private string WriteTrace(params string[] lines)
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "trace.zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using var writer = new StreamWriter(archive.CreateEntry("trace.trace").Open());
        writer.Write(string.Join("\n", lines));
        return path;
    }
}
