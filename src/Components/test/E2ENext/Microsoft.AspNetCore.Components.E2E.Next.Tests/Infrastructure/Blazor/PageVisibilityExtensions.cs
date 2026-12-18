// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Emulates the visibility of a page, as when the user switches to another tab and back.
/// </summary>
public static class PageVisibilityExtensions
{
    private const string SetVisibilityScript = """
        hidden => {
          Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => hidden ? 'hidden' : 'visible' });
          Object.defineProperty(document, 'hidden', { configurable: true, get: () => hidden });
          document.dispatchEvent(new Event('visibilitychange'));
        }
        """;

    /// <summary>
    /// Makes the page report that it's visible or hidden, and fires <c>visibilitychange</c>, as the browser does when the
    /// user switches tabs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The browser keeps a page that Playwright drives visible, so the method emulates the change for the page's
    /// scripts: <c>document.visibilityState</c> and <c>document.hidden</c> report the new state until the document is
    /// replaced. The browser doesn't throttle the page's timers as it does for a hidden tab.
    /// </para>
    /// <para>
    /// To check that a timer that a visibility change starts doesn't do something, control the page's time with
    /// Playwright's clock (<see cref="IPage.Clock"/>) rather than waiting: pause it
    /// (<see cref="PageClockExtensions.PauseClockAsync(IPage)"/>), change the visibility, and run it past the timer's
    /// delay.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// await Page.Clock.InstallAsync();
    /// await Page.PauseClockAsync();
    /// await Page.SetVisibilityStateAsync(PageVisibilityState.Hidden);
    /// await Page.SetVisibilityStateAsync(PageVisibilityState.Visible);
    /// await Page.Clock.RunForAsync(1000); // Past the delay that hiding the page started.
    /// </code>
    /// </example>
    /// <param name="page">The page.</param>
    /// <param name="state">The visibility that the page reports, as <c>document.visibilityState</c>.</param>
    public static Task SetVisibilityStateAsync(this IPage page, PageVisibilityState state)
    {
        ArgumentNullException.ThrowIfNull(page);

        var hidden = state switch
        {
            PageVisibilityState.Visible => false,
            PageVisibilityState.Hidden => true,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "The state must be Visible or Hidden."),
        };
        return page.EvaluateAsync($"hidden => ({SetVisibilityScript})(hidden)", hidden);
    }
}

/// <summary>
/// The visibility of a page, as <c>document.visibilityState</c> reports it (see
/// <see cref="PageVisibilityExtensions.SetVisibilityStateAsync(IPage, PageVisibilityState)"/>).
/// </summary>
public enum PageVisibilityState
{
    /// <summary>The page is visible, as when its tab is the active one.</summary>
    Visible,

    /// <summary>The page is hidden, as when the user switched to another tab.</summary>
    Hidden,
}
