#!/usr/bin/env dotnet
// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
#:include Lib/*.cs

using System.Net;
using System.Text;
using System.Text.Json;
using static Triage;

const string BuildReport = """
    <details open><summary><h2>Build Failures</h2></summary>
    <h4><a href="https://dev.azure.com/dnceng-public/public/_build/results?buildId=1738212">aspnetcore-ci</a> / <a href="https://dev.azure.com/dnceng-public/public/_build/results?buildId=1738212&amp;view=logs&amp;l=2525">Platform tests / Test: macOS / Run build.sh</a></h4>
    <ul>:x:eng/targets/Java.Common.targets&#40;74,5&#41;: error : Exec FAILED: exit code 1 &#40;attempt 2/2&#41;</ul>
    </details>
    """;
const string KnownReport = """
    <h2>Known test errors</h2>
    <ul>:x:<a href="https://dev.azure.com/example">First&#95;Test</a> -
    <a href="https://github.com/dotnet/aspnetcore/issues/123">Existing tracker</a></ul>
    """;
const string Helix = "https://helixr1107v0xdeko0k025g8.blob.core.windows.net/results/batch_3--net12.0/1/console.536d13b8.log?helixlogtype=result";
const string Azdo = "https://dev.azure.com/dnceng-public/cbb18261-c48f-4abb-8651-8cdcb5474649/_build/results?buildId=1738212&view=logs&j=d0082055-a47f-5735-5994-0c3152e9e0ed&t=e5a1e940-0250-5165-df2f-62a73ad7c721&l=2525";
const string AzdoBuild = "https://dev.azure.com/dnceng-public/cbb18261-c48f-4abb-8651-8cdcb5474649/_apis/build/builds/1738212";
const string AzdoTask = "e5a1e940-0250-5165-df2f-62a73ad7c721";
var sha = new string('a', 40);
var baseSha = new string('b', 40);
var moved = new string('c', 40);
var passed = 0;

