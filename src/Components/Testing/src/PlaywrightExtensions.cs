// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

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

    // Adds the cookies by which the proxy sends the context's requests to app, and the apps attribute them to the test.
    // Cookies rather than extra HTTP headers, so that the requests to other origins are as the app sends them: a custom
    // header makes the browser send a CORS preflight, which an API's CORS policy rejects unless it allows that header.
    // The apps run on localhost, and cookies don't depend on the port, so the cookies reach every app instance.
    internal static Task AddTestCookiesAsync(this IBrowserContext context, AppInstance? app, string? testSession)
    {
        var cookies = new List<Cookie>();
        if (testSession is not null)
        {
            cookies.Add(new() { Name = TestSessionContext.SessionCookie, Value = testSession, Url = "http://localhost", HttpOnly = true });
        }

        if (app is not null)
        {
            cookies.Add(new() { Name = AppFactory.BackendCookie, Value = app.Id, Url = "http://localhost", HttpOnly = true });
        }

        return cookies.Count == 0 ? Task.CompletedTask : context.AddCookiesAsync(cookies);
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

    // Creates a context on browser that records video when enabled and is traced according to PLAYWRIGHT_TRACE and
    // PLAYWRIGHT_TRACE_SNAPSHOTS.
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
            context, artifactDir, s_recordVideo, artifactManager, TracingSession.GetTraceMode(), TracingSession.GetTraceSnapshots()).ConfigureAwait(false);
        return new TracedContext(context, session);
    }
}