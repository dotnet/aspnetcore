// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Linq;
using System.Text.Json;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

// The manifest of the artifacts of a test that failed, or passed with warnings (failure.json): which test it is and how
// it ended, what it ran against, and which files its directory contains. Tools and people can start from it instead of the test's whole output.
internal sealed class FailureReport
{
    internal const string FileName = "failure.json";

    // Increases when a change of the manifest's format could break its readers.
    internal const int SchemaVersion = 4;

    public required string TestClass { get; init; }

    public required string TestMethod { get; init; }

    public required string DisplayName { get; init; }

    public required IReadOnlyList<object?> Arguments { get; init; }

    public required int Attempt { get; init; }

    // The outcome of the test's initialization and method, as the test framework reports it.
    public required TestOutcome TestMethodOutcome { get; init; }

    public required bool CleanupFailed { get; init; }

    // The test's outcome, including its cleanup: a test that the cleanup checks failed, such as the checks of the test
    // suite after the test, failed even when its method passed.
    public TestOutcome Outcome => CleanupFailed ? TestOutcome.Failed : TestMethodOutcome;

    public required DateTimeOffset StartedAt { get; init; }

    public required DateTimeOffset EndedAt { get; init; }

    public Exception? Error { get; init; }

    public Exception? CleanupError { get; init; }

    // What the checks of the test suite reported (see UITest.ReportFailure), in full.
    public IReadOnlyList<string> ReportedFailures { get; init; } = [];

    // What the checks of the test suite reported as warnings (see UITest.ReportWarning), in full.
    public IReadOnlyList<string> Warnings { get; init; } = [];

    // The kinds that the test gave its artifacts (see UITest.AddArtifact), by path.
    public IReadOnlyDictionary<string, string> ArtifactKinds { get; init; } = new Dictionary<string, string>();

    public List<(string Name, string Id, string Url, bool Dedicated)> Apps { get; } = new();

    // Where the test ran, such as the browser and its version.
    public SortedDictionary<string, string> Environment { get; } = new(StringComparer.Ordinal);

    // What the test suite adds (see TestCompletion.Details).
    public SortedDictionary<string, string> Details { get; } = new(StringComparer.Ordinal);

    public List<TimelineEvent> Timeline { get; } = new();

    public string FormatTimeline() => TestTimeline.Format($"{TestClass}.{TestMethod}", StartedAt, Timeline);

    // The manifest, with the artifacts' paths relative to the test's directory.
    public byte[] ToJson(string directory, IEnumerable<string> artifacts)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new() { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", SchemaVersion);

            writer.WriteStartObject("test");
            writer.WriteString("class", TestClass);
            writer.WriteString("method", TestMethod);
            writer.WriteString("displayName", DisplayName);
            writer.WriteStartArray("arguments");
            foreach (var argument in Arguments)
            {
                writer.WriteStringValue(TestArtifacts.FormatArgument(argument));
            }

            writer.WriteEndArray();
            writer.WriteNumber("attempt", Attempt);
            writer.WriteEndObject();

            writer.WriteString("outcome", Outcome.ToString());
            writer.WriteString("testMethodOutcome", TestMethodOutcome.ToString());
            writer.WriteBoolean("cleanupFailed", CleanupFailed);
            writer.WriteString("startedAt", TestTimeline.FormatTime(StartedAt));
            writer.WriteString("endedAt", TestTimeline.FormatTime(EndedAt));
            writer.WriteNumber("durationSeconds", Math.Round((EndedAt - StartedAt).TotalSeconds, 3));
            WriteException(writer, "error", Error);
            WriteException(writer, "cleanupError", CleanupError);
            writer.WriteStartArray("reportedFailures");
            foreach (var failure in ReportedFailures)
            {
                writer.WriteStringValue(failure);
            }

            writer.WriteEndArray();
            writer.WriteStartArray("warnings");
            foreach (var warning in Warnings)
            {
                writer.WriteStringValue(warning);
            }

            writer.WriteEndArray();

            writer.WriteStartArray("apps");
            foreach (var (name, id, url, dedicated) in Apps)
            {
                writer.WriteStartObject();
                writer.WriteString("name", name);
                writer.WriteString("id", id);
                writer.WriteString("url", url);
                writer.WriteBoolean("dedicated", dedicated);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            WriteDictionary(writer, "environment", Environment);
            WriteDictionary(writer, "details", Details);

            writer.WriteStartArray("artifacts");
            foreach (var path in artifacts.Order(StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("path", Path.GetRelativePath(directory, path).Replace('\\', '/'));
                writer.WriteString("kind", ArtifactKinds.TryGetValue(path, out var kind) ? kind : GetArtifactKind(path));
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    // The kind of an artifact that the test infrastructure saves, by its file name.
    internal static string GetArtifactKind(string path)
    {
        var name = Path.GetFileName(path);
        return name switch
        {
            FileName => "manifest",
            TestTimeline.FileName => "timeline",
            TracingSession.TraceFileName => "playwright-trace",
            _ when name.EndsWith(".webm", StringComparison.Ordinal) => "video",
            _ when name.EndsWith(".stdout.log", StringComparison.Ordinal) => "app-stdout",
            _ when name.EndsWith(".stderr.log", StringComparison.Ordinal) => "app-stderr",
            _ when name.EndsWith(".startup.log", StringComparison.Ordinal) => "app-startup-failure",
            _ => "file",
        };
    }

    private static void WriteException(Utf8JsonWriter writer, string name, Exception? exception)
    {
        if (exception is null)
        {
            writer.WriteNull(name);
            return;
        }

        writer.WriteStartObject(name);
        writer.WriteString("type", exception.GetType().FullName);
        writer.WriteString("message", exception.Message);
        writer.WriteString("details", exception.ToString());
        writer.WriteEndObject();
    }

    private static void WriteDictionary(Utf8JsonWriter writer, string name, IReadOnlyDictionary<string, string> values)
    {
        writer.WriteStartObject(name);
        foreach (var (key, value) in values)
        {
            writer.WriteString(key, value);
        }

        writer.WriteEndObject();
    }
}
