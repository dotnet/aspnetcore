// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Linq;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

// What the suite adds to the timeline of a failed test (timeline.txt, which Components.Testing writes): the messages of
// the browser console and what the apps logged for the test.
internal static class TestTimeline
{
    // The categories whose information only repeats what the request lines of the server log say: which endpoint and
    // which static file served a request.
    private static readonly string[] s_requestDetailCategories =
    [
        "Microsoft.AspNetCore.Routing.EndpointMiddleware",
        "Microsoft.AspNetCore.StaticAssets.",
        "Microsoft.AspNetCore.StaticFiles.",
    ];

    // Whether the timeline lists an entry of the server log. It leaves out the details of requests below warnings, which
    // the server log keeps.
    internal static bool Lists(ServerLogEntry entry)
        => entry.Level >= LogLevel.Warning ||
            !s_requestDetailCategories.Any(category => category.EndsWith('.')
                ? entry.Category.StartsWith(category, StringComparison.Ordinal)
                : entry.Category == category);

    // Formats a time as UTC with milliseconds, like 2026-01-02T03:04:05.678Z, which sorts as text, like the timeline.
    internal static string FormatTime(DateTimeOffset time)
        => time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}
