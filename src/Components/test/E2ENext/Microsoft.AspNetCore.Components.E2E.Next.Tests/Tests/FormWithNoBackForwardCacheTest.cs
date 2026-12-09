// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// A form with method=get, and the browser's history. Playwright's Chromium doesn't use the back/forward cache, so going
// back loads or re-renders the page, like the Selenium suite's context that disabled it.
[UITest]
[RequiresStaticRendering]
public partial class FormWithNoBackForwardCacheTest : ScenarioTest
{
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanUseFormWithMethodGet(bool suppressEnhancedNavigation)
    {
        await NavigateToScenarioAsync("forms/method-get");
        await Expect(Page.Locator("h2")).ToHaveTextAsync("Form with method=get");
        await AssertUiStateAsync("Initial value", false);

        await Page.Locator("#mystring").FillAsync("Edited value");
        await Page.Locator("#mybool").CheckAsync();
        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator("#submit-get-form").ClickAsync());
        Assert.AreEqual(suppressEnhancedNavigation ? BlazorNavigationKind.FullPageLoad : BlazorNavigationKind.Enhanced, navigation.Kind);
        await AssertUiStateAsync("Edited value", true);
        await Expect(Page).ToHaveURLAsync(new Regex(@"MyString=Edited\+value.*MyBool=True|MyBool=True.*MyString=Edited\+value"));

        await Page.RunAndWaitForBlazorNavigationAsync(() => Page.GoBackAsync());
        await AssertUiStateAsync("Initial value", false);
        await Expect(Page).Not.ToHaveURLAsync(new Regex("MyString|MyBool"));

        await Page.RunAndWaitForBlazorNavigationAsync(() => Page.GoForwardAsync());
        await AssertUiStateAsync("Edited value", true);
        await Expect(Page).ToHaveURLAsync(new Regex(@"MyString=Edited\+value"));
    }

    // The inputs show the values too: enhanced navigation updates their values, and a new document renders them.
    private async Task AssertUiStateAsync(string expectedString, bool expectedBool)
    {
        await Expect(Page.Locator("#mystring-value")).ToHaveTextAsync(expectedString);
        await Expect(Page.Locator("#mybool-value")).ToHaveTextAsync(expectedBool.ToString());
        await Expect(Page.Locator("#mystring")).ToHaveValueAsync(expectedString);
        if (expectedBool)
        {
            await Expect(Page.Locator("#mybool")).ToBeCheckedAsync();
        }
        else
        {
            await Expect(Page.Locator("#mybool")).Not.ToBeCheckedAsync();
        }
    }
}
