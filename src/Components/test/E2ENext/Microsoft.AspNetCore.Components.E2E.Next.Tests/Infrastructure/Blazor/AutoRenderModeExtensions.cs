// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Extension methods for testing components that use the Interactive Auto render mode.
/// </summary>
/// <remarks>
/// <para>
/// The Interactive Auto render mode uses Interactive Server until the browser has the app's WebAssembly resources,
/// and Interactive WebAssembly afterwards. These methods let a test choose which of those visits a browser context
/// simulates, and wait until the browser has the resources.
/// </para>
/// <code>
/// await context.PrepareAutoRenderModeVisitAsync(server, AutoRenderModeVisit.FirstVisit);
/// await page.GotoAsync($"{server.Url}/counter");
/// await Expect(page.Locator("#renderer")).ToHaveTextAsync("Server");
///
/// await page.WaitForAutoRenderModeResourcesCachedAsync();
/// await page.ReloadAsync();
/// await Expect(page.Locator("#renderer")).ToHaveTextAsync("WebAssembly");
/// </code>
/// </remarks>
public static class AutoRenderModeExtensions
{
    private const string VisitPreparationPath = "/_components-testing/auto-render-mode-visit";

    private static readonly ConditionalWeakTable<AppInstance, ReturningVisitCache> s_returningVisitCaches = new();

    /// <summary>
    /// Sets up the browser context so that the next page load of the app behaves like the given visit for
    /// components that use the Interactive Auto render mode.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Call this method before the page load that should behave like the visit. It changes only what the browser
    /// remembers about earlier visits, so it doesn't affect pages that are already loaded.
    /// </para>
    /// <para>
    /// <see cref="AutoRenderModeVisit.ReturningVisit"/> needs the resource hash of the app's current build, which the
    /// browser records during a real visit. The first time it's prepared for <paramref name="app"/>, this method
    /// visits <paramref name="warmUpRelativeUrl"/> in a separate browser context, waits until the browser has
    /// cached the app's WebAssembly resources, and reuses the result for later calls with the same
    /// <paramref name="app"/>.
    /// </para>
    /// </remarks>
    /// <param name="context">The browser context to set up.</param>
    /// <param name="app">The app that the browser context visits.</param>
    /// <param name="visit">The visit to simulate.</param>
    /// <param name="warmUpRelativeUrl">
    /// The URL, relative to <see cref="AppInstance.Url"/>, of a page that renders a component with the
    /// Interactive Auto or Interactive WebAssembly render mode. Only used for
    /// <see cref="AutoRenderModeVisit.ReturningVisit"/>.
    /// </param>
    public static async Task PrepareAutoRenderModeVisitAsync(
        this IBrowserContext context,
        AppInstance app,
        AutoRenderModeVisit visit,
        string warmUpRelativeUrl = "/")
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(warmUpRelativeUrl);

