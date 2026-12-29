// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static partial class Triage
{
    internal const int WakeExitCode = 42;
    private const string GatePath = ".github/workflows/pr-ci-agent-merge-gate.yml";
    private const string GateStep = "Evaluate Build Insights";

    private static bool EarlierFailure(long runId, int attempt, GitHubRequest github)
    {
        for (var previous = attempt - 1; previous > 0; previous--)
        {
            var run = github($"actions/runs/{runId}/attempts/{previous}");
            if (run.Value("status") != "completed" || run.GetProperty("run_attempt").GetInt32() != previous)
            {
                throw new InvalidOperationException("Could not verify an earlier gate attempt.");
            }
            if (run.Value("conclusion") == "failure")
            {
                return true;
            }
        }

        return false;
    }

    internal static Decision EvaluateGate(JsonElement payload, long runId, int attempt,
        string actor, GitHubRequest github)
    {
        var pr = payload.GetProperty("pull_request");
        var number = pr.GetProperty("number").GetInt32();
        var head = Head(pr) ?? "";
        var decision = Decide(number, head, null, github);
        if (decision.Kind == ResultKind.Signal && attempt == 1)
        {
            var repository = pr.GetProperty("base").GetProperty("repo").GetProperty("id").GetInt64();
            if (GateRuns(head, github).Any(run => MatchesPull(run, number, head, repository) && FailedOtherRun(run, runId, github)))
            {
                return NoSignal("The gate already failed for this head.");
            }
        }
        if (decision.Kind == ResultKind.Signal && actor == "github-actions[bot]" && EarlierFailure(runId, attempt, github))
        {
            return NoSignal("A bot reran a gate that already failed. This attempt clears the gate.");
        }

        return decision;
    }

    private static JsonElement[] GateRuns(string sha, GitHubRequest github)
    {
        var pages = github($"actions/workflows/pr-ci-agent-merge-gate.yml/runs?head_sha={sha}&event=pull_request&per_page=100", paginate: true);
        var runs = pages.EnumerateArray().SelectMany(page => page.GetProperty("workflow_runs").EnumerateArray()).ToArray();
        if (pages.GetArrayLength() == 0 || pages[0].GetProperty("total_count").GetInt32() != runs.Length)
        {
            throw new InvalidOperationException("Could not read the complete gate run history.");
        }

        return runs.Where(run => run.Value("event") == "pull_request" && run.Value("head_sha") == sha && run.Value("path") == GatePath).ToArray();
    }

    private static bool FailedOtherRun(JsonElement run, long runId, GitHubRequest github)
    {
        var id = run.GetProperty("id").GetInt64();
        return id != runId && (run.Value("conclusion") == "failure" || EarlierFailure(id, run.GetProperty("run_attempt").GetInt32(), github));
    }

    private static bool MatchesPull(JsonElement run, Pull pull) => MatchesPull(run, pull.Number, pull.Head, pull.Repository);

    private static bool MatchesPull(JsonElement run, int number, string head, long repository) =>
        run.GetProperty("pull_requests").EnumerateArray().Any(pr =>
            pr.GetProperty("number").GetInt32() == number && Head(pr) == head &&
            pr.GetProperty("head").GetProperty("repo").GetProperty("id").GetInt64() == repository &&
            pr.GetProperty("base").GetProperty("repo").GetProperty("id").GetInt64() == repository);

    internal static string? RelayHead(string eventName, JsonElement payload)
    {
        if (eventName == "workflow_dispatch")
        {
            return null;
        }

        if (eventName == "check_run" && payload.Value("action") == "completed" &&
            payload.TryGetProperty("check_run", out var check) && check.Value("status") == "completed" &&
            check.Value("name") == "Build Insights" && check.TryGetProperty("app", out var app) &&
            app.Value("slug") == "build-insights" && check.Value("conclusion") is "failure" or "success" &&
            check.Value("head_sha") is { } head && IsSha(head))
        {
            return head;
        }

        throw new InvalidOperationException("The relay requires a completed Build Insights success or failure, or a manual dispatch.");
    }

    internal static int[] DiscoverPulls(GitHubRequest github, string? expectedHead = null) =>
        github("pulls?state=open&base=main&sort=updated&direction=desc&per_page=100", paginate: true)
            .EnumerateArray().SelectMany(page => page.EnumerateArray())
            .Where(pr => CandidateBlockReason(pr) is null && (expectedHead is null || Head(pr) == expectedHead))
            .Select(pr => pr.GetProperty("number").GetInt32())
            .Distinct().ToArray();

    internal static string Relay(int number, GitHubRequest github, Action<long> rerun, string? expectedHead = null)
    {
        var (pull, reason) = CurrentPull(number, expectedHead, null, github);
        if (pull is null)
        {
            return reason;
        }

        var runs = GateRuns(pull.Head, github).Where(run => MatchesPull(run, pull)).ToArray();
        if (runs.Length == 0)
        {
            return "No matching gate run. Run the relay manually once the gate has completed.";
        }
        var run = runs.MaxBy(item => item.GetProperty("id").GetInt64());
        var status = run.Value("status");
        var conclusion = run.Value("conclusion");
        if (status == "action_required" || conclusion == "action_required")
        {
            return "The gate is held. A person must approve it.";
        }
        if (status != "completed")
        {
            return "The gate is queued or running. Run the relay manually once the gate has completed.";
        }

        var decision = Decide(number, pull.Head, pull.Base, github);
        if (decision.Kind == ResultKind.NoSignal)
        {
            return decision.Reason;
        }

        var id = run.GetProperty("id").GetInt64();
        var attempt = run.GetProperty("run_attempt").GetInt32();
        var jobs = github($"actions/runs/{id}/attempts/{attempt}/jobs?per_page=100");
        var executed = jobs.GetProperty("jobs").EnumerateArray().Where(job =>
            job.Value("status") == "completed" && job.Value("conclusion") is not (null or "skipped" or "action_required")).ToArray();
        if (executed.Length == 0)
        {
            return "No gate jobs executed. A person must approve the run if it is held.";
        }
        if (conclusion is not ("success" or "failure") || !executed.Any(job => job.Value("name") == "build-insights" &&
            job.GetProperty("steps").EnumerateArray().Any(step => step.Value("name") == GateStep && step.Value("conclusion") == conclusion)))
        {
            return "No executed gate step matches the run's conclusion.";
        }

        var cleanup = conclusion == "failure" && decision.Kind == ResultKind.BuildInsightsPassed;
        if (!cleanup)
        {
            if (conclusion != "success" || decision.Kind != ResultKind.Signal)
            {
                return decision.Reason + " No gate rerun is needed.";
            }
            if (EarlierFailure(id, attempt, github) || runs.Any(other => FailedOtherRun(other, id, github)))
            {
                return "The gate already failed for this head.";
            }
        }

        var latestDecision = Decide(number, pull.Head, pull.Base, github);
        if (latestDecision.Kind != decision.Kind)
        {
            return latestDecision.Reason + " The decision changed; no gate rerun was requested.";
        }
        var latest = github($"actions/runs/{id}");
        if (latest.Value("status") != "completed" || latest.Value("conclusion") != conclusion ||
            latest.GetProperty("run_attempt").GetInt32() != attempt || !MatchesPull(latest, pull))
        {
            return "The gate changed while the relay was checking it.";
        }

        rerun(id);
        return cleanup ? "Requested a gate rerun to clear the previous failure." : "Requested a gate rerun for an unmatched failure.";
    }

    internal static string[] SplitLines(string value) => Regex.Split(value, @"\r\n|[\n\r\v\f\x1c-\x1e\x85\u2028\u2029]");

    internal static void WriteGateFailure(Decision decision, TextWriter output)
    {
        if (decision.Kind != ResultKind.Signal || decision.Source is not { } source)
        {
            throw new InvalidOperationException("The gate failure requires a verified Build Insights check.");
        }

        output.WriteLine($"This gate failed because of the Build Insights check run {source.Id.ToString(CultureInfo.InvariantCulture)} on PR head {source.Head}.");
        if (source.Url is { } url)
        {
            output.WriteLine(url);
        }
        output.WriteLine("For full failure details, query the live Build Insights check run on this PR.");
        WriteFailureDetails(decision.Failures, output);
    }

    private static void WriteFailureDetails(IEnumerable<Failure> failures, TextWriter output)
    {
        var token = Guid.NewGuid().ToString("N");
        output.WriteLine($"::stop-commands::{token}");
        try
        {
            foreach (var failure in failures.Take(20))
            {
                Line($"{failure.Kind}: {failure.Name}");
                Line(failure.Pipeline);
                Line(failure.FailureRate is { } rate ? $"Build Insights historical rate: {rate}%" : null);
                foreach (var error in failure.Errors)
                {
                    Line(error);
                }
                Line(failure.Stack);
                foreach (var item in failure.Subresults)
                {
                    Line(item.Name);
                    Line(item.Exception);
                    Line(item.Stack);
                }
                Line(failure.DetailsUrl);
                Line(failure.ConsoleUrl);
                Line(failure.LogExcerpt);
                Line(failure.LogExcerptStatus);
            }
            output.WriteLine("Linux managed test repro (replace the placeholder with the failing project):");
            output.WriteLine("""  ./eng/build.sh --restore --build --test --build-managed --projects "$PWD/path/to/Failing.Tests.csproj" """.TrimEnd());
        }
        finally
        {
            output.WriteLine($"::{token}::");
        }

        void Line(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }
            foreach (var line in SplitLines(text))
            {
                var clean = new string(line.Where(ch => !char.IsControl(ch) && char.GetUnicodeCategory(ch) != UnicodeCategory.Format).ToArray());
                clean = Regex.Replace(clean, @"(?:[a-z][a-z0-9+.-]*://|www\.)[^\s<>""']+", match =>
                    LogExcerpt.Identify(match.Value) is not null ? match.Value : "[link omitted]",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                output.WriteLine("  | " + clean.Replace("##[", "# #[", StringComparison.Ordinal));
            }
        }
    }
}
