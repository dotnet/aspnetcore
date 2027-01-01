// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

internal sealed record Subresult(string Name, string? Exception, string? Stack);
internal sealed record Failure(string Kind, string Name, string? Pipeline, string?[] Errors, string? Stack,
    Subresult[] Subresults, string? DetailsUrl, string? ConsoleUrl, string? FailureRate = null)
{
    public string? LogExcerpt { get; set; }
    public string? LogExcerptStatus { get; set; }
}

internal static partial class Triage
{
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

    internal static Decision ParseFailures(string report)
    {
        var known = new HashSet<(string Kind, string Name)>();
        var failures = new List<Failure>();
        var reported = 0;
        var hidden = 0;
        var tests = 0;
        foreach (var (heading, section) in Rows(report, Section))
        {
            var title = Text(heading.Groups[1].Value).ToLowerInvariant();
            var knownKind = Regex.Match(title, @"\Aknown (\w+) errors(?: \([^)]+\))?\z");
            if (title.StartsWith("known ", StringComparison.Ordinal))
            {
                var entries = Error.Matches(section);
                if (!knownKind.Success || knownKind.Groups[1].Value is not ("build" or "test") ||
                    entries.Count == 0 || Regex.Matches(section, @":x:").Count != entries.Count)
                {
                    return NoSignal("Build Insights reported known errors in an unrecognized format.");
                }
                foreach (Match match in entries)
                {
                    var links = Links(match.Groups[1].Value);
                    if (links.Length < 2 || links[0].Label.Length == 0 ||
                        !links.Skip(1).Any(link => Regex.IsMatch(link.Url, @"\Ahttps://github\.com/[^/]+/[^/]+/issues/[1-9]\d*\z")))
                    {
                        return NoSignal("Build Insights did not identify the issue for a known failure.");
                    }
                    known.Add((knownKind.Groups[1].Value, links[0].Label));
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
                        var error = fields.Exception ?? (crash.Success ? Clip(Text(crash.Groups[1].Value)) : null);
                        failures.Add(new("test", name, pipeline, error is null ? [] : [error], fields.Stack,
                            Rows(body, Result).Select(row => Fields(Text(row.Match.Groups[1].Value), row.Body)).ToArray(),
                            links.LastOrDefault(link => link.Label == "[Details]").Url, links.LastOrDefault(link => link.Label == "[Console]").Url,
                            history.Match?.Groups[1].Value));
                        tests++;
                    }
                }
            }
            else if (title == "build failures" || title.StartsWith("build failures (", StringComparison.Ordinal))
            {
                foreach (var (build, body) in Rows(section, Build))
                {
                    var headingText = build.Groups[1].Value;
                    failures.Add(new("build", Text(headingText).TrimEnd('/').Trim(), null,
                        Error.Matches(body).Select(error => Clip(Text(error.Groups[1].Value))).ToArray(),
                        null, [], Links(headingText).LastOrDefault().Url, null));
                }
            }
        }

        if (reported > tests + hidden || failures.Any(failure => string.IsNullOrWhiteSpace(failure.Name)))
        {
            return NoSignal("Build Insights reported failures in an unrecognized format.");
        }
        if (failures.Any(failure => known.Any(item =>
            string.Equals(item.Name, failure.Name, StringComparison.OrdinalIgnoreCase) ||
            (item.Kind == "test" && failure.Kind == "test" &&
                string.Equals(TestName(item.Name), TestName(failure.Name), StringComparison.OrdinalIgnoreCase)))))
        {
            return NoSignal("Build Insights lists overlapping known and unmatched failures.");
        }
        if (failures.Count == 0)
        {
            return NoSignal(known.Count > 0 ? "Build Insights reports only known failures." : "No recognized Build Insights failures.");
        }

        return new(ResultKind.Signal, $"Build Insights reports {failures.Count} unmatched failure(s).", failures.ToArray());

        static string TestName(string name) => name.Split('(', 2)[0].TrimEnd();
    }
}
