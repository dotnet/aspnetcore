// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

// Reports the errors that a test didn't expect, from the browser console and the server log, at the end of the test.
// They fail a test that passed. When the test method has already failed, they're written to the test's output, and
// summarized in the test's failure message, because they often explain the failure.
internal static class UnexpectedErrors
{
    private const int MaxErrorsInSummary = 5;
    private const int MaxLinesPerError = 2;
    private const int MaxLineLength = 300;

    public static async Task ReportAsync(IReadOnlyList<UnexpectedErrorsReport> reports, bool testMethodPassed, TextWriter output)
    {
        if (reports.Count == 0)
        {
            return;
        }

        var message = string.Join(Environment.NewLine + Environment.NewLine, reports.Select(report => report.Text));
        if (testMethodPassed)
        {
            throw new UnexpectedErrorsException(message, afterTest: true);
        }

        await output.WriteLineAsync(message).ConfigureAwait(false);
    }

    // The errors that a source, such as "The browser", logged, for the failure message of a test that has failed for
    // another reason: the first lines of each error, without their stacks.
    public static string Summarize(string source, IReadOnlyList<string> errors)
    {
        var builder = new StringBuilder();
        builder.Append(CultureInfo.InvariantCulture, $"{source} also logged {errors.Count} unexpected {(errors.Count == 1 ? "error" : "errors")} during the test:");
        foreach (var error in errors.Take(MaxErrorsInSummary))
        {
            var indent = "  ";
            foreach (var line in GetSummaryLines(error))
            {
                builder.AppendLine().Append(indent).Append(line);
                indent = "    ";
            }
        }

        if (errors.Count > MaxErrorsInSummary)
        {
            builder.AppendLine().Append(CultureInfo.InvariantCulture, $"  ... and {errors.Count - MaxErrorsInSummary} more");
        }

        return builder.ToString();
    }

    private static IEnumerable<string> GetSummaryLines(string error)
        => error.ReplaceLineEndings("\n")
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith("at ", StringComparison.Ordinal) && !line.StartsWith("---", StringComparison.Ordinal))
            .Take(MaxLinesPerError)
            .Select(line => line.Length > MaxLineLength ? string.Concat(line.AsSpan(0, MaxLineLength), "...") : line);
}

// The errors of one source that a test didn't expect: the whole report, for the test's output and its artifacts, and a
// summary, for the failure message of a test that has failed for another reason.
internal sealed class UnexpectedErrorsReport(string text, string summary)
{
    public string Text { get; } = text;

    public string Summary { get; } = summary;
}

// A failed check for errors that the test didn't expect. It's an assertion of the test framework, so the test's result
// shows its message alone, also when the checks after the test throw it.
internal sealed class UnexpectedErrorsException(string message, bool afterTest = false, IReadOnlyCollection<object>? errors = null)
    : AssertFailedException(message)
{
    // Whether the checks after the test reported the errors, rather than a check that the test called.
    public bool AfterTest { get; } = afterTest;

    // The errors that the exception reports, so that the checks after a test that it failed don't report them again.
    public IReadOnlyCollection<object> Errors { get; } = errors ?? [];

    // The infrastructure's own stack isn't part of the failure of its checks after the test.
    public override string? StackTrace => AfterTest ? null : base.StackTrace;
}
