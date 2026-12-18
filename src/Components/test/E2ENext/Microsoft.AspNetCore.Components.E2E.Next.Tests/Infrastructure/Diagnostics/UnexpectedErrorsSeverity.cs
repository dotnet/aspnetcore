// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

// How the checks after a test treat the errors that the browser or an app logged and the test doesn't expect (see
// AllowErrorsAttribute). The checks that a test calls itself, such as BrowserConsole.AssertNoUnexpectedErrorsAsync, fail
// the test regardless.
internal enum UnexpectedErrorsSeverity
{
    // The checks don't run.
    None,

    // The test still passes, keeps its artifacts, and reports the errors as warnings (see UITest.ReportWarning).
    Warning,

    // The errors fail the test (see UITest.ReportFailure).
    Error,
}

// The severity of the run, from E2E_UNEXPECTED_ERRORS: none, warning (the default), or error.
internal static class UnexpectedErrorsSettings
{
    public const string Variable = "E2E_UNEXPECTED_ERRORS";

    private static readonly Lazy<UnexpectedErrorsSeverity> s_severity = new(() => Parse(Environment.GetEnvironmentVariable(Variable)));

    public static UnexpectedErrorsSeverity Severity => s_severity.Value;

    public static UnexpectedErrorsSeverity Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null or "" or "warning" => UnexpectedErrorsSeverity.Warning,
        "none" => UnexpectedErrorsSeverity.None,
        "error" => UnexpectedErrorsSeverity.Error,
        _ => throw new InvalidOperationException($"{Variable} is '{value}'. Set it to none, warning, or error."),
    };

    // Reports what a check after the test found, with the severity of the run.
    public static void Report(ITestFeatureHost test, string message, string? summary)
    {
        switch (Severity)
        {
            case UnexpectedErrorsSeverity.Warning:
                test.ReportWarning(message, summary);
                break;
            case UnexpectedErrorsSeverity.Error:
                test.ReportFailure(message, summary);
                break;
        }
    }
}
