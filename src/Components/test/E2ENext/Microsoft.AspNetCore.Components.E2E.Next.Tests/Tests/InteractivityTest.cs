// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[UITest]
[RequiresInteractivity]
public partial class InteractivityTest : ScenarioTest
{
    // NavigateTo from an interactive event handler. An interactive router navigates within the document, and the
    // page's router through the server, with enhanced navigation. The browser loads a new document with forceLoad, or
    // when the 'ssr.disableDomPreservation' start option turns off enhanced navigation, which an interactive router
    // doesn't use.
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(disableDomPreservation))]
    public async Task CanPerformNavigateToFromInteractiveEventHandler(bool disableDomPreservation, bool forceLoad)
    {
        await NavigateToScenarioAsync("interactivity/navigateto");
        await Expect(Page.Locator("h1")).ToHaveTextAsync("Interactive NavigateTo");

        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(
            () => Page.Locator(forceLoad ? "#perform-navigateto-force" : "#perform-navigateto").ClickAsync());
        await Expect(Page).ToHaveURLAsync(new Regex("/nav$"));
        await Expect(Page.Locator("#nav-home")).ToHaveTextAsync("Hello");

        var usesEnhancedNavigation = TestRoot.Configuration.UsesEnhancedNavigation;
        var expectedKind = forceLoad || (disableDomPreservation && usesEnhancedNavigation) ? BlazorNavigationKind.FullPageLoad
            : usesEnhancedNavigation ? BlazorNavigationKind.Enhanced
            : BlazorNavigationKind.SameDocument;
        Assert.AreEqual(expectedKind, navigation.Kind);
    }
}
