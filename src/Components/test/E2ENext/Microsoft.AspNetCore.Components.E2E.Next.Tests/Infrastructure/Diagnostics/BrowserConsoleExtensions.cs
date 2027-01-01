// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Gets the <see cref="BrowserConsole"/> of a browser context.
/// </summary>
public static class BrowserConsoleExtensions
{
    private static readonly object s_lock = new();
    private static readonly ConditionalWeakTable<IBrowserContext, BrowserConsole> s_consoles = new();

    /// <summary>
    /// Gets the console of <paramref name="context"/>, and starts to record it if it isn't recorded yet.
    /// </summary>
    /// <remarks>
    /// The contexts that the test base classes create record their console from the start. For a context that you
    /// create yourself, call this method before the context opens a page, so that the console doesn't miss anything.
    /// </remarks>
    /// <param name="context">The browser context.</param>
    /// <returns>The console.</returns>
    /// <exception cref="InvalidOperationException">The console isn't recorded yet, and the context already has pages.</exception>
    public static BrowserConsole GetBrowserConsole(this IBrowserContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        lock (s_lock)
        {
            if (s_consoles.TryGetValue(context, out var console))
            {
                return console;
            }

            if (context.Pages.Count > 0)
            {
                throw new InvalidOperationException(
                    $"The browser context already has pages, so its console can't be recorded from the start. Call " +
                    $"{nameof(GetBrowserConsole)} before the context opens a page.");
            }

            console = new BrowserConsole(context);
            s_consoles.Add(context, console);
            return console;
        }
    }

    // The console of a context that records it, for diagnostics that mustn't start recording it.
    internal static BrowserConsole? TryGetRecordedBrowserConsole(IBrowserContext context)
    {
        lock (s_lock)
        {
            return s_consoles.TryGetValue(context, out var console) ? console : null;
        }
    }
}
