// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

internal enum ResultKind { NoSignal, Signal, BuildInsightsPassed }
internal sealed record CheckSource(long Id, string Head, string? Url);
internal sealed record Decision(ResultKind Kind, string Reason, Failure[] Failures, CheckSource? Source = null);
internal sealed record Pull(int Number, string Head, string Base, long Repository, int FileCount);

internal static partial class Triage
{
    private static string? Head(JsonElement pr) => pr.GetProperty("head").Value("sha");
    private static string? Base(JsonElement pr) => pr.GetProperty("base").Value("sha");
    private static bool IsSha(string? sha) => sha is not null && Regex.IsMatch(sha, @"\A[0-9a-f]{40}\z");

    private static (Pull? Pull, string Reason) CurrentPull(int number, string? head, string? baseSha, GitHubRequest github)
    {
        var pr = github($"pulls/{number}");
        if (CandidateBlockReason(pr) is { } reason)
        {
            return (null, reason);
        }

        var currentHead = Head(pr);
        var currentBase = Base(pr);
        if (!IsSha(currentHead) || !IsSha(currentBase) ||
            (head is not null && currentHead != head) || (baseSha is not null && currentBase != baseSha))
        {
            return (null, "The pull request commits changed or could not be verified.");
        }

        return (new(number, currentHead!, currentBase!, pr.GetProperty("base").GetProperty("repo").GetProperty("id").GetInt64(),
            pr.GetProperty("changed_files").GetInt32()), "");
    }

    private static string? CandidateBlockReason(JsonElement pr)
    {
        if (pr.Value("state") != "open")
        {
            return "The pull request is not open.";
        }
        var target = pr.GetProperty("base");
        var repo = target.GetProperty("repo");
        var source = pr.GetProperty("head").GetProperty("repo");
        var repoId = repo.GetProperty("id").GetInt64();
        if (source.ValueKind != JsonValueKind.Object || source.GetProperty("fork").GetBoolean() || source.GetProperty("id").GetInt64() != repoId)
        {
            return "The pull request head is not in this repository.";
        }
        if (target.Value("ref") != "main" || target.Value("ref") != repo.Value("default_branch"))
        {
            return "The pull request does not target the default branch, main.";
        }
        if (!pr.TryGetProperty("assignees", out var assignees) || assignees.ValueKind != JsonValueKind.Array ||
            !assignees.EnumerateArray().Any(assignee => assignee.Value("login") == "Copilot" && assignee.Value("type") == "Bot"))
        {
            return "The Copilot bot is not assigned to the pull request.";
        }

        return null;
    }

    private static string? FileBlockReason(JsonElement pages, int expectedCount)
    {
        var files = pages.EnumerateArray().SelectMany(page => page.EnumerateArray()).ToArray();
        if (pages.GetArrayLength() == 0 || files.Length != expectedCount ||
            files.Select(file => file.Value("filename")).Distinct(StringComparer.Ordinal).Count() != expectedCount)
        {
            return "GitHub did not return the complete pull request file list.";
        }
        foreach (var file in files)
        {
            var path = file.Value("filename");
            var previous = file.Value("previous_filename");
            var status = file.Value("status");
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(status) ||
                ((status is "renamed" or "copied") && string.IsNullOrEmpty(previous)))
            {
                return "GitHub did not return complete pull request file details.";
            }
            if (IsWorkflowFile(path) || IsWorkflowFile(previous))
            {
                return "The pull request changes a workflow, an action, or a gate script.";
            }
        }

        return null;
    }

    private static bool IsWorkflowFile(string? path) => path is not null &&
        (path.StartsWith(".github/workflows/", StringComparison.OrdinalIgnoreCase) ||
         path.StartsWith(".github/actions/", StringComparison.OrdinalIgnoreCase));

    private static JsonElement LatestCheck(string head, GitHubRequest github) =>
        github($"commits/{head}/check-runs?check_name=Build%20Insights&filter=all&per_page=100", paginate: true)
            .EnumerateArray().SelectMany(page => page.GetProperty("check_runs").EnumerateArray())
            .Where(check => check.Value("head_sha") == head && check.Value("name") == "Build Insights" &&
                check.GetProperty("app").Value("slug") == "build-insights")
            .OrderByDescending(check => check.GetProperty("id").GetInt64()).FirstOrDefault();

    private static Decision NoSignal(string reason) => new(ResultKind.NoSignal, reason, []);

    internal static Decision Decide(int number, string head, string? baseSha, GitHubRequest github)
    {
        var (pr, reason) = CurrentPull(number, head, baseSha, github);
        if (pr is null)
        {
            return NoSignal(reason);
        }
        if (FileBlockReason(github($"pulls/{number}/files?per_page=100", paginate: true), pr.FileCount) is { } blocked)
        {
            return NoSignal(blocked);
        }

        var check = LatestCheck(head, github);
        var (current, currentReason) = CurrentPull(number, head, pr.Base, github);
        if (current != pr)
        {
            return NoSignal(current is null ? currentReason : "The pull request file count changed.");
        }
        if (check.Value("status") != "completed")
        {
            return NoSignal("No completed Build Insights check for this head.");
        }
        if (check.Value("conclusion") == "success")
        {
            return new(ResultKind.BuildInsightsPassed, "Build Insights passed for this head.", []);
        }
        if (check.Value("conclusion") != "failure")
        {
            return NoSignal("Build Insights did not report a failure.");
        }

        var output = check.GetProperty("output");
        var fields = new[] { output.Value("text"), output.Value("summary") };
        var report = string.Join('\n', fields.Distinct(StringComparer.Ordinal));
        if (Regex.IsMatch(report, @"pipelines?(?:\(s\))?\s+will be analyzed once they finish", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            return NoSignal("Build Insights is still waiting for pipelines to finish.");
        }
        if (fields.Any(field => field?.Length >= 64511))
        {
            return NoSignal("The Build Insights report may be truncated.");
        }

        var decision = ParseFailures(report);
        if (decision.Kind == ResultKind.Signal)
        {
            var id = check.GetProperty("id").GetInt64();
            var canonicalUrl = $"https://github.com/dotnet/aspnetcore/runs/{id.ToString(CultureInfo.InvariantCulture)}";
            return decision with { Source = new(id, head, check.Value("html_url") == canonicalUrl ? canonicalUrl : null) };
        }

        return decision;
    }

    internal static void Report(string reason)
    {
        Console.WriteLine(reason);
        if (Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { Length: > 0 } path)
        {
            File.AppendAllText(path, $"- {reason}\n");
        }
    }
}
