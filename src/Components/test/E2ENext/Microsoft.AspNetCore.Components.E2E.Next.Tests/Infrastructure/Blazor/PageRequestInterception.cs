// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

// Playwright turns a page's request interception off when the page's last route is removed. Turning it off while a
// document loads can leave Chromium's parser waiting forever for a script that has already downloaded (about one in
// 200 navigations that held blazor.web.js, with three tests running in parallel). So the locks that hold a page's
// requests keep interception on until the page closes, with a route that matches no URL.
internal static partial class PageRequestInterception
{
    private static readonly ConditionalWeakTable<IPage, Task> s_pages = new();

    public static Task KeepOnAsync(IPage page)
        => s_pages.GetValue(page, static page => page.RouteAsync(NoUrl(), static route => route.FallbackAsync()));

    [GeneratedRegex("(?!)")]
    private static partial Regex NoUrl();
}
