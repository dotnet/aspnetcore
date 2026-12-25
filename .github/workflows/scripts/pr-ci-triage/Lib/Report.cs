// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

internal sealed record PullRequest(int Number, string HeadSha, string BaseSha);
internal sealed record Source(string Name, string Url, string Status, string Conclusion);
internal sealed record Issue(string Title, string Url);
internal sealed record Subresult(string Name, string? Exception, string? Stack);
internal sealed record History(string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FailureRatePercent = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Url = null);
internal sealed record Failure(string Kind, string Name, string? Pipeline, IReadOnlyList<Issue> KnownIssues,
    string? Error, IReadOnlyList<string?> Errors, string? Stack, IReadOnlyList<Subresult> Subresults,
    string? DetailsUrl, string? ConsoleUrl, History History)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LogExcerpt { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LogExcerptStatus { get; set; }
}
internal sealed record Completeness(int ReportedTestFailures, int ListedTestFailures, int HiddenTestFailures,
    int UnlistedTestFailures, int HistoryNotReported, int CheckOutputLength, bool CheckOutputPossiblyTruncated, int FieldCharacterLimit);
internal sealed record Evidence(int SchemaVersion, PullRequest Pr, Source Source, List<Failure> Failures, Completeness Completeness);
internal sealed record KnownRow(string Kind, string Name, string DetailsUrl, Issue[] Issues);
internal sealed record BuildRow(string Name, string? DetailsUrl, string?[] Errors);
internal sealed record TestRow(string Name, string? Pipeline, string? Exception, string? Stack, Subresult[] Subresults,
    string? DetailsUrl, string? ConsoleUrl, History History);
internal sealed record Report(List<KnownRow> Known, List<TestRow> Tests, List<BuildRow> Builds, int ReportedTests, int HiddenTests);

internal static partial class Triage
{
    internal const int CheckOutputNearLimit = 65535 - 1024;
    internal const int FieldLimit = 2000;
    private static Regex HtmlPattern(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex Section = HtmlPattern(@"<h2\b[^>]*>(.*?)</h2>");
    private static readonly Regex Pipeline = HtmlPattern(@":small_blue_diamond:\s*<a\b[^>]*>\s*<b>\s*\[All failing tests from ([^\]<]+)\]\s*</b>");
    private static readonly Regex Hidden = HtmlPattern(@":warning:\s*(\d+) failing tests? not displayed");
    private static readonly Regex Test = HtmlPattern(@"<summary>\s*:x:\s*<b>(.*?)</b>(.*?)</summary>");
    private static readonly Regex Build = HtmlPattern(@"<h4\b[^>]*>(.*?)</h4>");
    private static readonly Regex Anchor = HtmlPattern("""<a\s+href="([^"]*)"[^>]*>(.*?)</a>""");
    private static readonly Regex Field = HtmlPattern(@"<dt>\s*([^<>]+?)\s*</dt>\s*<dd>\s*<pre>(.*?)</pre>\s*</dd>");
    private static readonly Regex Result = HtmlPattern(@":x:\s*<b>(.*?)</b>");
    private static readonly Regex Error = HtmlPattern(@"<ul>\s*:x:(.*?)</ul>");
    private static readonly Regex Crash = HtmlPattern(@"<blockquote>(.*?)</blockquote>");
    private static readonly Regex Rate = HtmlPattern(@"\A\[(\d+(?:\.\d+)?)% failure rate\]\z");

    private static string Text(string value) => WebUtility.HtmlDecode(Regex.Replace(value, "<[^>]*>", "")).Trim();
    private static string? Clip(string? value) => string.IsNullOrEmpty(value) ? null : value[..Math.Min(value.Length, FieldLimit)];
    private static (string Label, string Url)[] Links(string value) =>
        Anchor.Matches(value).Select(match => (Text(match.Groups[2].Value), WebUtility.HtmlDecode(match.Groups[1].Value))).ToArray();

    private static IEnumerable<(Match Match, string Body)> Rows(string value, Regex pattern)
    {
        var matches = pattern.Matches(value);
        for (var index = 0; index < matches.Count; index++)
        {
            var match = matches[index];
            var end = index + 1 < matches.Count ? matches[index + 1].Index : value.Length;
            yield return (match, value[(match.Index + match.Length)..end]);
        }
    }

    private static Subresult Fields(string name, string body)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in Field.Matches(body))
        {
            fields[match.Groups[1].Value] = Text(match.Groups[2].Value);
        }

