// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Text;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

// The standard output or error of an app process, line by line, with the time that the test process received each line,
// so that a failed test keeps the output of its own time.
internal sealed class ServerOutput
{
    // Set E2E_SHOW_APP_OUTPUT=1 to also write what the apps write to the console of the test process, where the test
    // framework attributes it to the test that started the app.
    internal const string ShowVariable = "E2E_SHOW_APP_OUTPUT";

    private static readonly bool s_show = string.Equals(Environment.GetEnvironmentVariable(ShowVariable), "1", StringComparison.Ordinal);

    private readonly object _lock = new();
    private readonly List<(DateTimeOffset Time, string Line)> _lines = new();

    internal static bool Show => s_show;

    public void Add(DateTimeOffset time, string line)
    {
        lock (_lock)
        {
            _lines.Add((time, line));
        }
    }

    // The lines as the app wrote them.
    public string GetText()
    {
        var builder = new StringBuilder();
        lock (_lock)
        {
            foreach (var (_, line) in _lines)
            {
                builder.AppendLine(line);
            }
        }

        return builder.ToString();
    }

    // The lines that the test process received from since on, or all of them, each with the time in UTC, and the number of
    // earlier lines.
    public string Format(DateTimeOffset? since, out int earlierLines)
    {
        var builder = new StringBuilder();
        earlierLines = 0;
        lock (_lock)
        {
            foreach (var (time, line) in _lines)
            {
                if (time < since)
                {
                    earlierLines++;
                    continue;
                }

                builder.Append(TestTimeline.FormatTime(time)).Append(' ').AppendLine(line);
            }
        }

        return builder.ToString();
    }

    // The lines of an earlier part of the output, which a file of its own has.
    public static string FormatEarlierLines(int count, string path)
        => string.Create(CultureInfo.InvariantCulture, $"---- {count} earlier {(count == 1 ? "line" : "lines")}: {path} ----{Environment.NewLine}");
}
