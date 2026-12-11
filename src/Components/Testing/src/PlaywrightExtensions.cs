// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.Testing;

// Creates the traced browser contexts of the test base classes.
internal static class PlaywrightExtensions
{
    // Set PLAYWRIGHT_RECORD_VIDEO=1 to enable video capture for all tests.
    private static readonly bool s_recordVideo =
        string.Equals(
            Environment.GetEnvironmentVariable("PLAYWRIGHT_RECORD_VIDEO"),
            "1",
            StringComparison.Ordinal);

    // Sets the routing header, so that the proxy sends the context's requests to app.
    internal static BrowserNewContextOptions WithAppRouting(
        this BrowserNewContextOptions options, AppInstance app)
    {
        var headers = options.ExtraHTTPHeaders?.ToDictionary(h => h.Key, h => h.Value)
            ?? new Dictionary<string, string>();
        headers[AppFactory.BackendHeader] = app.Id;
        options.ExtraHTTPHeaders = headers;
        return options;
    }

    // Records video into artifactDir when PLAYWRIGHT_RECORD_VIDEO=1. Must be called before creating the context
    // (RecordVideoDir can't be set after creation).
    internal static BrowserNewContextOptions WithArtifacts(
        this BrowserNewContextOptions options, string? artifactDir = null)
    {
        if (s_recordVideo && artifactDir is not null)
        {
            options.RecordVideoDir = artifactDir;
        }
        return options;
    }

    // Creates a context on browser that records video when enabled and is traced according to PLAYWRIGHT_TRACE.
    // Disposing the result saves or discards the artifacts, then closes the context.
    internal static async Task<TracedContext> NewTracedContextAsync(
        IBrowser browser,
        string artifactDir,
        ITestArtifactManager artifactManager,
        BrowserNewContextOptions options)
    {
        ArgumentNullException.ThrowIfNull(browser);
        ArgumentNullException.ThrowIfNull(artifactDir);
        ArgumentNullException.ThrowIfNull(artifactManager);
        ArgumentNullException.ThrowIfNull(options);

        options = options.WithArtifacts(artifactDir);

        var context = await browser.NewContextAsync(options).ConfigureAwait(false);
        var session = await TracingSession.StartAsync(
            context, artifactDir, s_recordVideo, artifactManager, TracingSession.GetTraceMode()).ConfigureAwait(false);
        return new TracedContext(context, session);
    }
}