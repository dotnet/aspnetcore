// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Waits until the app has handled the events that a page dispatched, with the scenarios' <c>EventFence</c> component.
/// </summary>
public static class EventFenceExtensions
{
    /// <summary>
    /// Dispatches a click on the page's event fence, which doesn't move the focus, and waits until the app has rendered
    /// it. The app handles the events of the page in order, so it has then handled every event that the page dispatched
    /// before, and the page shows their renders.
    /// </summary>
    /// <param name="page">A page that renders the scenarios' <c>EventFence</c> component.</param>
    public static async Task PassEventFenceAsync(this IPage page)
    {
        var count = page.Locator("#event-fence-count");

        // The previous pass waited for its count, so the count is final.
        var passed = int.Parse(await count.TextContentAsync() ?? "", CultureInfo.InvariantCulture);
        await page.Locator("#event-fence").DispatchEventAsync("click");
        await Assertions.Expect(count).ToHaveTextAsync((passed + 1).ToString(CultureInfo.InvariantCulture));
    }
}
