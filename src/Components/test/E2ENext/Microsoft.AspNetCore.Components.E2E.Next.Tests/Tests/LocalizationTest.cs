// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// Components read resources in the app's culture, on the server, in WebAssembly, and in the web view. The Selenium suite
/// had a Server class (the culture from a cookie that a culture picker set) and a WebAssembly class (the culture from the
/// URL); here the test runs the scenarios in the culture with [ScenarioCulture].
/// </summary>
[TestClass]
public partial class LocalizationTest : ScenarioTest
{
    [TestMethod]
    [DataRow("en-US", "Hello!")]
    [DataRow("fr-FR", "Bonjour!")]
    [ScenarioCulture(FromParameter = "culture")]
    public async Task CanSetCultureAndReadLocalizedResources(string culture, string message)
    {
        await NavigateToScenarioAsync("localization/localized-text");

        await Expect(Page.Locator("#culture-name-display")).ToHaveTextAsync($"Culture is: {culture}");
        await Expect(Page.Locator("#message-display")).ToHaveTextAsync(message);
    }

    // Resources follow the UI culture. In WebAssembly, the app sets a UI culture other than Blazor's applicationCulture
    // before it runs, and Blazor loads its resources.
    [TestMethod]
    [DataRow("en-US", "fr-FR", "Bonjour!")]
    [DataRow("fr-FR", "en-US", "Hello!")]
    [ScenarioCulture(FromParameter = "culture", UICultureFromParameter = "uiCulture")]
    public async Task CanSetCultureAndDifferentiateBetweenCurrentAndUICulture(string culture, string uiCulture, string message)
    {
        await NavigateToScenarioAsync("localization/localized-text");

        await Expect(Page.Locator("#culture-name-display")).ToHaveTextAsync($"Culture is: {culture}");
        await Expect(Page.Locator("#culture-ui-display")).ToHaveTextAsync($"CultureUI is: {uiCulture}");
        await Expect(Page.Locator("#message-display")).ToHaveTextAsync(message);
    }

    // The server prerenders a WebAssembly component in the request's culture (fr-FR) and UI culture (es-ES). With
    // Components:UseCultureFromServer, WebAssembly runs it in them too; without it, in the browser's language (the
    // context's en-US locale).
    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [RequestLocalization]
    [StartBlazorManually]
    [DataRow(true)]
    [DataRow(false)]
    [AppConfiguration("Components:UseCultureFromServer", FromParameter = nameof(useCultureFromServer))]
    public async Task WebAssemblyComponent_UsesCultureFromServer_WhenEnabled(bool useCultureFromServer)
    {
        await Page.GotoAsync("localization/culture-from-server?culture=fr-FR&ui-culture=es-ES");

        await Expect(Page.Locator("#render-state")).ToHaveTextAsync("Prerender");
        await Expect(Page.Locator("#culture-set")).ToHaveTextAsync("fr-FR");
        await Expect(Page.Locator("#culture-ui-set")).ToHaveTextAsync("es-ES");

        await Page.StartBlazorAsync();

        var (expectedCulture, expectedUICulture) = useCultureFromServer ? ("fr-FR", "es-ES") : ("en-US", "en-US");
        await Expect(Page.Locator("#render-state")).ToHaveTextAsync("Interactive");
        await Expect(Page.Locator("#culture-set")).ToHaveTextAsync(expectedCulture);
        await Expect(Page.Locator("#culture-ui-set")).ToHaveTextAsync(expectedUICulture);
    }
}
