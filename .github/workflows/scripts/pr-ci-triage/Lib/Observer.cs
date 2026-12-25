// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

internal delegate JsonElement GitHubRequest(string resource, bool paginate = false);

internal static partial class Triage
{
    internal const string Label = "bi-ci-failure";
    internal const int WakeExitCode = 42;
    internal const int PollLimit = 12;

    internal static string Env(string name) =>
        Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException($"Missing {name}.");

    internal static JsonElement Json(string value) => JsonSerializer.Deserialize<JsonElement>(value);
    internal static JsonElement ReadEvent() => Json(File.ReadAllText(Env("GITHUB_EVENT_PATH")));

    internal static string Serialize<T>(T value, bool indented = false) => JsonSerializer.Serialize(value, new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = indented,
    });

    private static Process StartGh(IEnumerable<string> arguments, bool capture)
    {
        var info = new ProcessStartInfo("gh") { UseShellExecute = false, RedirectStandardOutput = capture };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        return Process.Start(info) ?? throw new InvalidOperationException("Could not start gh.");
    }

    internal static JsonElement GitHub(string resource, bool paginate = false)
    {
        string[] args = ["api", $"repos/{Env("GITHUB_REPOSITORY")}/{resource}"];
        using var process = StartGh(paginate ? [.. args, "--paginate", "--slurp"] : args, capture: true);
        var response = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"gh api failed for {resource} (exit {process.ExitCode}).");
        }

        return Json(response);
    }

    internal static bool DeleteLabel(int number)
    {
        using var process = StartGh(["api", "--method", "DELETE", $"repos/{Env("GITHUB_REPOSITORY")}/issues/{number}/labels/{Label}"], capture: false);
        process.WaitForExit();
        return process.ExitCode == 0;
    }

    internal static string? Value(this JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) ? value.GetString() : null;

    private static string? Head(JsonElement pr) => pr.GetProperty("head").Value("sha");

    internal static bool IsSameRepository(JsonElement pr)
    {
        var head = pr.GetProperty("head").GetProperty("repo");
        return head.ValueKind != JsonValueKind.Null && !head.GetProperty("fork").GetBoolean()
            && head.GetProperty("id").GetInt64() == pr.GetProperty("base").GetProperty("repo").GetProperty("id").GetInt64();
    }

    internal static bool IsBuildInsights(JsonElement check, string? head) =>
        check.Value("head_sha") == head && check.Value("name") == "Build Insights" && check.GetProperty("app").Value("slug") == "build-insights";

    internal static JsonElement LatestCheck(string head, GitHubRequest github) =>
        github($"commits/{head}/check-runs?check_name=Build%20Insights&per_page=100", paginate: true)
            .EnumerateArray().SelectMany(page => page.GetProperty("check_runs").EnumerateArray())
            .Where(check => IsBuildInsights(check, head)).OrderByDescending(check => check.GetProperty("id").GetInt64()).FirstOrDefault();

    internal static bool IsFailure(JsonElement check) => check.Value("status") == "completed" && check.Value("conclusion") == "failure";

    internal static Candidate[] Select(string name, JsonElement payload, GitHubRequest github)
    {
        if (name == "workflow_dispatch")
        {
            var input = payload.GetProperty("inputs").GetProperty("pr_number");
            return [new(int.Parse(input.ToString(), System.Globalization.CultureInfo.InvariantCulture), "")];
        }

        if (name == "check_run")
        {
            var check = payload.GetProperty("check_run");
            var sha = check.Value("head_sha")!;
            if (!IsBuildInsights(check, sha) || check.Value("conclusion") != "failure")
            {
                return [];
            }

            return github($"commits/{sha}/pulls?per_page=100", paginate: true)
                .EnumerateArray().SelectMany(page => page.EnumerateArray())
                .Where(pr => IsCurrent(pr, sha)).Select(pr => new Candidate(pr.GetProperty("number").GetInt32(), sha)).ToArray();
        }

        if (name == "schedule")
        {
            return github($"pulls?state=open&sort=updated&direction=desc&per_page={PollLimit}")
                .EnumerateArray().Where(IsSameRepository)
                .Select(pr => new Candidate(pr.GetProperty("number").GetInt32(), Head(pr)!)).ToArray();
        }

        throw new ArgumentException($"Unexpected observer event: {name}.");
    }

    internal static (Evidence? Evidence, string? Reason) Collect(string number, string expectedSha, GitHubRequest github)
    {
        if (!Regex.IsMatch(number, @"\A[1-9][0-9]*\z"))
        {
            throw new ArgumentException("pr_number must be a positive integer.");
        }

        var pr = github($"pulls/{number}");
        if (pr.Value("state") != "open")
        {
            return (null, $"PR #{number} is no longer open.");
        }
        if (!IsSameRepository(pr))
        {
            return (null, $"PR #{number} does not have a non-fork head in the same repository.");
        }

        var head = Head(pr)!;
        if (expectedSha.Length != 0 && head != expectedSha)
        {
            return (null, $"PR #{number} moved to a different head.");
        }

        var check = LatestCheck(head, github);
        if (!IsFailure(check))
        {
            return (null, $"No completed Build Insights failure for {head}.");
        }

        var output = check.GetProperty("output");
        foreach (var field in new[] { "text", "summary" })
        {
            if (output.Value(field) is { Length: > 0 } report)
            {
                var parsed = ParseReport(report);
                if (parsed.Known.Count + parsed.Builds.Count + parsed.Tests.Count != 0)
                {
                    return (BuildEvidence(pr, check, parsed), null);
                }
            }
        }

        return (null, $"No recognized failure rows in {check.Value("html_url")}.");
    }

    private static bool IsCurrent(JsonElement pr, string sha) => pr.Value("state") == "open" && Head(pr) == sha && IsSameRepository(pr);
    private static bool HasLabel(JsonElement pr) => pr.GetProperty("labels").EnumerateArray().Any(label => label.Value("name") == Label);

    internal static string? CurrentBundle(JsonElement pages, string sha)
    {
        var prefix = $"{Marker}\n{WakeMarker(sha)}\n";
        return pages.EnumerateArray().SelectMany(page => page.EnumerateArray())
            .Where(comment => comment.TryGetProperty("user", out var user) && user.Value("login") == "github-actions[bot]")
            .Select(comment => comment.Value("body")).FirstOrDefault(body => body?.StartsWith(prefix, StringComparison.Ordinal) == true);
    }

    internal static int Wake(JsonElement payload, GitHubRequest github, Func<int, bool> deleteLabel, TextWriter output)
    {
        var pr = payload.GetProperty("pull_request");
        var number = pr.GetProperty("number").GetInt32();
        var sha = Head(pr)!;
        var labeled = payload.Value("action") == "labeled";
        if (labeled && payload.GetProperty("label").Value("name") != Label)
        {
            return 0;
        }

        var current = github($"pulls/{number}");
        if (!IsCurrent(current, sha) || !HasLabel(current))
        {
            return 0;
        }

        var pages = github($"issues/{number}/comments?per_page=100", paginate: true);
        var bundle = CurrentBundle(pages, sha);
        current = github($"pulls/{number}");
        if (!IsCurrent(current, sha) || !HasLabel(current))
        {
            return 0;
        }

        if (!labeled)
        {
            if (bundle is null && !deleteLabel(number))
            {
                output.WriteLine("Could not remove the stale Build Insights label.");
            }
            return 0;
        }

        if (bundle is null || !IsFailure(LatestCheck(sha, github)))
        {
            return 0;
        }

        output.WriteLine($"Build Insights reported unmatched CI failures for PR #{number} at {sha}.");
        foreach (var line in SplitLines(bundle).Skip(2))
        {
            output.WriteLine($"  | {line}");
        }
        output.WriteLine("Linux managed test repro (substitute the failing project path):");
        output.WriteLine("""  ./eng/build.sh --restore --build --test --build-managed --projects "$PWD/path/to/Failing.Tests.csproj" """.TrimEnd());
        return WakeExitCode;
    }
}

internal sealed record Candidate(int Number, string Sha);
