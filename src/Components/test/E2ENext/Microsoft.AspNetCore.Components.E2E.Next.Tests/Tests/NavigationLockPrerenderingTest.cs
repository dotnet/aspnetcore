// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// A NavigationLock on a page that the server prerenders applies once the page is interactive. The Selenium suite ran a
// Server app that prerendered the component (LockedNavigationStartup) and started Blazor when the test clicked a button.
// Here the tests check the prerendered page in the configurations that prerender, and the page shows when its lock
// applies.
[TestClass]
[RequiresInteractivity]
// Per-page routing coverage is deferred (MIGRATION-EXPLORATION-LOG.md, G7), like RoutingTest's.
[ExcludesPerPageInteractivity]
[DependsOnConfiguration(ConfigurationDimensions.Prerendering)]
public partial class NavigationLockPrerenderingTest : ScenarioTest
{
    // The browser asks to confirm the navigation with its beforeunload dialog, which the test dismisses. The browser only
    // shows it once the user has interacted with the page, which the click does.
    [TestMethod]
    public async Task ExternalNavigationIsLockedAfterPrerendering()
    {
        await NavigateToLockedPageAsync();
        await Page.Locator("#num-prevented-navigations").ClickAsync();

        var dialogShown = new TaskCompletionSource<IDialog>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnDialog(object? sender, IDialog dialog) => dialogShown.TrySetResult(dialog);
        Page.Dialog += OnDialog;
        try
        {
            // The page waits for the dialog, so the script finishes once the test has dismissed it.
            var navigation = Page.EvaluateAsync("() => { location.href = 'about:blank'; }");
            var dialog = await dialogShown.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.AreEqual(DialogType.BeforeUnload, dialog.Type);
            await dialog.DismissAsync();
            await navigation;
        }
        finally
        {
            Page.Dialog -= OnDialog;
        }

        // The page is still there
        await Expect(Page.Locator("#num-prevented-navigations")).ToHaveTextAsync("Prevented navigations: 0");
    }

    // The count shows that the lock's handler ran, before the navigation would go on. The app handles the second click
    // after it has finished with the first one, so then the URL and the page show whether the first navigation went on.
    [TestMethod]
    public async Task InternalNavigationIsLockedAfterPrerendering()
    {
        await NavigateToLockedPageAsync();
        var link = Page.Locator("#internal-navigation-link");
        var preventedNavigations = Page.Locator("#num-prevented-navigations");

        await link.ClickAsync();
        await Expect(preventedNavigations).ToHaveTextAsync("Prevented navigations: 1");

        await link.ClickAsync();
        await Expect(preventedNavigations).ToHaveTextAsync("Prevented navigations: 2");
        await Expect(Page).ToHaveURLAsync(new Regex("/router-test/lock-navigation-on-page-load$"));
    }

    private async Task NavigateToLockedPageAsync()
    {
        await NavigateToScenarioAsync(
            "router-test/lock-navigation-on-page-load",
            assertServerRenderedOutput: () => Expect(Page.Locator("#num-prevented-navigations")).ToHaveTextAsync("Prevented navigations: 0"));
        await Expect(Page.Locator("#navigation-locked")).ToBeVisibleAsync();
    }
}
