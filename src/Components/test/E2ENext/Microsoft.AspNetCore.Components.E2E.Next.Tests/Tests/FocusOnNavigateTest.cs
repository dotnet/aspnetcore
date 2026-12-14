// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// FocusOnNavigate in a router that renders on the server: blazor.web.js applies the focus after the page loads, after
// enhanced navigations, and after streaming. The app's router focuses the element with data-focus-on-navigate. The
// Selenium suite ran these tests in a statically rendered app; here they run with static rendering, and the test of an
// interactive component in the configuration that runs mixed render modes.
[TestClass]
public partial class FocusOnNavigateTest : ScenarioTest
{
    // The streaming page waits for its end with a server lock.
    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.ConfigureTestServices(LockedStreamingControl.Register);
        return Task.CompletedTask;
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task FocusIsMoved_AfterInitialPageLoad_WhenNoElementHasFocus()
    {
        await NavigateToScenarioAsync("focus-on-navigate/static");

        await Expect(Page.Locator("[data-focus-on-navigate]")).ToBeFocusedAsync();
    }

    // The Selenium suite's host page focused the element with a script that ran before blazor.web.js. Here the test
    // focuses it while it holds blazor.web.js. The page is ready once it has loaded, after blazor.web.js has decided
    // whether to move the focus.
    [TestMethod]
    [RequiresStaticRendering]
    public async Task FocusIsPreserved_AfterInitialPageLoad_WhenAnyElementHasFocus()
    {
        var focusedElement = Page.Locator("[data-focus-on-load]");
        await using (await GoToWithBlazorScriptHeldAsync("focus-on-navigate/static-with-other-focused-element"))
        {
            await focusedElement.FocusAsync();
        }

        await Page.WaitForBlazorReadyAsync();

        await Expect(focusedElement).ToBeFocusedAsync();
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task FocusIsPreserved_AfterInitialPageLoad_WhenAutofocusedElementIsPresent()
    {
        await NavigateToScenarioAsync("focus-on-navigate/autofocus");

        await Expect(Page.Locator("[autofocus]")).ToBeFocusedAsync();
    }

    // blazor.web.js applies the focus when an enhanced navigation ends, before the navigation's wait finishes.
    [TestMethod]
    [RequiresStaticRendering]
    public async Task FocusIsPreserved_OnEnhancedNavigation_WhenNoElementMatchesSelector()
    {
        await NavigateToScenarioAsync("focus-on-navigate/static");
        var homeLink = Page.GetByRole(AriaRole.Link, new() { Name = "Home", Exact = true });

        await FollowLinkAsync(homeLink);

        await Expect(Page.Locator("h1")).ToHaveTextAsync("Focus on navigate");
        await Expect(homeLink).ToBeFocusedAsync();
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task FocusIsMoved_OnEnhancedNavigation_WhenAnyElementMatchesSelector()
    {
        await NavigateToScenarioAsync("focus-on-navigate");

        await FollowLinkAsync(Page.GetByRole(AriaRole.Link, new() { Name = "Statically rendered", Exact = true }));

        await Expect(Page.Locator("[data-focus-on-navigate]")).ToBeFocusedAsync();
    }

    // The navigation moves the focus to the field. Posting the form to the same page keeps it on the submit button.
    [TestMethod]
    [RequiresStaticRendering]
    public async Task FocusIsPreserved_OnEnhancedFormPost_WhenAnyElementMatchesSelector()
    {
        await NavigateToScenarioAsync("focus-on-navigate");
        await FollowLinkAsync(Page.GetByRole(AriaRole.Link, new() { Name = "Form submission", Exact = true }));
        var valueToSubmit = Page.Locator("#value-to-submit");
        await Expect(valueToSubmit).ToBeFocusedAsync();

        await valueToSubmit.FillAsync("Some value");
        var submitButton = Page.Locator("#submit-button");
        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => submitButton.ClickAsync());

        Assert.AreEqual(BlazorNavigationKind.Enhanced, navigation.Kind);
        await Expect(Page.Locator("#submitted-value")).ToHaveTextAsync("Some value");
        await Expect(submitButton).ToBeFocusedAsync();
    }

    // blazor.web.js applies the focus once the page has loaded, which is when the stream ends.
    [TestMethod]
    [RequiresStaticRendering]
    public async Task FocusIsMoved_AfterStreaming_WhenElementMatchesSelector()
    {
        await StartStreamingPageAsync();
        Assert.AreEqual("BODY", await Page.EvaluateAsync<string>("() => document.activeElement.tagName"));

        await GetServerLock(LockedStreamingControl.End).ReleaseAsync();

        await Expect(Page.Locator("#streaming-status")).ToHaveTextAsync("Complete");
        await Page.WaitForBlazorReadyAsync();
        await Expect(Page.Locator("h1[data-focus-on-navigate]")).ToBeFocusedAsync();
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task FocusIsPreserved_AfterStreaming_WhenElementMatchesSelector()
    {
        await StartStreamingPageAsync();
        Assert.AreEqual("BODY", await Page.EvaluateAsync<string>("() => document.activeElement.tagName"));

        var focusableInput = Page.Locator("#focusable-input");
        await focusableInput.ClickAsync();
        await Expect(focusableInput).ToBeFocusedAsync();

        await GetServerLock(LockedStreamingControl.End).ReleaseAsync();

        await Expect(Page.Locator("#streaming-status")).ToHaveTextAsync("Complete");
        await Page.WaitForBlazorReadyAsync();
        await Expect(focusableInput).ToBeFocusedAsync();
    }

    // The enhanced navigation focuses the heading that the server prerendered for the interactive component. Its
    // interactive render replaces the heading, and blazor.web.js focuses the new one.
    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    public async Task FocusIsRestored_WhenInteractiveRenderReplacesFocusedPrerenderedElement()
    {
        await NavigateToScenarioAsync("focus-on-navigate");

        await FollowLinkAsync(Page.GetByRole(AriaRole.Link, new() { Name = "Interactive prerender", Exact = true }));

        await Expect(Page.Locator("#focus-prerender-renderer")).ToHaveTextAsync("Server");
        await Expect(Page.Locator("#focus-prerender-target")).ToBeFocusedAsync();
    }

    private async Task FollowLinkAsync(ILocator link)
    {
        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => link.ClickAsync());
        Assert.AreEqual(BlazorNavigationKind.Enhanced, navigation.Kind);
    }

    // Loads the streaming page until the server reaches the end of the stream, which the test releases.
    private async Task StartStreamingPageAsync()
    {
        await Page.GotoAsync("focus-on-navigate/stream", new() { WaitUntil = WaitUntilState.Commit });
        await GetServerLock(LockedStreamingControl.End).WaitUntilReachedAsync();
        await Expect(Page.Locator("#streaming-status")).ToHaveTextAsync("Streaming...");
        await Page.WaitForBlazorStartedAsync();
    }
}
