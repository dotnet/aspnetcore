#!/usr/bin/env dotnet
// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
#:include Lib/*.cs

using System.Net;
using System.Text;
using System.Text.Json;
using static Triage;

const string BuildReport = """
    </details><details open>
    <summary><h2>Build Failures</h2></summary>
    <h4><a href="https://dev.azure.com/dnceng-public/project/_build/results?buildId=1738212">aspnetcore-ci</a> / <a href="https://dev.azure.com/dnceng-public/project/_build/results?buildId=1738212&amp;view=logs&amp;l=2525">Platform tests / Test: macOS / Run build.sh</a></h4>
    <ul>:x:eng/targets/Java.Common.targets&#40;74,5&#41;: error : Exec FAILED: exit code 1 &#40;attempt 2/2&#41;</ul>
    </details>
    """;
const string KnownError = """
    <ul>:x:<a href="https://dev.azure.com/example">Test&#95;Name</a> -
    <a href="https://github.com/dotnet/aspnetcore/issues/123">Existing tracker</a></ul>
    """;
const string Helix = "https://helixr1107v0xdeko0k025g8.blob.core.windows.net/results/batch_3--net12.0/1/console.536d13b8.log?helixlogtype=result";
const string Azdo = "https://dev.azure.com/dnceng-public/cbb18261-c48f-4abb-8651-8cdcb5474649/_build/results?buildId=1738212&view=logs&j=d0082055-a47f-5735-5994-0c3152e9e0ed&t=e5a1e940-0250-5165-df2f-62a73ad7c721&l=2525";
const string AzdoBuild = "https://dev.azure.com/dnceng-public/cbb18261-c48f-4abb-8651-8cdcb5474649/_apis/build/builds/1738212";
const string AzdoTask = "e5a1e940-0250-5165-df2f-62a73ad7c721";
var sha = new string('a', 40);
var moved = new string('c', 40);
var pr = Pr();
var passed = 0;

