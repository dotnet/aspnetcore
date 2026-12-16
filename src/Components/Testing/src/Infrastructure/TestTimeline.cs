// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

// Something that happened during a test, for the timeline of a failed test. The source says who recorded it.
internal readonly record struct TimelineEvent(DateTimeOffset Time, string Source, string Text);

// The timeline of a failed test (timeline.txt): what the test infrastructure, the browser contexts' Playwright calls
// and consoles, and the apps' logs for the test recorded, in order of time.
internal static class TestTimeline
{
    internal const string FileName = "timeline.txt";

    private const int MaxTextLength = 300;

    // The categories whose information only repeats what the request lines of the server log say: which endpoint and
    // which static file served a request.
    private static readonly string[] s_requestDetailCategories =
    [
        "Microsoft.AspNetCore.Routing.EndpointMiddleware",
        "Microsoft.AspNetCore.StaticAssets.",
        "Microsoft.AspNetCore.StaticFiles.",
    ];

    // Whether the timeline lists an entry of the server log. It leaves out the details of requests below warnings, which
    // the server log keeps.
    internal static bool Lists(ServerLogEntry entry)
        => entry.Level >= LogLevel.Warning ||
            !s_requestDetailCategories.Any(category => category.EndsWith('.')
                ? entry.Category.StartsWith(category, StringComparison.Ordinal)
                : entry.Category == category);

    // Formats a time as UTC with milliseconds, like 2026-01-02T03:04:05.678Z, which sorts as text.
    internal static string FormatTime(DateTimeOffset time)
        => time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    internal static string Format(string testName, DateTimeOffset start, IEnumerable<TimelineEvent> events)
    {
        // Ordered by time, and by the order of recording for the same time.
        var ordered = events.Select((timelineEvent, index) => (timelineEvent, index))
            .OrderBy(item => item.timelineEvent.Time)
            .ThenBy(item => item.index)
            .Select(item => item.timelineEvent)
            .ToList();
        var sourceWidth = ordered.Count == 0 ? 0 : ordered.Max(timelineEvent => timelineEvent.Source.Length);

        var builder = new StringBuilder();
        builder.AppendLine(CultureInfo.InvariantCulture, $"Timeline of {testName}, in seconds since the test started at {FormatTime(start)}.");
        builder.AppendLine("Sources: test = the test infrastructure, context-N = the Playwright calls in the test's Nth browser context (from its trace),");
        builder.AppendLine("console-N = that context's console, server:<app> = what the app logged for the test, without the details of its requests");
        builder.AppendLine("(see the app's server log). See failure.json for the artifacts.");
        builder.AppendLine();
        foreach (var timelineEvent in ordered)
        {
            var seconds = (timelineEvent.Time - start).TotalSeconds;
            builder.Append(CultureInfo.InvariantCulture, $"{seconds,9:+0.000;-0.000}  ")
                .Append(timelineEvent.Source.PadRight(sourceWidth))
                .Append("  ")
                .AppendLine(Summarize(timelineEvent.Text));
        }

        return builder.ToString();
    }

    // The first line of a text, shortened. The artifacts have the whole text.
    internal static string Summarize(string text)
    {
        var lineEnd = text.IndexOfAny(['\r', '\n']);
        var firstLine = lineEnd < 0 ? text : text[..lineEnd];
        var summary = firstLine.Length > MaxTextLength ? firstLine[..MaxTextLength] + "..." : firstLine;
        if (lineEnd >= 0 && text.AsSpan(lineEnd).Trim().Length > 0)
        {
            summary += " (more lines in the artifacts)";
        }

        return summary;
    }