Test("Parses build task names and decoded errors from the summary", () =>
{
    var result = Gate(Api(checks: [Check("> [!TIP] No details", summary: BuildReport)]));
    var row = result.Failures.Single();
    Equal(ResultKind.Signal, result.Kind);
    Equal("aspnetcore-ci / Platform tests / Test: macOS / Run build.sh", row.Name);
    Equal("eng/targets/Java.Common.targets(74,5): error : Exec FAILED: exit code 1 (attempt 2/2)", row.Errors.Single());
    Contains(row.DetailsUrl!, "&view=logs&l=2525");
});
Test("Parses parameterized test failures, history, hidden rows and crashes", () =>
{
    var report = ParseFailures("""
        <h2>Test Failures (4 tests failed)</h2>
        :small_blue_diamond: <a href="https://dev.azure.com/example"><b>[All failing tests from aspnetcore-ci]</b></a>
        <ul><p> :warning: 2 failing tests not displayed for this pipeline due to space limitations </p>
        <summary>:x: <b>First&#95;Test</b>
        <a href="https://dev.azure.com/example?buildId=1&amp;paneView=history">[2.647% failure rate]</a></summary>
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
    var first = report.Failures[0];
    Equal("aspnetcore-ci", first.Pipeline);
    Equal("2.647", first.FailureRate);
    Require(first.Subresults.SequenceEqual([new("First_Test(x: 1)", "Expected: 1", "at First_Test"), new("First_Test(x: 2)", "Expected: 2", null)]));
    Equal("This is a helix work item crash with status: BadExit.", report.Failures[1].Errors.Single());
});
Test("A known-only refresh supersedes an earlier unmatched failure", () =>
{
    var api = Api(checks: [Check(BuildReport), Check(KnownReport, id: 2)]);
    Contains(Gate(api).Reason, "only known");
    Contains(Relay(7, api, NoRerun), "only known");
    Equal(ResultKind.Signal, ParseFailures(KnownReport + BuildReport).Kind);
});
Test("An ambiguous known match or incomplete failure report does not signal", () =>
{
    var test = "<h2>Test Failures (1 test failed)</h2><summary>:x: <b>First_Test(x: 1)</b></summary>";
    Contains(ParseFailures(KnownReport + test).Reason, "overlapping");
    Contains(ParseFailures(KnownReport.Replace("/issues/", "/pull/", StringComparison.Ordinal) + BuildReport).Reason, "did not identify");
    Contains(ParseFailures(test.Replace("1 test failed", "3 tests failed", StringComparison.Ordinal)).Reason, "unrecognized");
    Contains(Gate(Api(checks: [Check(BuildReport + new string(' ', 65000))])).Reason, "truncated");
});
Test("Truncation is checked per Build Insights output field", () =>
{
    var padding = new string(' ', 33000);
    Equal(ResultKind.Signal, Gate(Api(checks: [Check(BuildReport + padding, summary: padding)])).Kind);
    Contains(Gate(Api(checks: [Check(BuildReport, summary: new string(' ', 64511))])).Reason, "truncated");
});
Test("Partial report does not wake despite a listed failure", () =>
{
    var api = Api(checks: [Check(BuildReport + "\n## :clock3: The following pipeline(s) will be analyzed once they finish")]);
    Contains(Gate(api).Reason, "still waiting");
    Contains(Relay(7, api, NoRerun), "still waiting");
});
Test("Uses the latest exact Build Insights result for the live head", () =>
{
    var checks = new[] { Check(BuildReport), Check("", "success", 2, head: moved),
        Check("", "success", 3, app: "github-actions"), Check("", "success", 4, name: "Helix Queue Insights") };
    Equal(ResultKind.Signal, Gate(Api(checks: checks)).Kind);
    foreach (var conclusion in new[] { "success", "neutral", "cancelled" })
    {
        Require(Gate(Api(checks: [..checks, Check("", conclusion, 5)])).Kind != ResultKind.Signal);
    }
    Contains(Gate(Api(checks: [])).Reason, "No completed");
});
Test("Both paths refuse workflow changes and incomplete file lists", () =>
{
    foreach (var (files, reason) in new[]
    {
        (Files(".github/workflows/scripts/pr-ci-triage/wake_gate.cs"), "changes a workflow"),
        (Files(".github/actions/local/action.yml"), "changes a workflow"),
        (Files("src/Moved.cs", "renamed", ".github/workflows/old.yml"), "changes a workflow"),
        (Files("src/Moved.cs", "renamed"), "complete pull request file details"),
        (Json("[[]]"), "complete pull request file list"),
    })
    {
        var api = Api(files: files);
        Contains(Gate(api).Reason, reason);
        Contains(Relay(7, api, NoRerun), reason);
    }
});
Test("The live PR must have the Copilot bot assigned", () =>
{
    foreach (var pr in new[] { Pr(assignee: null), Pr(assigneeType: "User"), Pr(assignee: "OtherBot") })
    {
        GitHubRequest api = (resource, paginate) => resource == "pulls/7" ? pr : Unused(resource, paginate);
        Contains(Gate(api).Reason, "Copilot bot is not assigned");
        Contains(Relay(7, api, NoRerun), "Copilot bot is not assigned");
    }
});
Test("Discovery filters across all pages and deduplicates PRs", () =>
{
    var pages = ToJson(new[]
    {
        new[] { Pr(number: 1, assignee: null), Pr(number: 2, assigneeType: "User"), Pr(number: 3, fork: true),
            Pr(number: 4, target: "release"), Pr(number: 5, defaultBranch: "release"), Pr(number: 6, state: "closed"), Pr() },
        new[] { Pr(), Pr(number: 8, otherRepository: true), Pr(number: 9) },
    });
    var candidates = DiscoverPulls((resource, paginate) =>
    {
        Equal("pulls?state=open&base=main&sort=updated&direction=desc&per_page=100", resource);
        Require(paginate);
        return pages;
    });
    Require(candidates.SequenceEqual([7, 9]));
});
Test("Check completion scopes discovery to its head without linked pull requests", () =>
{
    var pages = ToJson(new[] { new[] { Pr(), Pr(number: 8, head: moved) } });
    GitHubRequest listing = (_, _) => pages;
    foreach (var conclusion in new[] { "failure", "success" })
    {
        var head = RelayHead("check_run", Completion(conclusion));
        Require(DiscoverPulls(listing, head).SequenceEqual([7]));
        var changed = Api(pr: Pr(head: moved));
        Contains(Relay(7, (resource, paginate) => resource == "pulls/7"
            ? changed(resource, paginate) : Unused(resource, paginate), NoRerun, head), "commits changed");
    }

    Require(DiscoverPulls(listing, RelayHead("workflow_dispatch", Completion("failure"))).SequenceEqual([7, 8]));
});
Test("Other checks cannot turn an event into an unscoped relay", () =>
{
    foreach (var payload in new[] { Completion("neutral"), Completion("failure", app: "github-actions"),
        Completion("failure", name: "Other"), Completion("failure", head: "invalid") })
    {
        try
        {
            RelayHead("check_run", payload);
        }
        catch (InvalidOperationException)
        {
            continue;
        }
        throw new Exception("Invalid check completion was accepted.");
    }
});
Test("Fork, non-default and stale PRs do not signal", () =>
{
    Contains(Gate(Api(pr: Pr(target: "release"))).Reason, "default branch");
    Contains(Gate(Api(pr: Pr(fork: true))).Reason, "not in this repository");
    Contains(Gate(Api(pr: Pr(head: moved))).Reason, "commits changed");
    Equal(ResultKind.Signal, Gate(Api(pr: Pr(currentBase: moved))).Kind);
});
Test("Missing or running gate is retried later and wakes exactly once", () =>
{
    var requests = new List<long>();
    Contains(Relay(7, BeforeDecision(Api(runs: [])), requests.Add), "No matching");
    Contains(Relay(7, BeforeDecision(Api(runs: [Run(status: "in_progress", conclusion: null)])), requests.Add), "queued or running");
    Contains(Relay(7, Api(runs: [Run()]), requests.Add), "Requested");
    Contains(Relay(7, Api(runs: [Run(conclusion: "failure", attempt: 2)]), requests.Add), "No gate rerun");
    Require(requests.SequenceEqual([1L]));
});
Test("Held or jobless gates are never rerun but approved attempt one can signal", () =>
{
    Contains(Relay(7, BeforeDecision(Api(runs: [Run(conclusion: "action_required")])), NoRerun), "person must approve");
    foreach (var checks in new[] { new[] { Check(BuildReport) }, new[] { Check("", "success") } })
    {
        Contains(Relay(7, Api(checks: checks, runs: [Run(conclusion: "failure")], jobs: Json("""{"jobs":[]}""")), NoRerun), "No gate jobs executed");
    }
    Equal(ResultKind.Signal, Gate(Api(), "approver").Kind);
});
Test("A reopened PR does not signal again for a head with an earlier failed gate", () =>
{
    var payload = ToJson(new { action = "reopened", pull_request = Pr() });
    var failed = Api(runs: [Run(id: 2, conclusion: "failure"), Run(status: "in_progress", conclusion: null)]);
    Contains(EvaluateGate(payload, 1, 1, "person", failed).Reason, "already failed");
    Equal(ResultKind.Signal, EvaluateGate(payload, 1, 2, "person", failed).Kind);
});
Test("Recovered Build Insights clears a red gate and the bot cannot signal again", () =>
{
    var green = Api(checks: [Check("", "success")], runs: [Run(conclusion: "failure")]);
    var requests = new List<long>();
    Contains(Relay(7, green, requests.Add), "clear the previous failure");
    Require(requests.SequenceEqual([1L]));
    Equal(ResultKind.BuildInsightsPassed, Gate(green, "github-actions[bot]", attempt: 2).Kind);
    var red = Api(earlier: Run(conclusion: "failure"));
    Contains(Gate(red, "github-actions[bot]", attempt: 2).Reason, "already failed");
    Equal(ResultKind.Signal, Gate(red, "person", attempt: 2).Kind);
});
Test("Successful earlier attempts do not count as a wake; failed ones do", () =>
{
    var requests = new List<long>();
    Contains(Relay(7, Api(runs: [Run(attempt: 2)], earlier: Run()), requests.Add), "Requested");
    Contains(Relay(7, Api(runs: [Run(attempt: 2)], earlier: Run(conclusion: "failure")), NoRerun), "already failed");
    Contains(Relay(7, Api(runs: [Run(conclusion: "failure"), Run(id: 2)]), NoRerun), "already failed");
    Require(requests.SequenceEqual([1L]));
});
Test("Rechecks live Build Insights and the run before requesting a rerun", () =>
{
    var reads = 0;
    var api = Api(runs: [Run()]);
    var refreshed = Api(checks: [Check(KnownReport)]);
    Contains(Relay(7, (resource, paginate) =>
        resource.StartsWith("commits/", StringComparison.Ordinal) && ++reads == 2
            ? refreshed(resource, paginate) : api(resource, paginate), NoRerun), "decision changed");
    Contains(Relay(7, Api(runs: [Run()], latest: Run(attempt: 2)), NoRerun), "gate changed");
    var pullReads = 0;
    Contains(Relay(7, (resource, paginate) =>
        resource == "pulls/7" && ++pullReads == 4 ? Pr(assignee: null) : api(resource, paginate),
        NoRerun), "Copilot bot is not assigned");
});
Test("Gate identifies the live Build Insights source outside the untrusted CI block", () =>
{
    const string url = "https://github.com/dotnet/aspnetcore/runs/17";
    var decision = Gate(Api(checks: [Check(BuildReport, id: 17, htmlUrl: url)]));
    using var writer = new StringWriter();
    WriteGateFailure(decision with { Failures = [new("test", "Test", null,
        ["::warning::not a workflow command\n##[error] legacy\u001b\nhttps://example.test/details"], null, [], null, Helix)] }, writer);
    var lines = SplitLines(writer.ToString());
    Contains(lines[0], $"failed because of the Build Insights check run 17 on PR head {sha}");
    Equal(url, lines[1]);
    Equal("For full failure details, query the live Build Insights check run on this PR.", lines[2]);
    var token = lines[3]["::stop-commands::".Length..];
    Require(lines[3].StartsWith("::stop-commands::", StringComparison.Ordinal) && Guid.TryParseExact(token, "N", out _));
    Equal("  | ::warning::not a workflow command", lines[5]);
    Equal($"::{token}::", lines[^2]);
    Contains(writer.ToString(), "# #[error] legacy");
    Contains(writer.ToString(), "[link omitted]");
    Contains(writer.ToString(), Helix);
    Contains(writer.ToString(), "./eng/build.sh --restore");
    Require(!writer.ToString().Contains('\u001b') && !writer.ToString().Contains("##[", StringComparison.Ordinal));
});
Test("Gate keeps the check ID but omits an unverified check URL", () =>
{
    foreach (var url in new[] { null, "https://github.com/dotnet/sdk/runs/17", "https://github.com/dotnet/aspnetcore/runs/18",
        "https://github.com/dotnet/aspnetcore/runs/17\n::error::not trusted" })
    {
        using var writer = new StringWriter();
        WriteGateFailure(Gate(Api(checks: [Check(BuildReport, id: 17, htmlUrl: url)])), writer);
        var lines = SplitLines(writer.ToString());
        Contains(lines[0], $"Build Insights check run 17 on PR head {sha}");
        Contains(lines[1], "query the live Build Insights check run");
        Require(lines[2].StartsWith("::stop-commands::", StringComparison.Ordinal));
    }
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
        AzdoBuild + "/timeline?api-version=7.1" => Response(JsonSerializer.Serialize(new { records = new[] { new { id = AzdoTask, log = new { id = 183, url = "https://not-used.example/" } } } }), type: "application/json"),
        AzdoBuild + "/logs?api-version=7.1" => Response("""{"value":[{"id":183,"lineCount":3598}]}""", type: "application/json"),
        AzdoBuild + "/logs/183?api-version=7.1&startLine=3449&endLine=3598" => Response("task failed"),
        _ => throw new Exception($"Unexpected log request: {request.RequestUri}"),
    });
    using var client = new HttpClient(handler);
    Equal("task failed", await LogExcerpt.Fetch(LogExcerpt.Identify(Azdo)!, client));
    Equal(3, handler.Calls);
});
await TestAsync("An unavailable public log does not discard the failure", async () =>
{
    var handler = new FakeHttp(_ => Response("", HttpStatusCode.NotFound));
    using var client = new HttpClient(handler);
    var failure = new Failure("test", "Test", null, [], null, [], null, Helix);
    await LogExcerpt.Enrich([failure], client);
    Equal(1, handler.Calls);
    Contains(failure.LogExcerptStatus!, "unavailable");
});
await TestAsync("Azure direct log IDs enrich and render without a timeline lookup", async () =>
{
    const string azure = "https://dev.azure.com/dnceng-public/public/_apis/build/builds/1738212";
    var handler = new FakeHttp(request => request.RequestUri!.AbsoluteUri switch
    {
        azure + "/logs?api-version=7.1" => Response("""{"value":[{"id":2525,"lineCount":160}]}""", type: "application/json"),
        azure + "/logs/2525?api-version=7.1&startLine=11&endLine=160" => Response("direct log tail"),
        _ => throw new Exception($"Unexpected log request: {request.RequestUri}"),
    });
    using var client = new HttpClient(handler);
    var decision = Gate(Api());
    await LogExcerpt.Enrich(decision.Failures, client);
    Equal(2, handler.Calls);
    using var writer = new StringWriter();
    WriteGateFailure(decision, writer);
    Contains(writer.ToString(), "https://dev.azure.com/dnceng-public/public/_build/results?buildId=1738212&view=logs&l=2525");
    Contains(writer.ToString(), "direct log tail");
    Require(!writer.ToString().Contains("[link omitted]", StringComparison.Ordinal));
});
await TestAsync("An HTTP 200 log with an unexpected content type is unavailable", async () =>
{
    var handler = new FakeHttp(request => request.Method == HttpMethod.Head
        ? Response("bad") : Response("bad", type: "text/html"));
    using var client = new HttpClient(handler);
    var failure = new Failure("test", "Test", null, [], null, [], null, Helix);
    await LogExcerpt.Enrich([failure], client);
    Equal(2, handler.Calls);
    Equal(null, failure.LogExcerpt);
    Contains(failure.LogExcerptStatus!, "unavailable");
});
Test("Refreshed failures sharing a Helix log copy its excerpt only once", () =>
{
    var first = new Failure("test", "First", null, [], null, [], null, Helix);
    var second = first with { Name = "Second" };
    var enriched = second with { LogExcerpt = "shared log tail" };
    LogExcerpt.CopyExcerpts([first with { }, enriched], [first, second]);
    Equal("shared log tail", first.LogExcerpt);
    Equal(null, second.LogExcerpt);
});
Console.WriteLine($"Passed {passed} PR CI triage fixtures.");

Decision Gate(GitHubRequest api, string actor = "person", int attempt = 1) => EvaluateGate(Event(), 1, attempt, actor, api);
JsonElement Event() => ToJson(new { pull_request = Pr() });
JsonElement Completion(string conclusion, string app = "build-insights", string name = "Build Insights", string? head = null) =>
    ToJson(new { action = "completed", check_run = new { name, app = new { slug = app }, status = "completed", conclusion,
        head_sha = head ?? sha, pull_requests = Array.Empty<object>() } });
JsonElement Pr(string? head = null, string? currentBase = null, string target = "main", bool fork = false,
    int number = 7, string? assignee = "Copilot", string assigneeType = "Bot", string defaultBranch = "main",
    string state = "open", bool otherRepository = false) =>
    ToJson(new { number, state, changed_files = 1,
        assignees = assignee is null ? [] : new[] { new { login = assignee, type = assigneeType } },
        head = new { sha = head ?? sha, repo = new { id = fork || otherRepository ? 456 : 123, fork } },
        @base = new { sha = currentBase ?? baseSha, @ref = target, repo = new { id = 123, default_branch = defaultBranch } } });
JsonElement Check(string text, string conclusion = "failure", int id = 1, string? head = null, string? summary = null,
    string name = "Build Insights", string app = "build-insights", string? htmlUrl = null) =>
    ToJson(new { id, head_sha = head ?? sha, name, app = new { slug = app }, status = "completed", conclusion, html_url = htmlUrl,
        output = new { text, summary } });
JsonElement Run(long id = 1, string status = "completed", string? conclusion = "success", int attempt = 1) =>
    ToJson(new { id, status, conclusion, run_attempt = attempt, head_sha = sha, @event = "pull_request",
        path = ".github/workflows/pr-ci-agent-merge-gate.yml", pull_requests = new[] { Pr() } });
GitHubRequest Api(JsonElement? pr = null, JsonElement? files = null, JsonElement[]? checks = null,
    JsonElement[]? runs = null, JsonElement? jobs = null, JsonElement? earlier = null, JsonElement? latest = null) =>
    (resource, paginate) => resource switch
    {
        "pulls/7" when !paginate => pr ?? Pr(),
        "pulls/7/files?per_page=100" when paginate => files ?? Files("src/Fix.cs"),
        _ when resource.StartsWith($"commits/{sha}/check-runs?", StringComparison.Ordinal) && paginate =>
            ToJson(new[] { new { check_runs = checks ?? [Check(BuildReport)] } }),
        _ when resource.StartsWith("actions/workflows/pr-ci-agent-merge-gate.yml/runs?", StringComparison.Ordinal) && paginate =>
            ToJson(new[] { new { total_count = runs?.Length ?? 1, workflow_runs = runs ?? [Run()] } }),
        "actions/runs/1/attempts/1" when earlier.HasValue => earlier.Value,
        _ when resource.Contains("/jobs?", StringComparison.Ordinal) && runs is { Length: > 0 } =>
            jobs ?? ToJson(new { jobs = new[] { new { name = "build-insights", status = "completed",
                conclusion = runs[^1].Value("conclusion"), steps = new[] { new { name = "Evaluate Build Insights",
                    conclusion = runs[^1].Value("conclusion") } } } } }),
        "actions/runs/1" when runs is { Length: > 0 } => latest ?? runs[^1],
        _ => Unused(resource, paginate),
    };
static JsonElement Files(string path, string status = "modified", string? previous = null) =>
    ToJson(new[] { new[] { new { filename = path, status, previous_filename = previous } } });
static JsonElement ToJson<T>(T value) => JsonSerializer.SerializeToElement(value);
static JsonElement Unused(string resource, bool paginate) => throw new Exception($"Unexpected GitHub request: {resource}; paginate={paginate}");
static GitHubRequest BeforeDecision(GitHubRequest github) => (resource, paginate) =>
    resource == "pulls/7" || resource.StartsWith("actions/workflows/", StringComparison.Ordinal)
        ? github(resource, paginate) : Unused(resource, paginate);
static void NoRerun(long id) => throw new Exception($"Unexpected rerun of gate {id}.");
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
static void Contains(string value, string expected) => Require(value.Contains(expected, StringComparison.Ordinal), $"Missing '{expected}' in '{value}'.");
static void Equal<T>(T expected, T actual) => Require(EqualityComparer<T>.Default.Equals(expected, actual), $"Expected {expected}; got {actual}.");
static void Require(bool condition, string message = "Assertion failed.")
{
    if (!condition)
    {
        throw new Exception(message);
    }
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