Test("Deduplicates known issues", () =>
{
    var report = ParseReport("<h2>Known test errors</h2>" + KnownError + KnownError);
    var row = report.Known.Single();
    Equal("test", row.Kind);
    Equal("Test_Name", row.Name);
    Equal("https://dev.azure.com/example", row.DetailsUrl);
    Equal(new Issue("Existing tracker", "https://github.com/dotnet/aspnetcore/issues/123"), row.Issues.Single());
    Equal(0, report.Tests.Count);
});
Test("Parses parameterized failures, history and hidden counts", () =>
{
    var report = ParseReport("""
        <h2>Test Failures (4 tests failed)</h2>
        :small_blue_diamond: <a href="https://dev.azure.com/example"><b>[All failing tests from aspnetcore-ci]</b></a>
        <ul><p> :warning: 2 failing tests not displayed for this pipeline due to space limitations </p>
        <summary>:x: <b>First&#95;Test</b>
        <a href="https://dev.azure.com/example?buildId=1&amp;paneView=history">[2.647% failure rate]</a></summary>
        <a href="https://build-insights.dot.net/known-issues/new?build-leg=First_Test">[Report issue]</a>
        <dt>Data Driven SubResults</dt><ul>
        :x: <b>First&#95;Test(x: 1)</b>
        <dt>Exception Message</dt><dd><pre>Expected: 1</pre></dd>
        <dt>CallStack</dt><dd><pre>at First_Test</pre></dd>
        :x: <b>First&#95;Test(x: 2)</b>
        <dt>Exception Message</dt><dd><pre>Expected: 2</pre></dd>
        </ul>
        <summary>:x: <b>SecondTest</b></summary>
        <blockquote>This is a helix work item crash with status: BadExit.</blockquote>
        """);
    var first = report.Tests[0];
    Equal((4, 2), (report.ReportedTests, report.HiddenTests));
    Equal("aspnetcore-ci", first.Pipeline);
    Equal(new History("reported", "2.647", "https://dev.azure.com/example?buildId=1&paneView=history"), first.History);
    Require(first.Subresults.SequenceEqual([new("First_Test(x: 1)", "Expected: 1", "at First_Test"), new("First_Test(x: 2)", "Expected: 2", null)]));
    Require(!Serialize(report).Contains("known-issues/new", StringComparison.Ordinal));
    Equal("This is a helix work item crash with status: BadExit.", report.Tests[1].Exception);
    Equal(new History("not_reported"), report.Tests[1].History);
});
Test("Keeps build and test errors distinct", () =>
{
    var report = ParseReport("""
        <h2>Build Failures</h2><h4><a href="https://dev.azure.com/example">aspnetcore-ci</a> / Build</h4>
        <ul>:x:Exit code 137</ul><h2>Test Failures (0 tests failed)</h2>
        """);
    var row = report.Builds.Single();
    Equal(("aspnetcore-ci / Build", "https://dev.azure.com/example", "Exit code 137"), (row.Name, row.DetailsUrl, row.Errors.Single()));
    Equal(0, report.Tests.Count);
});
Test("Joins known issues and preserves evidence JSON without verdicts", () =>
{
    var report = "<h2>Known test errors</h2>" + KnownError + """
        <h2>Test Failures (1 tests failed)</h2><summary>:x: <b>NewTest</b></summary>
        <dt>Exception Message</dt><dd><pre>boom</pre></dd>
        """;
    var data = BuildEvidence(pr, Check(report), ParseReport(report));
    var json = Json(Serialize(data));
    Equal(1, json.GetProperty("schema_version").GetInt32());
    Equal(sha, json.GetProperty("pr").Value("head_sha"));
    Equal(7, json.GetProperty("pr").GetProperty("number").GetInt32());
    Equal("boom", data.Failures[0].Error);
    Equal(0, data.Failures[0].KnownIssues.Count);
    Equal("""{"status":"not_reported"}""", json.GetProperty("failures")[0].GetProperty("history").GetRawText());
    Equal("Existing tracker", data.Failures[1].KnownIssues.Single().Title);
    Equal(2, data.Completeness.HistoryNotReported);
    Require(!json.GetRawText().Contains("verdict") && !json.GetRawText().Contains("flaky"));
});
Test("Discloses unlisted tests and near-limit output", () =>
{
    const string report = "<h2>Test Failures (3 tests failed)</h2><summary>:x: <b>OnlyTest</b></summary>";
    var clipped = BuildEvidence(pr, Check(report + new string(' ', CheckOutputNearLimit)), ParseReport(report));
    Equal(2, clipped.Completeness.UnlistedTestFailures);
    Require(clipped.Completeness.CheckOutputPossiblyTruncated);
    Require(!BuildEvidence(pr, Check(report), ParseReport(report)).Completeness.CheckOutputPossiblyTruncated);
});
Test("Collects Build Insights summary fallback and decoded output", () =>
{
    var data = Collect("7", "", Responses(pr, Checks(Check("> [!TIP] No details here", summary: BuildReport))));
    Equal(null, data.Reason);
    var row = data.Evidence!.Failures.Single();
    Equal("aspnetcore-ci / Platform tests / Test: macOS / Run build.sh", row.Name);
    Equal("eng/targets/Java.Common.targets(74,5): error : Exec FAILED: exit code 1 (attempt 2/2)", row.Error);
    Require(row.DetailsUrl!.EndsWith("&view=logs&l=2525", StringComparison.Ordinal));
});
Test("Does not query checks after the head changes", () =>
{
    var result = Collect("7", moved, OnlyPull(pr));
    Equal(null, result.Evidence);
    Contains(result.Reason!, "different head");
});
Test("Selects exact Build Insights identity and current head", () =>
{
    var page = Checks(Check(BuildReport), Check(BuildReport, "success", 2, head: moved),
        Check(BuildReport, "success", 3, name: "Helix Queue Insights (preview)"), Check(BuildReport, "success", 4, app: "github-actions"));
    Equal(1, Collect("7", "", Responses(pr, page)).Evidence!.Failures.Count);
});
Test("Does not use a superseded check when latest is neutral or cancelled", () =>
{
    foreach (var conclusion in new[] { "neutral", "cancelled" })
    {
        var result = Collect("7", "", Responses(pr, Checks(Check(BuildReport), Check(BuildReport, conclusion, 2))));
        Equal(null, result.Evidence);
        Contains(result.Reason!, "failure");
    }
});
Test("Excludes an independent head repository", () =>
{
    var result = Collect("7", "", OnlyPull(Pr(repoId: 456)));
    Equal(null, result.Evidence);
    Contains(result.Reason!, "same repository");
});
Test("Skips green and unparseable checks", () =>
{
    foreach (var check in new[] { Check(BuildReport, "success"), Check("No analyzable details") })
    {
        var result = Collect("7", "", Responses(pr, Checks(check)));
        Equal(null, result.Evidence);
        Require(!string.IsNullOrEmpty(result.Reason));
    }
});
Test("Rejects nonnumeric PR numbers before running gh", () => Throws<ArgumentException>(() => Collect("7; echo", "", Unused)));
Test("Renders separate rows, escaping, and reported rates", () =>
{
    var body = Render(Data([Row("New|Test") with { History = new("reported", "2.9", "https://dev.azure.com/h") },
        Row("KnownTest") with { KnownIssues = [new("Tracker", "https://github.com/dotnet/aspnetcore/issues/1")] }]));
    Require(body.StartsWith($"{Marker}\n{WakeMarker(sha)}\n### CI triage\n", StringComparison.Ordinal));
    Contains(body, "for `aaaaaaa`: 1 without a matched issue, 1 matched to a known issue.");
    Contains(body, @"| `New\|Test` (aspnetcore-ci) | Test | `Expected: 1` | [2.9%](https://dev.azure.com/h) |");
    Contains(body, "[Tracker](https://github.com/dotnet/aspnetcore/issues/1)");
    Require(!body.Contains("#### Data limits") && !body.Contains("Likely"));
});
Test("Known-only evidence does not have a wake marker", () =>
    Require(Render(Data([Row("KnownTest") with { KnownIssues = [new("Tracker", "https://github.com/dotnet/aspnetcore/issues/1")] }]))
        .StartsWith(Marker + "\n### CI triage\n", StringComparison.Ordinal)));