    // Reads the Playwright calls that a trace recorded. The trace's times are on Playwright's monotonic clock, which
    // the context's options relate to the wall clock when the trace started. Playwright's wall clock can differ from the
    // test's by the system clock's resolution, so the start moves into the window in which the test saw it start.
    internal static IReadOnlyList<TimelineEvent> ReadTrace(string tracePath, string source, DateTimeOffset startedAfter, DateTimeOffset startedBefore)
    {
        var events = new List<TimelineEvent>();
        using var archive = ZipFile.OpenRead(tracePath);
        foreach (var entry in archive.Entries.Where(entry => entry.FullName.EndsWith(".trace", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(entry.Open());
            ReadTraceEvents(reader, source, events, startedAfter, startedBefore);
        }

        return events;
    }

    internal static void ReadTraceEvents(TextReader reader, string source, List<TimelineEvent> events, DateTimeOffset startedAfter, DateTimeOffset startedBefore)
    {
        double wallTime = 0;
        double monotonicTime = 0;
        var correction = TimeSpan.Zero;
        var calls = new Dictionary<string, TraceCall>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            // Snapshot and screencast lines can be large, so only the lines with the calls are parsed.
            var type = GetEventType(line);
            if (type is null)
            {
                continue;
            }

            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            switch (type)
            {
                case "context-options":
                    wallTime = root.GetProperty("wallTime").GetDouble();
                    monotonicTime = root.GetProperty("monotonicTime").GetDouble();
                    var start = DateTimeOffset.UnixEpoch.AddMilliseconds(wallTime);
                    correction = start < startedAfter ? startedAfter - start
                        : start > startedBefore ? startedBefore - start
                        : TimeSpan.Zero;
                    break;
                case "before":
                    calls[root.GetProperty("callId").GetString()!] = new(root.GetProperty("startTime").GetDouble(), DescribeCall(root));
                    break;
                case "log" when root.TryGetProperty("callId", out var logCallId) && calls.TryGetValue(logCallId.GetString()!, out var logCall):
                    logCall.LastLog = root.GetProperty("message").GetString();
                    break;
                case "after" when calls.Remove(root.GetProperty("callId").GetString()!, out var call):
                    var endTime = root.GetProperty("endTime").GetDouble();
                    var duration = (endTime - call.StartTime).ToString("0", CultureInfo.InvariantCulture);
                    if (root.TryGetProperty("error", out var error) && error.TryGetProperty("message", out var errorMessage))
                    {
                        events.Add(new(ToWallClock(call.StartTime), source, $"{call.Description} started"));
                        var lastLog = call.LastLog is { Length: > 0 } log ? $" (last call log: {log.Trim()})" : string.Empty;
                        events.Add(new(ToWallClock(endTime), source, $"{call.Description} FAILED after {duration} ms: {errorMessage.GetString()}{lastLog}"));
                    }
                    else
                    {
                        events.Add(new(ToWallClock(call.StartTime), source, $"{call.Description} ({duration} ms)"));
                    }

                    break;
            }
        }

        // Calls that hadn't finished when the trace stopped, such as a call that the test's timeout interrupted.
        foreach (var call in calls.Values)
        {
            events.Add(new(ToWallClock(call.StartTime), source, $"{call.Description} (didn't finish)"));
        }

        DateTimeOffset ToWallClock(double time) => DateTimeOffset.UnixEpoch.AddMilliseconds(wallTime + time - monotonicTime) + correction;
    }

    private static string? GetEventType(string line)
    {
        var start = line.AsSpan(0, Math.Min(line.Length, 64));
        return start.Contains("\"type\":\"before\"", StringComparison.Ordinal) ? "before"
            : start.Contains("\"type\":\"after\"", StringComparison.Ordinal) ? "after"
            : start.Contains("\"type\":\"log\"", StringComparison.Ordinal) ? "log"
            : start.Contains("\"type\":\"context-options\"", StringComparison.Ordinal) ? "context-options"
            : null;
    }

    // The call's title, such as Expect "ToHaveTextAsync", or its class and method, with what it acts on.
    private static string DescribeCall(JsonElement call)
    {
        var builder = new StringBuilder(call.TryGetProperty("title", out var title) && title.GetString() is { Length: > 0 } text
            ? text
            : $"{call.GetProperty("class").GetString()}.{call.GetProperty("method").GetString()}");
        if (call.TryGetProperty("params", out var parameters) && parameters.ValueKind is JsonValueKind.Object)
        {
            foreach (var name in (ReadOnlySpan<string>)["selector", "url", "key"])
            {
                if (parameters.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.String)
                {
                    builder.Append(' ').Append(value.GetString());
                }
            }

            if (parameters.TryGetProperty("expectedText", out var expectedText) && expectedText.ValueKind is JsonValueKind.Array)
            {
                foreach (var expected in expectedText.EnumerateArray())
                {
                    if (expected.TryGetProperty("string", out var expectedString))
                    {
                        builder.Append(" expected \"").Append(expectedString.GetString()).Append('"');
                    }
                }
            }
        }

        return builder.ToString();
    }

    private sealed class TraceCall(double startTime, string description)
    {
        public double StartTime { get; } = startTime;

        public string Description { get; } = description;

        public string? LastLog { get; set; }
    }
}
