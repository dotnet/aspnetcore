// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[TestClass]
[RequiresInteractivity]
[DependsOnConfiguration(ConfigurationDimensions.Interactivity | ConfigurationDimensions.Prerendering)]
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

    // The page renders a WebAssembly component from a class library that no WebAssembly code references by type, so
    // WebAssembly loads the library's assembly when the server asks it to render the component.
    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    public async Task CanRenderInteractiveWebAssemblyComponentFromRazorClassLibraryThatIsNotExplicitlyReferenced()
    {
        await Page.GotoAsync("libraries/not-explicitly-referenced-in-wasm-code");

        await Expect(Page.Locator("#success")).ToHaveTextAsync("Running in WebAssembly.");
    }

    // CacheView caches content with an interactive Server counter, with the counter's render mode at the call site or on
    // its type. A cache hit serves the cached content (the same GUID), and its counter still becomes interactive, each
    // time with its own state.
    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [DataRow(true)]
    [DataRow(false)]
    public async Task CacheView_CacheHit_RendersInteractiveComponent(bool useTypeRenderMode)
    {
        var url = $"cache-interactive-component?testId={Guid.NewGuid():N}&useTypeRenderMode={useTypeRenderMode}";
        string? cachedContent = null;
        string? uncachedContent = null;

        for (var request = 0; request < 3; request++)
        {
            await Page.GotoAsync(url);
            await WaitForInteractiveCounterAsync("server");
            await Expect(Page.Locator("#count-server")).ToHaveTextAsync("0");

            var currentCachedContent = await Page.Locator("#cached-content").TextContentAsync();
            var currentUncachedContent = await Page.Locator("#uncached-content").TextContentAsync();
            if (request > 0)
            {
                Assert.AreEqual(cachedContent, currentCachedContent);
                Assert.AreNotEqual(uncachedContent, currentUncachedContent);
            }

            cachedContent = currentCachedContent;
            uncachedContent = currentUncachedContent;

            await Page.Locator("#increment-server").ClickAsync();
            await Expect(Page.Locator("#count-server")).ToHaveTextAsync("1");
        }
    }
}