Test("Renders missing history, truncation and row limits", () =>
{
    var data = Data(Enumerable.Range(0, MaxRows + 2).Select(index => Row($"Test{index}")).ToList());
    var body = Render(data with { Completeness = data.Completeness with
        { ReportedTestFailures = 40, UnlistedTestFailures = 8, CheckOutputPossiblyTruncated = true, CheckOutputLength = 65000 } });
    Contains(body, "#### Data limits");
    Contains(body, "reported 40 failed tests but listed only 32");
    Contains(body, "near GitHub's limit");
    Contains(body, $"did not report a failure rate for {MaxRows + 2} test failure(s). A missing rate is not a 0% rate.");
    Contains(body, $"at most {MaxRows} rows per table; 2 more");
    Require(!body.Contains("`Test31`"));
});
Test("Renders stack and indented public log tail", () =>
{
    var body = Render(Data([Row("NewTest") with { Stack = "at NewTest", LogExcerpt = "first line\nlast line" }]));
    Contains(body, "    at NewTest");
    Contains(body, "Public log tail:\n\n    first line\n    last line");
});
Test("Deterministic rendering rejects unknown schema and preserves backslashes", () =>
{
    var data = Data([Row("A") with { Errors = ["one", "two"], Error = "one" }]);
    Equal(Render(data), Render(data));
    Contains(Render(data), "`one` (+1 more)");
    Contains(Render(Data([Row("B") with { Error = @"Missing D:\h\w" }])), @"`Missing D:\h\w`");
    Throws<ArgumentException>(() => Render(data with { SchemaVersion = 2 }));
});
Test("Event selects the open same-repository PR at the exact SHA", () =>
{
    var payload = Json(Serialize(new { check_run = Check(BuildReport) }));
    var result = Select("check_run", payload, (resource, paginate) =>
    {
        Equal(($"commits/{sha}/pulls?per_page=100", true), (resource, paginate));
        return Json(Serialize(new[] { new[] { Pr(moved, 8), Pr(number: 9, repoId: 456, fork: true) }, [pr, Pr(number: 10, state: "closed")] }));
    });
    Equal(new Candidate(7, sha), result.Single());
});
Test("Manual dispatch does not query GitHub", () =>
    Equal(new Candidate(7, ""), Select("workflow_dispatch", Json("""{"inputs":{"pr_number":"7"}}"""), Unused).Single()));
