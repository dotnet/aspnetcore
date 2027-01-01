// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Extension methods for Playwright types used in E2E tests.
/// </summary>
public static class PlaywrightExtensions
{
    // Toggle video recording via environment variable.
    // Set PLAYWRIGHT_RECORD_VIDEO=1 to enable video capture for all tests.
    private static readonly bool s_recordVideo =
        string.Equals(
            Environment.GetEnvironmentVariable("PLAYWRIGHT_RECORD_VIDEO"),
            "1",
            StringComparison.Ordinal);

    /// <summary>
    /// Whether Playwright video recording is enabled for this test run
    /// (set via the <c>PLAYWRIGHT_RECORD_VIDEO=1</c> environment variable).
    /// </summary>
    internal static bool RecordVideoEnabled => s_recordVideo;

    // Adds the cookies by which the proxy sends the context's requests to server, and the apps attribute them to the
    // test. Cookies rather than extra HTTP headers, so that the requests to other origins are as the app sends them: a
    // custom header makes the browser send a CORS preflight, which an API's CORS policy rejects unless it allows that
    // header. The apps run on localhost, and cookies don't depend on the port, so the cookies reach every server.
    internal static Task AddTestCookiesAsync(this IBrowserContext context, ServerInstance? server, string? testSession)
    {
        var cookies = new List<Cookie>();
        if (testSession is not null)
        {
            cookies.Add(new() { Name = TestSessionContext.SessionCookie, Value = testSession, Url = "http://localhost", HttpOnly = true });
        }

        if (server is not null)
        {
            cookies.Add(new() { Name = ServerFactory.BackendCookie, Value = server.Id, Url = "http://localhost", HttpOnly = true });
        }

        return cookies.Count == 0 ? Task.CompletedTask : context.AddCookiesAsync(cookies);
    }

    /// <summary>
    /// Configures video recording on the browser context options when
    /// the <c>PLAYWRIGHT_RECORD_VIDEO=1</c> environment variable is set.
    /// Must be called before creating the context (<c>RecordVideoDir</c> cannot be set after creation).
    /// </summary>
    /// <param name="options">The browser context options to configure.</param>
    /// <param name="artifactDir">The directory to store video files in.</param>
    /// <returns>The same <paramref name="options"/> instance for chaining.</returns>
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

    /// <summary>
    /// Waits for the Blazor framework to load on the page by checking that the
    /// global <c>Blazor</c> object exists.
    /// </summary>
    /// <param name="page">The page to wait on.</param>
    public static Task WaitForBlazorAsync(this IPage page)
        => page.WaitForFunctionAsync("() => typeof Blazor !== 'undefined'");

    /// <summary>
    /// Waits for a Blazor component to become interactive by detecting event handler
    /// registrations on the element matching the CSS selector. Blazor's EventDelegator
    /// stores handler info as an expando property (<c>_blazorEvents_{id}</c>) on DOM
    /// elements when <c>@onclick</c>, <c>@onchange</c>, etc. are registered.
    /// </summary>
    /// <param name="page">The page to wait on.</param>
    /// <param name="selector">CSS selector identifying the element to check.</param>
    public static Task WaitForInteractiveAsync(this IPage page, string selector)
        => page.WaitForFunctionAsync("""
            (selector) => {
                const el = document.querySelector(selector);
                return el && Object.getOwnPropertyNames(el)
                    .some(k => k.startsWith('_blazorEvents_'));
            }
            """, selector);

    /// <summary>
    /// Registers a one-shot listener for the Blazor <c>enhancedload</c> event
    /// and returns a task that completes when the event fires. Enhanced navigation
    /// patches the DOM instead of doing a full page reload.
    /// Call before the action that triggers navigation, then await the returned task.
    /// </summary>
    /// <param name="page">The page to listen on.</param>
    /// <returns>A task that completes when enhanced navigation finishes.</returns>
    public static async Task WaitForEnhancedNavigationAsync(this IPage page)
    {
        await using var handle = await page.EvaluateHandleAsync(
            "() => new Promise(resolve => Blazor.addEventListener('enhancedload', () => resolve(true), { once: true }))").ConfigureAwait(false);
    }

    /// <summary>
    /// Installs a one-shot <c>enhancedload</c> listener, executes the navigation action,
    /// and waits for the enhanced navigation to complete.
    /// </summary>
    /// <param name="page">The page to listen on.</param>
    /// <param name="navigationAction">The async action that triggers enhanced navigation (e.g., clicking a link).</param>
    public static async Task WaitForEnhancedNavigationAsync(this IPage page, Func<Task> navigationAction)
    {
        var navTask = page.WaitForEnhancedNavigationAsync();
        await navigationAction().ConfigureAwait(false);
        await navTask.ConfigureAwait(false);
    }

}
