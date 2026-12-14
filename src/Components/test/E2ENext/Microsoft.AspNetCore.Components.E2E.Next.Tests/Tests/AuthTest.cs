// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Legacy AuthTest, which ServerAuthTest ran again on Server: CascadingAuthenticationState, AuthorizeView, and the
// authorization rules of pages that the router renders through AuthorizeRouteView. The tests navigate with the
// interactive router, which applies the rules; the server applies them to requests for the pages (not tested here). The
// legacy tests signed in with a sign-in page of the test server; these sign in with the test infrastructure. The
// standalone app gets the user from its host, as the legacy suite's hosted WebAssembly app did.
[TestClass]
[RequiresTestSignIn]
[RequiresGlobalInteractivity]
[DependsOnConfiguration(ConfigurationDimensions.Prerendering)]
public partial class AuthTest : ScenarioTest
{
    // The links of the auth scenarios' layout (BlazorE2E.Scenarios/Auth/AuthLayout.razor).
    private const string CascadingAuthenticationStateLink = "Cascading authentication state";
    private const string AuthorizeViewCases = "AuthorizeView cases";
    private const string PageAllowingAnonymous = "Page allowing anonymous";
    private const string PageRequiringAuthorization = "Page requiring any authentication";
    private const string PageRequiringPolicy = "Page requiring policy";
    private const string PageRequiringRole = "Page requiring role";
    private const string PageRequiringSlowAsyncPolicy = "Page requiring slow async policy";

    [TestMethod]
    public async Task CascadingAuthenticationState_Unauthenticated()
    {
        await NavigateToAuthTestAsync(CascadingAuthenticationStateLink);

        await Expect(Page.Locator("#identity-authenticated")).ToHaveTextAsync("False");
        await Expect(Page.Locator("#identity-name")).ToHaveTextAsync("");
        await Expect(Page.Locator("#test-claim")).ToHaveTextAsync("(none)");
        await AssertExpectedLayoutUsedAsync();
    }

    [TestMethod]
    public async Task CascadingAuthenticationState_Authenticated()
    {
        await SignInAsAsync("someone cool");

        await NavigateToAuthTestAsync(CascadingAuthenticationStateLink);

        await Expect(Page.Locator("#identity-authenticated")).ToHaveTextAsync("True");
        await Expect(Page.Locator("#identity-name")).ToHaveTextAsync("someone cool");
        await Expect(Page.Locator("#test-claim")).ToHaveTextAsync("Test claim value");
        await AssertExpectedLayoutUsedAsync();
    }

    [TestMethod]
    public async Task AuthorizeViewCases_NoAuthorizationRule_NotAuthorized()
    {
        await NavigateToAuthTestAsync(AuthorizeViewCases);

        await Expect(Page.Locator("#no-authorization-rule .not-authorized")).ToHaveTextAsync("You're not authorized, anonymous");
        await AssertExpectedLayoutUsedAsync();
    }

    [TestMethod]
    public async Task AuthorizeViewCases_NoAuthorizationRule_Authorized()
    {
        await SignInAsAsync("Some User");

        await NavigateToAuthTestAsync(AuthorizeViewCases);

        await Expect(Page.Locator("#no-authorization-rule .authorized")).ToHaveTextAsync("Welcome, Some User!");
        await AssertExpectedLayoutUsedAsync();
    }

    [TestMethod]
    public async Task AuthorizeViewCases_RequireRole_Authorized()
    {
        await SignInAsAsync("Some User", "IrrelevantRole", "TestRole");

        await NavigateToAuthTestAsync(AuthorizeViewCases);

        await Expect(Page.Locator("#authorize-role .authorized")).ToHaveTextAsync("Welcome, Some User!");
        await AssertExpectedLayoutUsedAsync();
    }

    [TestMethod]
    public async Task AuthorizeViewCases_RequireRole_NotAuthorized()
    {
        await SignInAsAsync("Some User", "IrrelevantRole");

        await NavigateToAuthTestAsync(AuthorizeViewCases);

        await Expect(Page.Locator("#authorize-role .not-authorized")).ToHaveTextAsync("You're not authorized, Some User");
        await AssertExpectedLayoutUsedAsync();
    }

    [TestMethod]
    public async Task AuthorizeViewCases_RequirePolicy_Authorized()
    {
        await SignInAsAsync("Bert");

        await NavigateToAuthTestAsync(AuthorizeViewCases);

        await Expect(Page.Locator("#authorize-policy .authorized")).ToHaveTextAsync("Welcome, Bert!");
        await AssertExpectedLayoutUsedAsync();
    }

    [TestMethod]
    public async Task AuthorizeViewCases_RequirePolicy_NotAuthorized()
    {
        await SignInAsAsync("Mallory");

        await NavigateToAuthTestAsync(AuthorizeViewCases);

        await Expect(Page.Locator("#authorize-policy .not-authorized")).ToHaveTextAsync("You're not authorized, Mallory");
        await AssertExpectedLayoutUsedAsync();
    }