Test("Scheduled polling bounds the scan and excludes forks", () =>
{
    var candidates = Select("schedule", default, (resource, paginate) =>
    {
        Equal(("pulls?state=open&sort=updated&direction=desc&per_page=12", false), (resource, paginate));
        return Json(Serialize(new[] { Pr(number: 8, repoId: 456, fork: true), pr }));
    });
    Equal(new Candidate(7, sha), candidates.Single());
});
Test("Only accepts public Azure and anonymous Helix log paths", () =>
{
    Equal(new LogSource(Helix), LogExcerpt.Identify(Helix));
    Equal(new LogSource(AzdoBuild, AzdoTask), LogExcerpt.Identify(Azdo));
    foreach (var url in new[]
    {
        Helix.Replace("https:", "http:"), Helix.Replace("blob.core.windows.net", "blob.core.windows.net.example.com"),
        Helix.Replace("helixr", "storage"), Helix.Replace("/results/", "/%2e%2e/"), Helix.Replace("/results/", "/../"),
        Helix.Replace("?helixlogtype=result", "?sig=not-anonymous"), Helix.Replace("console.", "artifact."),
        Azdo.Replace("dnceng-public", "dnceng"), Azdo.Replace("dev.azure.com", "dev.azure.com@other.example"),
    })
    {
        Equal(null, LogExcerpt.Identify(url));
    }
});
await TestAsync("Helix uses only the last byte range and retains 150 lines", async () =>
{
    var size = 4 * LogExcerpt.LogBytes;
    var start = size - LogExcerpt.LogBytes;
    var handler = new FakeHttp(request =>
    {
        Equal(Helix, request.RequestUri!.AbsoluteUri);
        if (request.Method == HttpMethod.Head)
        {
            var head = Response("");
            head.Content.Headers.ContentLength = size;
            return head;
        }
        Equal($"bytes={start}-{size - 1}", request.Headers.Range!.ToString());
        var partial = Response(string.Join('\n', Enumerable.Range(0, 200).Select(index => $"line {index}")), HttpStatusCode.PartialContent);
        partial.Content.Headers.ContentRange = new(start, size - 1, size);
        return partial;
    });
    using var client = new HttpClient(handler);
    var lines = SplitLines(await LogExcerpt.Fetch(LogExcerpt.Identify(Helix)!, client));
    Equal((150, "line 50", "line 199"), (lines.Length, lines[0], lines[^1]));
    Equal(2, handler.Calls);
});
await TestAsync("Azure resolves task ID and requests only final lines", async () =>
{
    var handler = new FakeHttp(request => request.RequestUri!.AbsoluteUri switch
    {
        AzdoBuild + "/timeline?api-version=7.1" => Response(Serialize(new { records = new[] { new { id = AzdoTask, log = new { id = 183, url = "https://not-used.example/" } } } }), type: "application/json"),
        AzdoBuild + "/logs?api-version=7.1" => Response("""{"value":[{"id":183,"lineCount":3598}]}""", type: "application/json"),
        AzdoBuild + "/logs/183?api-version=7.1&startLine=3449&endLine=3598" => Response("task failed"),
        _ => throw new Exception($"Unexpected log request: {request.RequestUri}"),
    });
    using var client = new HttpClient(handler);
    Equal("task failed", await LogExcerpt.Fetch(LogExcerpt.Identify(Azdo)!, client));
    Equal(3, handler.Calls);
});
await TestAsync("Enrichment reports unavailable tails without fetching known failures", async () =>
{
    var handler = new FakeHttp(_ => Response("", HttpStatusCode.NotFound));
    using var client = new HttpClient(handler);
    var known = Row("known") with { ConsoleUrl = Helix, KnownIssues = [new("known", "")] };
    var unmatched = Row("unmatched") with { ConsoleUrl = Helix };
    await LogExcerpt.Enrich([known, unmatched], client);
    Equal(1, handler.Calls);
    Equal(null, known.LogExcerptStatus);
    Contains(unmatched.LogExcerptStatus!, "unavailable");
});
Test("Gate wakes from the current bot bundle and prints log lines as data", () =>
{
    using var output = new StringWriter();
    Equal(WakeExitCode, Wake(Event(), Responses(pr, Comments(Comment()), pr, Checks(Check(BuildReport))), NoDelete, output));
    Contains(output.ToString(), "  | ::error::from log");
    Contains(output.ToString(), "./eng/build.sh --restore --build --test");
});
Test("Gate rejects stale and non-bot bundles", () =>
    Equal(0, Wake(Event(), Responses(pr, Comments(Comment(moved), Comment(login: "maintainer")), pr), NoDelete, TextWriter.Null)));
