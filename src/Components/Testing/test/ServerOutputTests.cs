// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class ServerOutputTests
{
    private static readonly DateTimeOffset s_start = new(2026, 12, 16, 17, 54, 47, TimeSpan.Zero);

    [Fact]
    public void Format_HasTheLinesSinceATime_WithTheirTimes()
    {
        var output = new ServerOutput();
        output.Add(s_start, "Now listening on: http://localhost:5000");
        output.Add(s_start.AddSeconds(10), "Request starting");
        output.Add(s_start.AddSeconds(11), "Request finished");

        var text = output.Format(since: s_start.AddSeconds(10), out var earlierLines);

        Assert.Equal(1, earlierLines);
        Assert.Equal(
            ["2026-12-16T17:54:57.000Z Request starting", "2026-12-16T17:54:58.000Z Request finished", ""],
            text.Split(Environment.NewLine));
    }

    [Fact]
    public void Format_WithoutATime_HasAllTheLines()
    {
        var output = new ServerOutput();
        output.Add(s_start, "Now listening on: http://localhost:5000");

        var text = output.Format(since: null, out var earlierLines);

        Assert.Equal(0, earlierLines);
        Assert.Equal($"2026-12-16T17:54:47.000Z Now listening on: http://localhost:5000{Environment.NewLine}", text);
        Assert.Equal($"Now listening on: http://localhost:5000{Environment.NewLine}", output.GetText());
    }
}
