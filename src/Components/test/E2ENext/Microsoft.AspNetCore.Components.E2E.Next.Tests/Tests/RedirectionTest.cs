// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using BlazorE2E.Scenarios.Redirections;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Redirections from server-side code during static rendering, with and without streaming and enhanced navigation.
// Each case runs with NavigationManager throwing NavigationException to stop rendering (the default) and without.
[UITest]
[RequiresStaticRendering]
[AppContextSwitch(FrameworkSwitches.DisableThrowNavigationException, FromParameter = "disableThrowNavigationException")]
public partial class RedirectionTest : ScenarioTest
{
    private const string InternalTarget = "/nav/scroll-to-hash?foo=%F0%9F%99%82";

    private string _externalNavigationTarget = null!;

    // External redirections need another origin. The run's app without options serves the target page there, reached
    // directly rather than through the proxy, which this app uses.
    protected override async Task ConfigureAppAsync(AppOptions options)
    {
        var otherOrigin = await StartAppAsync(new AppOptions());
        _externalNavigationTarget = $"{otherOrigin.AppUrl}/external-navigation-target";
        options.Configuration[ExternalNavigationTarget.ConfigurationKey] = _externalNavigationTarget;
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RedirectStreamingGetToInternal(bool disableThrowNavigationException)
    {
        await GoToRedirectionsAsync();

        var navigation = await ClickLinkAsync("Streaming GET with internal redirection");
        await ExpectFullNavigationToInternalTargetAsync(navigation);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RedirectStreamingGetToExternal(bool disableThrowNavigationException)
    {
        await GoToRedirectionsAsync();

        var navigation = await ClickLinkAsync("Streaming GET with external redirection");
        await ExpectExternalNavigationAsync(navigation);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RedirectStreamingPostToInternal(bool disableThrowNavigationException)
    {
        await GoToRedirectionsAsync();

        var navigation = await SubmitFormAsync("form-streaming-internal");

        // The redirection adds a history entry after the one for the form post. Chrome's back button skips the form
        // post's entry, because the page left it from script, but Playwright goes back to the previous entry, which
        // would post the form again. So this case doesn't check going back.
        await ExpectFullNavigationToInternalTargetAsync(navigation, checkGoingBack: false);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RedirectStreamingPostToExternal(bool disableThrowNavigationException)
    {
        await GoToRedirectionsAsync();

        var navigation = await SubmitFormAsync("form-streaming-external");
        await ExpectExternalNavigationAsync(navigation);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RedirectEnhancedGetToInternal(bool disableThrowNavigationException)
    {
        await GoToRedirectionsAsync();

        var navigation = await ClickLinkAsync("Enhanced GET with internal redirection");
        await ExpectEnhancedNavigationToInternalTargetAsync(navigation);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RedirectEnhancedGetToExternal(bool disableThrowNavigationException)
    {
        await GoToRedirectionsAsync();

        var navigation = await ClickLinkAsync("Enhanced GET with external redirection");
        await ExpectExternalNavigationAsync(navigation);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RedirectEnhancedPostToInternal(bool disableThrowNavigationException)
    {
        await GoToRedirectionsAsync();

        var navigation = await SubmitFormAsync("form-enhanced-internal");
        await ExpectEnhancedNavigationToInternalTargetAsync(navigation);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RedirectEnhancedPostToExternal(bool disableThrowNavigationException)
    {
        await GoToRedirectionsAsync();

        var navigation = await SubmitFormAsync("form-enhanced-external");
        await ExpectExternalNavigationAsync(navigation);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RedirectStreamingEnhancedGetToInternal(bool disableThrowNavigationException)
    {
        await GoToRedirectionsAsync();

        var navigation = await ClickLinkAsync("Streaming enhanced GET with internal redirection");
        await ExpectEnhancedNavigationToInternalTargetAsync(navigation);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RedirectStreamingEnhancedGetToExternal(bool disableThrowNavigationException)
    {
        await GoToRedirectionsAsync();

        var navigation = await ClickLinkAsync("Streaming enhanced GET with external redirection");
        await ExpectExternalNavigationAsync(navigation);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RedirectStreamingEnhancedPostToInternal(bool disableThrowNavigationException)
    {
        await GoToRedirectionsAsync();

        var navigation = await SubmitFormAsync("form-streaming-enhanced-internal");
        await ExpectEnhancedNavigationToInternalTargetAsync(navigation);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RedirectStreamingEnhancedPostToExternal(bool disableThrowNavigationException)
    {
        await GoToRedirectionsAsync();

        var navigation = await SubmitFormAsync("form-streaming-enhanced-external");
        await ExpectExternalNavigationAsync(navigation);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RedirectEnhancedNonBlazorGetToInternal(bool disableThrowNavigationException)
    {
        await GoToRedirectionsAsync();

        var navigation = await ClickLinkAsync("Enhanced GET to non-Blazor endpoint with internal redirection");
        await ExpectEnhancedNavigationToInternalTargetAsync(navigation, expectedTarget: "/nav/scroll-to-hash");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RedirectEnhancedNonBlazorGetToExternal(bool disableThrowNavigationException)
    {
        await GoToRedirectionsAsync();

        var navigation = await ClickLinkAsync("Enhanced GET to non-Blazor endpoint with external redirection");
        await ExpectExternalNavigationAsync(navigation, hasQuery: false);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RedirectEnhancedNonBlazorPostToInternal(bool disableThrowNavigationException)
    {
        await GoToRedirectionsAsync();

        var navigation = await SubmitFormAsync("form-nonblazor-enhanced-internal");
        await ExpectEnhancedNavigationToInternalTargetAsync(navigation, expectedTarget: "/nav/scroll-to-hash");
    }

    // A component that throws NavigationException inside an error boundary still redirects.
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RedirectEnhancedGetToInternalWithErrorBoundary(bool disableThrowNavigationException)
    {
        await GoToRedirectionsAsync();

        var navigation = await ClickLinkAsync("Enhanced GET with redirect inside error boundary");
        await ExpectEnhancedNavigationToInternalTargetAsync(navigation);
    }

    // NavigateTo throws to stop rendering. After an await, the exception also faults a task that tracks the rendering, and
    // nothing may leave that task unobserved. The runtime reports an unobserved task exception only when it finalizes the
    // task, outside of the test's requests, so the test has an app of its own and collects the garbage itself. The
    // throwing case fails until https://github.com/dotnet/aspnetcore/issues/66118 is fixed.
    [TestMethod]
    [DedicatedApp]
    [DataRow(false)]
    [DataRow(true)]
    public async Task NavigationException_InAsyncContext_DoesNotBecomeUnobservedTaskException(bool disableThrowNavigationException)
    {
        await Page.GotoAsync(GetScenarioUrl("redirect/get"));
        await Expect(Page.Locator("h1")).ToHaveTextAsync("Scroll to hash");

        await Server.CollectGarbageAsync();
        await ServerLog.AssertNoUnexpectedErrorsAsync();
    }

    private async Task GoToRedirectionsAsync()
    {
        await NavigateToScenarioAsync("redirect");
        await Expect(Page.Locator("h1")).ToHaveTextAsync("Redirections");
    }

    private Task<BlazorNavigation> ClickLinkAsync(string text)
        => Page.RunAndWaitForBlazorNavigationAsync(() => Page.GetByRole(AriaRole.Link, new() { Name = text, Exact = true }).ClickAsync());

    private Task<BlazorNavigation> SubmitFormAsync(string formId)
        => Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator($"#{formId} button").ClickAsync());

    // Without enhanced navigation, the browser loads the target as a new document. The element with the URL's hash
    // streams in later, and the browser scrolls to it.
    private async Task ExpectFullNavigationToInternalTargetAsync(BlazorNavigation navigation, bool checkGoingBack = true)
    {
        Assert.AreEqual(BlazorNavigationKind.FullPageLoad, navigation.Kind);
        await Expect(Page.Locator("h1")).ToHaveTextAsync("Scroll to hash");
        await Expect(Page).ToHaveURLAsync(EndsWith($"{InternalTarget}#some-content"));
        await Page.WaitForFunctionAsync("() => window.scrollY > 500");

        if (checkGoingBack)
        {
            await ExpectBackToRedirectionsAsync();
        }
    }

    // Enhanced navigation updates the existing document. A redirected 'fetch' doesn't disclose the target's hash, so
    // the URL has no hash.
    private async Task ExpectEnhancedNavigationToInternalTargetAsync(BlazorNavigation navigation, string expectedTarget = InternalTarget)
    {
        Assert.AreEqual(BlazorNavigationKind.Enhanced, navigation.Kind);
        await Expect(Page.Locator("h1")).ToHaveTextAsync("Scroll to hash");
        await Expect(Page).ToHaveURLAsync(EndsWith(expectedTarget));

        await ExpectBackToRedirectionsAsync();
    }

    // Going back returns to the page from before the redirection.
    private async Task ExpectBackToRedirectionsAsync()
    {
        await Page.GoBackAsync();
        await Expect(Page.Locator("h1")).ToHaveTextAsync("Redirections");
        await Expect(Page).ToHaveURLAsync(EndsWith("/redirect"));
    }

    // Another origin is always a new document.
    private async Task ExpectExternalNavigationAsync(BlazorNavigation navigation, bool hasQuery = true)
    {
        Assert.AreEqual(BlazorNavigationKind.FullPageLoad, navigation.Kind);
        var expected = new Uri(hasQuery ? $"{_externalNavigationTarget}?foo=%F0%9F%99%82" : _externalNavigationTarget);
        await Expect(Page.Locator("#external-navigation-target")).ToBeVisibleAsync();
        Assert.AreEqual(expected, new Uri(Page.Url));
    }

    private static Regex EndsWith(string urlSuffix) => new($"{Regex.Escape(urlSuffix)}$");
}