Test("Gate does not wake if the PR moves while reading comments", () =>
    Equal(0, Wake(Event(), Responses(pr, Comments(Comment()), Pr(moved)), NoDelete, TextWriter.Null)));
Test("Gate skips a once-red check that turned green", () =>
    Equal(0, Wake(Event(), Responses(pr, Comments(Comment()), pr, Checks(Check(BuildReport, "success"))), NoDelete, TextWriter.Null)));
Test("Synchronize removes only a stale marker's label and stays green", () =>
{
    var removed = new List<int>();
    var result = Wake(Event("synchronize"), Responses(pr, Comments(Comment(moved)), pr), number => { removed.Add(number); return true; }, TextWriter.Null);
    Equal(0, result);
    Equal(7, removed.Single());
});

Console.WriteLine($"{passed} triage fixtures passed.");

JsonElement Pr(string? head = null, int number = 7, int repoId = 123, bool fork = false, string state = "open") =>
    Json(Serialize(new { number, state, head = new { sha = head ?? sha, repo = new { id = repoId, fork } },
        @base = new { sha = new string('b', 40), repo = new { id = 123, fork = false } }, labels = new[] { new { name = Label } } }));
JsonElement Check(string text, string conclusion = "failure", int id = 1, string? head = null,
    string name = "Build Insights", string app = "build-insights", string? summary = null) =>
    Json(Serialize(new { id, name, head_sha = head ?? sha, app = new { slug = app }, status = "completed", conclusion,
        output = new { text, summary }, html_url = "https://github.com/dotnet/aspnetcore/runs/1" }));
JsonElement Event(string action = "labeled") => Json(Serialize(new { pull_request = pr, action, label = new { name = Label } }));
object Comment(string? head = null, string login = "github-actions[bot]") =>
    new { user = new { login }, body = $"{Marker}\n{WakeMarker(head ?? sha)}\n::error::from log\n" };
Evidence Data(List<Failure> failures) => new(1, new(7, sha, moved), new("Build Insights check run", "", "completed", "failure"),
    failures, new(failures.Count, failures.Count, 0, 0, 0, 100, false, 2000));
static Failure Row(string name) => new("test", name, "aspnetcore-ci", [], "Expected: 1", ["Expected: 1"], null, [],
    "https://dev.azure.com/d", null, new("not_reported"));
static JsonElement Checks(params JsonElement[] checks) => Json(Serialize(new[] { new { check_runs = checks } }));
static JsonElement Comments(params object[] comments) => Json(Serialize(new[] { Array.Empty<object>(), comments }));
static GitHubRequest Responses(params JsonElement[] responses) => new Queue<JsonElement>(responses).DequeueIgnoringRequest;
static GitHubRequest OnlyPull(JsonElement value) => (resource, paginate) =>
{
    Equal(("pulls/7", false), (resource, paginate));
    return value;
};
static JsonElement Unused(string resource, bool paginate) => throw new Exception($"Unexpected GitHub request: {resource}");
static bool NoDelete(int number) => throw new Exception($"Unexpected label removal on #{number}.");
static HttpResponseMessage Response(string text, HttpStatusCode status = HttpStatusCode.OK, string type = "text/plain") =>
    new(status) { Content = new StringContent(text, Encoding.UTF8, type) };
void Test(string name, Action run)
{
    try { run(); }
    catch (Exception exception) { throw new Exception(name, exception); }
    passed++;
}
async Task TestAsync(string name, Func<Task> run)
{
    try { await run(); }
    catch (Exception exception) { throw new Exception(name, exception); }
    passed++;
}
static void Contains(string value, string expected) => Require(value.Contains(expected, StringComparison.Ordinal), $"Missing: {expected}");
static void Equal<T>(T expected, T actual) => Require(EqualityComparer<T>.Default.Equals(expected, actual), $"Expected {expected}; got {actual}.");
static void Require(bool condition, string message = "Assertion failed.")
{
    if (!condition)
    {
        throw new Exception(message);
    }
}
static void Throws<T>(Action run) where T : Exception
{
    try { run(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}.");
}

internal sealed class FakeHttp(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    internal int Calls { get; private set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(respond(request));
    }
}

internal static class FixtureQueue
{
    internal static JsonElement DequeueIgnoringRequest(this Queue<JsonElement> responses, string resource, bool paginate) =>
        responses.TryDequeue(out var result) ? result : throw new Exception($"Unexpected GitHub request: {resource}");
}
