// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// Components read resources in the app's culture, on the server, in WebAssembly, and in the web view. The Selenium suite
/// had a Server class (the culture from a cookie that a culture picker set) and a WebAssembly class (the culture from the
/// URL); here the test runs the scenarios in the culture with [ScenarioCulture].
/// </summary>
[UITest]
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
}