        switch (visit)
        {
            case AutoRenderModeVisit.FirstVisit:
                // A new context remembers nothing, so it only needs a page on the app's origin when an earlier load
                // left entries behind.
                if (await HasResourceHashEntriesAsync(context, app).ConfigureAwait(false))
                {
                    await EvaluateOnAppOriginAsync(context, app, WebAssemblyResources.RemoveResourceHashEntriesScript, arg: null)
                        .ConfigureAwait(false);
                }
                break;

            case AutoRenderModeVisit.ReturningVisit:
                var entriesJson = await GetReturningVisitEntriesAsync(context, app, warmUpRelativeUrl).ConfigureAwait(false);
                await EvaluateOnAppOriginAsync(context, app, WebAssemblyResources.ReplaceResourceHashEntriesScript, entriesJson)
                    .ConfigureAwait(false);
                break;

            case AutoRenderModeVisit.ReturningVisitAfterAppUpdate:
                await EvaluateOnAppOriginAsync(
                    context,
                    app,
                    WebAssemblyResources.ReplaceResourceHashEntriesScript,
                    WebAssemblyResources.OutdatedResourceHashEntriesJson).ConfigureAwait(false);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(visit), visit, $"Unsupported {nameof(AutoRenderModeVisit)} value.");
        }
    }

    /// <summary>
    /// Waits until the browser has cached the app's current WebAssembly resources, so that the next page load is a
    /// <see cref="AutoRenderModeVisit.ReturningVisit"/>.
    /// </summary>
    /// <remarks>
    /// The browser downloads the resources only for pages that render a component with the Interactive Auto or
    /// Interactive WebAssembly render mode. The wait uses the page's default timeout.
    /// </remarks>
    /// <param name="page">A page of the app.</param>
    public static async Task WaitForAutoRenderModeResourcesCachedAsync(this IPage page)
    {
        ArgumentNullException.ThrowIfNull(page);

        try
        {
            await WaitForResourcesCachedAsync(page).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException(
                "The browser didn't cache the app's WebAssembly resources. It downloads them only for pages that render " +
                "a component with the Interactive Auto or Interactive WebAssembly render mode.",
                ex);
        }
    }

    private static async Task WaitForResourcesCachedAsync(IPage page)
    {
        await using var result = await page.WaitForFunctionAsync(WebAssemblyResources.AreResourcesCachedScript)
            .ConfigureAwait(false);
    }

    private static Task<string> GetReturningVisitEntriesAsync(
        IBrowserContext context,
        AppInstance server,
        string warmUpRelativeUrl)
    {
        var browser = context.Browser ?? throw new InvalidOperationException(
            $"{nameof(AutoRenderModeVisit)}.{nameof(AutoRenderModeVisit.ReturningVisit)} requires a browser context " +
            "created from a browser, because it warms up the app in a separate context of the same browser.");

        var cache = s_returningVisitCaches.GetValue(server, static _ => new());
        lock (cache)
        {
            // Retry after a failure, which can come from the test that requested it rather than from the app.
            if (cache.Entries is not { IsFaulted: false, IsCanceled: false })
            {
                cache.Entries = CaptureReturningVisitEntriesAsync(browser, server, warmUpRelativeUrl);
            }

            return cache.Entries;
        }
    }

    private static async Task<string> CaptureReturningVisitEntriesAsync(
        IBrowser browser,
        AppInstance server,
        string warmUpRelativeUrl)
    {
        var warmUpUrl = $"{server.Url.TrimEnd('/')}/{warmUpRelativeUrl.TrimStart('/')}";
        await using var context = await browser.NewContextAsync().ConfigureAwait(false);
        await server.RouteContextAsync(context).ConfigureAwait(false);
        var page = await context.NewPageAsync().ConfigureAwait(false);
        await page.GotoAsync(warmUpUrl).ConfigureAwait(false);

        try
        {
            await WaitForResourcesCachedAsync(page).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException(
                $"Preparing a returning visit failed because the warm-up page '{warmUpUrl}' didn't cache the app's " +
                "WebAssembly resources. Pass the URL of a page that renders a component with the Interactive Auto or " +
                "Interactive WebAssembly render mode.",
                ex);
        }

        return await page.EvaluateAsync<string>(WebAssemblyResources.ReadResourceHashEntriesScript).ConfigureAwait(false);
    }

    private static async Task<bool> HasResourceHashEntriesAsync(IBrowserContext context, AppInstance server)
    {
        var origin = GetOrigin(server);
        using var storageState = JsonDocument.Parse(await context.StorageStateAsync().ConfigureAwait(false));
        if (!storageState.RootElement.TryGetProperty("origins", out var origins))
        {
            return false;
        }

        foreach (var originState in origins.EnumerateArray())
        {
            if (originState.TryGetProperty("origin", out var name) &&
                string.Equals(name.GetString(), origin, StringComparison.OrdinalIgnoreCase) &&
                originState.TryGetProperty("localStorage", out var entries) &&
                entries.EnumerateArray().Any(entry =>
                    entry.TryGetProperty("name", out var key) &&
                    key.GetString() is { } keyName &&
                    WebAssemblyResources.IsResourceHashKey(keyName)))
            {
                return true;
            }
        }

        return false;
    }

    // Local storage belongs to an origin, so it can only be changed from a page on that origin. The page's document
    // is fulfilled locally, so the app doesn't see the request and doesn't start.
    private static async Task EvaluateOnAppOriginAsync(IBrowserContext context, AppInstance server, string script, object? arg)
    {
        var url = GetOrigin(server) + VisitPreparationPath;
        var page = await context.NewPageAsync().ConfigureAwait(false);
        try
        {
            await page.RouteAsync(
                requestUrl => string.Equals(requestUrl, url, StringComparison.Ordinal),
                route => route.FulfillAsync(new()
                {
                    ContentType = "text/html",
                    Body = "<!DOCTYPE html><title>Preparing an Interactive Auto render mode visit</title>",
                })).ConfigureAwait(false);
            await page.GotoAsync(url).ConfigureAwait(false);
            await page.EvaluateAsync(script, arg).ConfigureAwait(false);
        }
        finally
        {
            await page.CloseAsync().ConfigureAwait(false);
        }
    }

    private static string GetOrigin(AppInstance server) => new Uri(server.Url).GetLeftPart(UriPartial.Authority);

    private sealed class ReturningVisitCache
    {
        // The JSON object of the local storage entries that blazor.web.js wrote for the app's current build.
        public Task<string>? Entries { get; set; }
    }
}
