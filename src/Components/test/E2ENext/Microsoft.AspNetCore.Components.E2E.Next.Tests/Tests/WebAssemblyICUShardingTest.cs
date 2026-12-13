// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios.Globalization;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// WebAssembly loads the ICU data of the culture that the app starts with, from one of three sets (EFIGS, CJK, and the
// other cultures), unless the app loads all of it (BlazorWebAssemblyLoadAllGlobalizationData), which the standalone app
// doesn't. The page shows a date in the culture and a string from the culture's resources or its parent culture's.
[TestClass]
[RequiresStandaloneWebAssembly]
public partial class WebAssemblyICUShardingTest : ScenarioTest
{
    [TestMethod]
    [ScenarioCulture("fr-FR")]
    public Task LoadingApp_FrenchLanguage_Works()
        => AssertCultureAsync("fr-FR", "02/09/2020 00:00:00", "Bonjour!");

    [TestMethod]
    [ScenarioCulture(FromParameter = "culture")]
    [DataRow("ko", "2020. 9. 2. 오전 12:00:00", "안녕하세요")]
    [DataRow("ko-KR", "2020. 9. 2. 오전 12:00:00", "안녕하세요")]
    // A custom culture, which the CJK set doesn't have.
    [DataRow("ko-KO", "2020. 9. 2. 00:00:00", "안녕하세요")]
    // In the CJK set, without Japanese resources.
    [DataRow("ja-JP", "2020/09/02 0:00:00", "Hello")]
    public Task LoadingApp_KoreanLanguage_Works(string culture, string expectedDate, string expectedText)
        => AssertCultureAsync(culture, expectedDate, expectedText);

    // Without Russian resources.
    [TestMethod]
    [ScenarioCulture("ru")]
    public Task LoadingApp_RussianLanguage_Works()
        => AssertCultureAsync("ru", "02.09.2020 00:00:00", "Hello");

    [TestMethod]
    [ScenarioCulture("kn")]
    public Task LoadingApp_KannadaLanguage_Works()
        => AssertCultureAsync("kn", "2/9/2020 12:00:00 ಪೂರ್ವಾಹ್ನ", "ಹಲೋ");

    // The app's Program changes the culture, whose ICU data the app doesn't have.
    [TestMethod]
    [ScenarioCulture("fr")]
    public async Task LoadingApp_DynamicallySetLanguageThrows()
    {
        await Page.GotoAsync($"globalization/icu-sharding?{ProgramCulture.QueryParameter}=es");

        await Expect(Page.Locator("#blazor-error-ui")).ToHaveCSSAsync("display", "block");
        await BrowserConsole.WaitForErrorAsync(
            "Blazor detected a change in the application's culture that is not supported with the current project configuration.");
    }

    private async Task AssertCultureAsync(string culture, string expectedDate, string expectedText)
    {
        await NavigateToScenarioAsync("globalization/icu-sharding");

        await Expect(Page.Locator("#culture")).ToHaveTextAsync(culture);
        await Expect(Page.Locator("#dateTime")).ToHaveTextAsync(expectedDate);
        await Expect(Page.Locator("#localizedString")).ToHaveTextAsync(expectedText);
    }
}