        return new(name, Clip(fields.GetValueOrDefault("exception message")),
            Clip(fields.GetValueOrDefault("callstack")) ?? Clip(fields.GetValueOrDefault("stack trace")));
    }

    internal static Report ParseReport(string report)
    {
        var known = new List<KnownRow>();
        var tests = new List<TestRow>();
        var builds = new List<BuildRow>();
        var reported = 0;
        var hidden = 0;
        foreach (var (heading, section) in Rows(report, Section))
        {
            var title = Text(heading.Groups[1].Value).ToLowerInvariant();
            var knownKind = Regex.Match(title, @"\Aknown (\w+) errors(?: \([^)]+\))?\z");
            if (knownKind.Success)
            {
                foreach (Match match in Error.Matches(section))
                {
                    var links = Links(match.Groups[1].Value);
                    if (links.Length == 0)
                    {
                        continue;
                    }
                    var (name, details) = links[0];
                    var issues = links.Skip(1).Where(link => Regex.IsMatch(link.Url, @"\Ahttps://github\.com/[^/]+/[^/]+/issues/[1-9]\d*\z"))
                        .Select(link => new Issue(link.Label, link.Url)).ToArray();
                    if (issues.Length != 0 && !known.Any(row => row.Name == name && row.Issues.SequenceEqual(issues)))
                    {
                        known.Add(new(knownKind.Groups[1].Value, name, details, issues));
                    }
                }
            }
            else if (title == "test failures" || title.StartsWith("test failures (", StringComparison.Ordinal))
            {
                var count = Regex.Match(title, @"\Atest failures \((\d+) tests? failed\)");
                reported += count.Success ? int.Parse(count.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
                hidden += Hidden.Matches(section).Sum(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture));
                var pipelines = Rows(section, Pipeline).Select(row => (Name: (string?)Text(row.Match.Groups[1].Value), row.Body)).ToArray();
                foreach (var (pipeline, pipelineBody) in pipelines.Length == 0 ? [(null, section)] : pipelines)
                {
                    foreach (var (test, body) in Rows(pipelineBody, Test))
                    {
                        var links = Links(test.Groups[2].Value);
                        var name = Text(test.Groups[1].Value);
                        var firstResult = Result.Match(body);
                        var fields = Fields(name, firstResult.Success ? body[..firstResult.Index] : body);
                        var crash = Crash.Match(body);
                        var history = links.Select(link => (Match: Rate.Match(link.Label), link.Url)).FirstOrDefault(link => link.Match.Success);
                        tests.Add(new(name, pipeline, fields.Exception ?? (crash.Success ? Clip(Text(crash.Groups[1].Value)) : null),
                            fields.Stack, Rows(body, Result).Select(row => Fields(Text(row.Match.Groups[1].Value), row.Body)).ToArray(),
                            links.LastOrDefault(link => link.Label == "[Details]").Url, links.LastOrDefault(link => link.Label == "[Console]").Url,
                            history.Match is { } rate ? new("reported", rate.Groups[1].Value, history.Url) : new("not_reported")));
                    }
                }
            }
            else if (title == "build failures" || title.StartsWith("build failures (", StringComparison.Ordinal))
            {
                foreach (var (build, body) in Rows(section, Build))
                {
                    var headingText = build.Groups[1].Value;
                    builds.Add(new(Text(headingText).TrimEnd('/').Trim(), Links(headingText).LastOrDefault().Url,
                        Error.Matches(body).Select(error => Clip(Text(error.Groups[1].Value))).ToArray()));
                }
            }
        }

        return new(known, tests, builds, reported, hidden);
    }

    internal static Evidence BuildEvidence(JsonElement pr, JsonElement check, Report parsed)
    {
        var issues = parsed.Known.ToLookup(item => item.Name, item => item.Issues, StringComparer.Ordinal);
        Issue[] Issues(string name) => issues[name].SelectMany(group => group).ToArray();
        var failures = new List<Failure>();
        var joined = new HashSet<string>(StringComparer.Ordinal);
        foreach (var build in parsed.Builds)
        {
            failures.Add(new("build", build.Name, null, Issues(build.Name), build.Errors.FirstOrDefault(),
                build.Errors, null, [], build.DetailsUrl, null, new("not_applicable")));
            joined.Add(build.Name);
        }
        foreach (var test in parsed.Tests)
        {
            failures.Add(new("test", test.Name, test.Pipeline, Issues(test.Name), test.Exception,
                test.Exception is null ? [] : [test.Exception], test.Stack, test.Subresults, test.DetailsUrl, test.ConsoleUrl, test.History));
            joined.Add(test.Name);
        }
        foreach (var item in parsed.Known)
        {
            if (joined.Add(item.Name))
            {
                failures.Add(new(item.Kind is "test" or "build" ? item.Kind : "unknown", item.Name, null, Issues(item.Name),
                    null, [], null, [], item.DetailsUrl, null, new(item.Kind == "test" ? "not_reported" : "not_applicable")));
            }
        }

        var output = check.GetProperty("output");
        var length = Math.Max(output.Value("text")?.Length ?? 0, output.Value("summary")?.Length ?? 0);
        return new(1, new(pr.GetProperty("number").GetInt32(), Head(pr)!, pr.GetProperty("base").Value("sha")!),
            new("Build Insights check run", check.Value("html_url")!, check.Value("status")!, check.Value("conclusion")!),
            failures, new(parsed.ReportedTests, parsed.Tests.Count, parsed.HiddenTests,
                Math.Max(parsed.ReportedTests - parsed.Tests.Count, 0), failures.Count(failure => failure.History.Status == "not_reported"),
                length, length >= CheckOutputNearLimit, FieldLimit));
    }
}
