// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Controls the fake clock of a page (<see cref="IPage.Clock"/>) that the test installed with
/// <see cref="IClock.InstallAsync(ClockInstallOptions?)"/>.
/// </summary>
public static class PageClockExtensions
{
    private const string PastTimeError = "Cannot fast-forward to the past";

    /// <summary>
    /// Pauses the page's fake clock at about the page's current time, so that the page's timers fire only when the test
    /// runs the clock, as with <see cref="IClock.RunForAsync(long)"/>, until it resumes it.
    /// </summary>
    /// <remarks>
    /// Playwright pauses the clock at a time that the test gives, and the page's time runs on while the test asks for
    /// that. So the method aims a moment after the page's current time, and asks again when the page's time has already
    /// passed that moment, as it can on a slow machine.
    /// </remarks>
    /// <param name="page">The page.</param>
    public static async Task PauseClockAsync(this IPage page)
    {
        ArgumentNullException.ThrowIfNull(page);

        for (var attempt = 1; ; attempt++)
        {
            var now = await page.EvaluateAsync<long>("Date.now()").ConfigureAwait(false);
            try
            {
                await page.Clock.PauseAtAsync(DateTimeOffset.FromUnixTimeMilliseconds(now + 100).UtcDateTime).ConfigureAwait(false);
                return;
            }
            catch (PlaywrightException exception) when (attempt < 5 && exception.Message.Contains(PastTimeError, StringComparison.Ordinal))
            {
            }
        }
    }
}
