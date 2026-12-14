// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[TestClass]
[RequiresInteractivity]
// The exception is unhandled on purpose. When the page runs on the server, it also ends the circuit, which the app logs.
[AllowErrors(ExceptionMessage)]
[DependsOnConfiguration(ConfigurationDimensions.Interactivity | ConfigurationDimensions.Prerendering)]
public partial class ErrorNotificationTest : ScenarioTest
{
    private const string ExceptionMessage = "Doing something that won't work!";

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("error-notification/error");
    }

    // The legacy test names are swapped: this one reloads.
    [TestMethod]
    public async Task ShowsErrorNotification_OnError_Dismiss()
    {
        var errorUi = Page.Locator("#blazor-error-ui");
        await Expect(errorUi).ToHaveCSSAsync("display", "none");

        await Page.Locator("#throw-simple-exception").ClickAsync();

        await Expect(errorUi).ToHaveCSSAsync("display", "block");
        await BrowserConsole.WaitForErrorAsync(ExceptionMessage);

        // The reload link reloads the page, which starts the app again.
        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => errorUi.Locator(".reload").ClickAsync());
        Assert.AreEqual(BlazorNavigationKind.FullPageLoad, navigation.Kind);
        await Expect(Page).ToHaveURLAsync(new Regex("/error-notification/error$"));
        await Expect(errorUi).ToHaveCSSAsync("display", "none");
        await Expect(Page.Locator("#throw-simple-exception")).ToBeVisibleAsync();
    }

    // The legacy test names are swapped: this one dismisses.
    [TestMethod]
    public async Task ShowsErrorNotification_OnError_Reload()
    {
        var errorUi = Page.Locator("#blazor-error-ui");
        await Expect(errorUi).ToHaveCSSAsync("display", "none");

        await Page.Locator("#throw-simple-exception").ClickAsync();
        await Expect(errorUi).ToHaveCSSAsync("display", "block");
        await BrowserConsole.WaitForErrorAsync(ExceptionMessage);

        await errorUi.Locator(".dismiss").ClickAsync();
        await Expect(errorUi).ToHaveCSSAsync("display", "none");
    }
}
