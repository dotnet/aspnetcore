// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Holds the app's WebAssembly resource downloads in a page until the lock is released.
/// </summary>
/// <remarks>
/// <para>
/// While the downloads are held, the WebAssembly runtime can't start. Components with the Interactive Auto render
/// mode that started on Interactive Server keep using it, and components with the Interactive WebAssembly render mode
/// wait. The app needs no changes, because the lock intercepts the page's requests.
/// </para>
/// <para>
/// Create the lock before the page load or interaction that starts the downloads. Resources that the browser has
/// already cached aren't downloaded, so they aren't held.
/// </para>
/// <para>
/// From the lock's creation until the page closes, even after the lock is released, Playwright intercepts the page's
/// requests, so the page doesn't use the browser's HTTP cache.
/// </para>
/// <code>
/// await using var downloads = await WebAssemblyDownloadLock.CreateAsync(page);
/// await page.GotoAsync($"{server.Url}/counter");
/// await downloads.WaitForRequestAsync();
/// await Expect(page.Locator("#renderer")).ToHaveTextAsync("Server");
///
/// await downloads.ReleaseAsync();
/// </code>
/// </remarks>
public sealed class WebAssemblyDownloadLock : IAsyncDisposable
{
    private readonly IPage _page;
    private readonly Func<IRoute, Task> _handler;
    private readonly List<IRoute> _heldRoutes = [];
    private readonly TaskCompletionSource _downloadRequested = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _released;

    private WebAssemblyDownloadLock(IPage page)
    {
        _page = page;
        _handler = HoldAsync;
    }

    /// <summary>
    /// Starts holding the app's WebAssembly resource downloads in <paramref name="page"/>.
    /// </summary>
    /// <param name="page">The page whose downloads to hold.</param>
    /// <returns>A lock that holds the downloads until it is released or disposed.</returns>
    public static async Task<WebAssemblyDownloadLock> CreateAsync(IPage page)
    {
        ArgumentNullException.ThrowIfNull(page);

        var downloadLock = new WebAssemblyDownloadLock(page);
        await PageRequestInterception.KeepOnAsync(page).ConfigureAwait(false);
        await page.RouteAsync(WebAssemblyResources.DownloadPattern(), downloadLock._handler).ConfigureAwait(false);
        return downloadLock;
    }

    /// <summary>
    /// Waits until the page requests a WebAssembly resource, which the lock then holds.
    /// </summary>
    /// <param name="timeout">How long to wait. The default is 15 seconds.</param>
    /// <exception cref="TimeoutException">The page didn't request a WebAssembly resource in time.</exception>
    public async Task WaitForRequestAsync(TimeSpan? timeout = null)
    {
        var actualTimeout = timeout ?? WaitTimeouts.Default;
        try
        {
            await _downloadRequested.Task.WaitAsync(actualTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"The page didn't request a WebAssembly resource within {actualTimeout.TotalSeconds:0.###} seconds.");
        }
    }

    /// <summary>
    /// Lets the held downloads continue and stops holding new ones. Calling it again has no effect.
    /// </summary>
    public async Task ReleaseAsync()
    {
        IRoute[] heldRoutes;
        lock (_heldRoutes)
        {
            if (_released)
            {
                return;
            }

            _released = true;
            heldRoutes = [.. _heldRoutes];
            _heldRoutes.Clear();
        }

        if (_page.IsClosed)
        {
            return;
        }

        await _page.UnrouteAsync(WebAssemblyResources.DownloadPattern(), _handler).ConfigureAwait(false);
        foreach (var route in heldRoutes)
        {
            // Fallback rather than continue, so that other route handlers for the request still see it.
            await route.FallbackAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync() => await ReleaseAsync().ConfigureAwait(false);

    private async Task HoldAsync(IRoute route)
    {
        lock (_heldRoutes)
        {
            if (!_released)
            {
                _heldRoutes.Add(route);
                _downloadRequested.TrySetResult();
                return;
            }
        }

        await route.FallbackAsync().ConfigureAwait(false);
    }
}
