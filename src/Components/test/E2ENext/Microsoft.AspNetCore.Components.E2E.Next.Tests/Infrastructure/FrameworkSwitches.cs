// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Names of framework <see cref="AppContext"/> switches that tests set with <see cref="AppContextSwitchAttribute"/>.
/// </summary>
public static class FrameworkSwitches
{
    /// <summary>
    /// When enabled, <see cref="NavigationManager.NavigateTo(string, bool)"/> during static server-side rendering doesn't
    /// throw a <c>NavigationException</c> to stop rendering.
    /// </summary>
    public const string DisableThrowNavigationException =
        "Microsoft.AspNetCore.Components.Endpoints.NavigationManager.DisableThrowNavigationException";
}