    [TestMethod]
    public async Task Router_AllowAnonymous_Anonymous()
    {
        await NavigateToAuthTestAsync(PageAllowingAnonymous);

        await Expect(Page.Locator("#auth-success")).ToHaveTextAsync("Welcome to PageAllowingAnonymous!");
        await AssertExpectedLayoutUsedAsync();
    }

    [TestMethod]
    public async Task Router_AllowAnonymous_Authenticated()
    {
        await SignInAsAsync("Bert");

        await NavigateToAuthTestAsync(PageAllowingAnonymous);

        await Expect(Page.Locator("#auth-success")).ToHaveTextAsync("Welcome to PageAllowingAnonymous!");
        await AssertExpectedLayoutUsedAsync();
    }

    [TestMethod]
    public async Task Router_RequireAuthorization_Authorized()
    {
        await SignInAsAsync("Bert");

        await NavigateToAuthTestAsync(PageRequiringAuthorization);

        await Expect(Page.Locator("#auth-success")).ToHaveTextAsync("Welcome to PageRequiringAuthorization!");
        await AssertExpectedLayoutUsedAsync();
    }

    [TestMethod]
    public async Task Router_RequireAuthorization_NotAuthorized()
    {
        await NavigateToAuthTestAsync(PageRequiringAuthorization);

        await Expect(Page.Locator("#auth-failure")).ToHaveTextAsync("Sorry, anonymous, you're not authorized.");
        await AssertExpectedLayoutUsedAsync();
    }

    [TestMethod]
    public async Task Router_RequirePolicy_Authorized()
    {
        await SignInAsAsync("Bert");

        await NavigateToAuthTestAsync(PageRequiringPolicy);

        await Expect(Page.Locator("#auth-success")).ToHaveTextAsync("Welcome to PageRequiringPolicy!");
        await AssertExpectedLayoutUsedAsync();
    }

    [TestMethod]
    public async Task Router_RequirePolicy_NotAuthorized()
    {
        await SignInAsAsync("Mallory");

        await NavigateToAuthTestAsync(PageRequiringPolicy);

        await Expect(Page.Locator("#auth-failure")).ToHaveTextAsync("Sorry, Mallory, you're not authorized.");
        await AssertExpectedLayoutUsedAsync();
    }

    [TestMethod]
    public async Task Router_RequireRole_Authorized()
    {
        await SignInAsAsync("Bert", "IrrelevantRole", "TestRole");

        await NavigateToAuthTestAsync(PageRequiringRole);

        await Expect(Page.Locator("#auth-success")).ToHaveTextAsync("Welcome to PageRequiringRole!");
        await AssertExpectedLayoutUsedAsync();
    }

    [TestMethod]
    public async Task Router_RequireRole_NotAuthorized()
    {
        await SignInAsAsync("Bert", "IrrelevantRole");

        await NavigateToAuthTestAsync(PageRequiringRole);

        await Expect(Page.Locator("#auth-failure")).ToHaveTextAsync("Sorry, Bert, you're not authorized.");
        await AssertExpectedLayoutUsedAsync();
    }

    // One AuthorizeRouteView renders every page, so an authorization that a later navigation superseded must not apply
    // to the later page.
    [TestMethod]
    public async Task Router_SupersededAuthorizationResultIsNotAppliedToNewPage()
    {
        await SignInAsAsync("Bert", "IrrelevantRole");
        await NavigateToAuthTestAsync(PageRequiringSlowAsyncPolicy);
        await Expect(Page.Locator("body")).ToContainTextAsync("Authorizing...");

        await ClickLinkAsync(PageRequiringRole);
        await Expect(Page.Locator("#auth-failure")).ToHaveTextAsync("Sorry, Bert, you're not authorized.");

        // The slow authorization succeeds now. The app applies its result in the work that the release starts, which
        // ends before the app handles the second release.
        await Page.Locator("#release-slow-auth").ClickAsync();
        await Expect(Page.Locator("#slow-auth-settled")).ToHaveTextAsync("True");
        await Page.Locator("#release-slow-auth").ClickAsync();
        await Expect(Page.Locator("#slow-auth-releases")).ToHaveTextAsync("2");

        await Expect(Page.Locator("#auth-failure")).ToHaveTextAsync("Sorry, Bert, you're not authorized.");
        await Expect(Page.Locator("#slow-auth-success")).ToHaveCountAsync(0);
        await AssertExpectedLayoutUsedAsync();
    }

    // The legacy sign-in page gave every user the test claim.
    private Task SignInAsAsync(string userName, params string[] roles)
    {
        var user = new TestUser(userName) { Claims = { new("test-claim", "Test claim value") } };
        foreach (var role in roles)
        {
            user.Roles.Add(role);
        }

        return Context.SignInAsync(user);
    }

    private async Task NavigateToAuthTestAsync(string authLinkText)
    {
        await NavigateToScenarioAsync("auth/home");
        await ClickLinkAsync(authLinkText);
    }

    private Task ClickLinkAsync(string linkText)
        => Page.GetByRole(AriaRole.Link, new() { Name = linkText, Exact = true }).ClickAsync();

    private Task AssertExpectedLayoutUsedAsync()
        => Expect(Page.Locator("#auth-links")).ToBeVisibleAsync();
}
