// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Testing;

// Reports the errors that a test didn't expect, from the browser console and the server log, at the end of the test.
// They fail a test that passed. When the test method has already failed, they're only written to the test's output,
// next to the failure, because they often explain it.
internal static class UnexpectedErrors
{
    public static async Task ReportAsync(IReadOnlyList<string> reports, bool testMethodPassed, TextWriter output)
    {
        if (reports.Count == 0)
        {
            return;
        }

        var message = string.Join(Environment.NewLine + Environment.NewLine, reports);
        if (testMethodPassed)
        {
            throw new UnexpectedErrorsException(message, afterTest: true);
        }

        await output.WriteLineAsync(message).ConfigureAwait(false);
    }
}

internal sealed class UnexpectedErrorsException(string message, bool afterTest = false) : Exception(message)
{
    // Whether the checks after the test reported the errors, rather than a check that the test called.
    public bool AfterTest { get; } = afterTest;
}
