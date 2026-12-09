// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Emulates the page's visibility, as when the user switches tabs. Playwright's browsers keep pages visible, and the
/// Selenium suite's tab switches didn't fire <c>visibilitychange</c> either, so the page's <c>document.visibilityState</c>
/// and <c>document.hidden</c> report the emulated state, and the document fires <c>visibilitychange</c>.
/// </summary>
internal static class PageVisibilityExtensions
{
    public static Task SetVisibilityAsync(this IPage page, bool hidden)
        => page.EvaluateAsync("hidden => (" + SetVisibilityScript + ")(hidden)", hidden);

    /// <summary>Hides the page and shows it again in one JavaScript turn.</summary>
    public static Task HideAndShowAsync(this IPage page)
        => page.EvaluateAsync("() => { const set = " + SetVisibilityScript + "; set(true); set(false); }");

    private const string SetVisibilityScript = """
        hidden => {
          Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => hidden ? 'hidden' : 'visible' });
          Object.defineProperty(document, 'hidden', { configurable: true, get: () => hidden });
          document.dispatchEvent(new Event('visibilitychange'));
        }
        """;
}
