// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Text.RegularExpressions;

internal static partial class Triage
{
    internal const string Marker = "<!-- pr-ci-triage -->";
    internal const int MaxRows = 30;
    private const int BodyLimit = 60000;
    private const string Footer = "<sub>Generated deterministically from the Build Insights check only. " +
        "Failure rates are Build Insights history across branches, not rates for this PR. " +
        "Failures without a matched issue are not classified as flaky or caused by this PR.</sub>\n";

    internal static string WakeMarker(string sha) => $"<!-- bi-ci-failure head_sha={sha} -->";

    internal static string[] SplitLines(string value)
    {
        if (value.Length == 0)
        {
            return [];
        }
        var lines = Regex.Split(value, @"\r\n|[\n\r\v\f\x1c-\x1e\x85\u2028\u2029]");
        return lines[^1].Length == 0 ? lines[..^1] : lines;
    }

    private static string Cell(string? value) => Regex.Replace((value ?? "").Trim(), @"\s+", " ").Replace("|", @"\|");

    private static string Code(string? value)
    {
        var code = Cell(value).Replace('`', '\'');
        if (code.Length > 200)
        {
            code = code[..199] + "\u2026";
        }

        return code.Length == 0 ? "Not reported" : $"`{code}`";
    }

    private static string Link(string label, string? url)
    {
        label = Cell(label).Replace("[", @"\[").Replace("]", @"\]");
        return string.IsNullOrEmpty(url) ? label : $"[{label}]({url})";
    }

    private static string Name(Failure item) => Code(item.Name) + (string.IsNullOrEmpty(item.Pipeline) ? "" : $" ({Cell(item.Pipeline)})");
    private static string Kind(Failure item) => char.ToUpperInvariant(item.Kind[0]) + item.Kind[1..];
    private static string ErrorText(Failure item) => Code(item.Error) + (item.Errors.Count > 1 ? $" (+{item.Errors.Count - 1} more)" : "");
    private static string HistoryText(Failure item) => item.History.Status switch
    {
        "reported" => Link($"{item.History.FailureRatePercent}%", item.History.Url),
        "not_reported" => "Not reported",
        _ => "N/A",
    };

    private static string Details(Failure item)
    {
        var parts = new List<string>(2);
        if (!string.IsNullOrEmpty(item.DetailsUrl))
        {
            parts.Add(Link("Details", item.DetailsUrl));
        }
        if (!string.IsNullOrEmpty(item.ConsoleUrl))
        {
            parts.Add(Link("Console", item.ConsoleUrl));
        }

        return parts.Count == 0 ? "None" : string.Join(" \u00b7 ", parts);
    }

    private static void AddTable(List<string> lines, string title, string header, Failure[] failures, Func<Failure, string> row)
    {
        if (failures.Length == 0)
        {
            return;
        }
        lines.AddRange(["", $"#### {title}", "", header,
            "| " + string.Join(" | ", Enumerable.Repeat("---", header.Count(ch => ch == '|') - 1)) + " |"]);
        lines.AddRange(failures.Take(MaxRows).Select(row));
    }

    internal static string Render(Evidence evidence)
    {
        if (evidence.SchemaVersion != 1)
        {
            throw new ArgumentException($"Unsupported evidence schema_version: {evidence.SchemaVersion}");
        }

        var matched = evidence.Failures.Where(failure => failure.KnownIssues.Count != 0).ToArray();
        var unmatched = evidence.Failures.Where(failure => failure.KnownIssues.Count == 0).ToArray();
        var omitted = Math.Max(matched.Length - MaxRows, 0) + Math.Max(unmatched.Length - MaxRows, 0);
        var sha = evidence.Pr.HeadSha;
        var lines = new List<string> { Marker };
        if (unmatched.Length != 0)
        {
            lines.Add(WakeMarker(sha));
        }
        lines.AddRange(["### CI triage", "",
            $"{Link("Build Insights", evidence.Source.Url)} for `{sha[..Math.Min(sha.Length, 7)]}`: " +
            $"{unmatched.Length} without a matched issue, {matched.Length} matched to a known issue."]);
        AddTable(lines, "Without a matched issue", "| Failure | Type | Error | Failure rate | Links |", unmatched,
            item => $"| {Name(item)} | {Kind(item)} | {ErrorText(item)} | {HistoryText(item)} | {Details(item)} |");
        AddTable(lines, "Matched to a known issue", "| Failure | Type | Known issue | Links |", matched,
            item => $"| {Name(item)} | {Kind(item)} | {string.Join("<br>", item.KnownIssues.Select(issue => Link(issue.Title, issue.Url)))} | {Details(item)} |");

        var (reported, listed, hidden, unlisted, _, length, truncated, _) = evidence.Completeness;
        var notes = new List<string>();
        if (unlisted != 0 || hidden != 0)
        {
            notes.Add($"Build Insights reported {reported} failed tests but listed only {listed}. The others aren't shown here; open the pipeline test results from Build Insights.");
        }
        if (truncated)
        {
            notes.Add($"The Build Insights output is {length.ToString("N0", CultureInfo.InvariantCulture)} characters, near GitHub's limit, so later failures may be missing.");
        }
        var missing = unmatched.Count(failure => failure.History.Status == "not_reported");
        if (missing != 0)
        {
            notes.Add($"Build Insights did not report a failure rate for {missing} test failure(s). A missing rate is not a 0% rate.");
        }
        if (omitted != 0)
        {
            notes.Add($"This comment shows at most {MaxRows} rows per table; {omitted} more are in Build Insights.");
        }
        if (notes.Count != 0)
        {
            lines.AddRange(["", "#### Data limits", "", .. notes.Select(note => $"- {note}")]);
        }

        foreach (var item in unmatched.Take(MaxRows))
        {
            if (string.IsNullOrEmpty(item.LogExcerpt) && string.IsNullOrEmpty(item.LogExcerptStatus) && string.IsNullOrEmpty(item.Stack))
            {
                continue;
            }
            lines.AddRange(["", $"##### {Name(item)}", ""]);
            if (!string.IsNullOrEmpty(item.Stack))
            {
                lines.AddRange(SplitLines(item.Stack).Select(line => "    " + line));
                lines.Add("");
            }
            if (!string.IsNullOrEmpty(item.LogExcerpt))
            {
                lines.AddRange(["Public log tail:", "", .. SplitLines(item.LogExcerpt).Select(line => "    " + line)]);
            }
            else if (!string.IsNullOrEmpty(item.LogExcerptStatus))
            {
                lines.Add(item.LogExcerptStatus);
            }
        }
        lines.AddRange(["", Footer]);

        var body = string.Join('\n', lines);
        if (body.Length > BodyLimit)
        {
            var end = body.AsSpan(0, BodyLimit).LastIndexOf('\n');
            body = body[..(end < 0 ? BodyLimit : end)] + "\n\n_Truncated to fit GitHub's comment limit; see Build Insights._\n\n" + Footer;
        }

        return body;
    }
}
