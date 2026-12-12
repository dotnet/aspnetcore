// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

// Tests sign browser contexts in as users of an app that uses ASP.NET Core Identity, with an in-memory user store whose
// user is alice (ID 1, alice@contoso.com). The app's /auth/user endpoint shows the request's user as "name ID
// authentication-type".
[TestClass]
public partial class SignInTests : PageTest<App>
{
    // The app finds the user with its Identity, and builds the principal as its sign-in does.
    [TestMethod]
    [DataRow("alice")]
    [DataRow("alice@contoso.com")]
    [DataRow("1")]
    public async Task SignInAsync_TheAppBuildsTheUsersPrincipal(string user)
    {
        await Context.SignInAsync(user);

        Assert.AreEqual("alice 1 Identity.Application", await GetUserAsync());
    }

    [TestMethod]
    public async Task SignInAsync_WithATestUser_GivesAPrincipalWithItsClaims()
    {
        await Context.SignInAsync(new TestUser("bob") { Roles = { "reader" } });

        Assert.AreEqual("bob bob ComponentsTesting reader:True", await GetUserAsync("?role=reader"));
    }

    [TestMethod]
    public async Task SignInAsync_AppliesToCircuits()
    {
        await Context.SignInAsync("alice");

        await Page.GotoAndWaitForBlazorReadyAsync("/user-info");

        await Expect(Page.GetByRole(AriaRole.Status)).ToHaveTextAsync("alice");
    }

    // Without a test sign-in, requests use the app's own authentication.
    [TestMethod]
    public async Task WithoutTestSignIn_TheAppsAuthenticationApplies()
    {
        Assert.AreEqual("anonymous", await GetUserAsync());

        await Context.APIRequest.GetAsync($"{App.Url}/auth/sign-in-with-identity?user=alice");

        Assert.AreEqual("alice 1 Identity.Application", await GetUserAsync());
    }

    // The app's challenge applies: an anonymous request for a page that needs a user gets the app's redirect.
    [TestMethod]
    public async Task OnlyAuthenticationChanges_TheAppsChallengeApplies()
    {
        var anonymous = await Context.APIRequest.GetAsync($"{App.Url}/auth/protected", new() { MaxRedirects = 0 });
        Assert.AreEqual(302, anonymous.Status);
        StringAssert.Contains(anonymous.Headers["location"], "/Account/Login");

        await Context.SignInAsync("alice");
        var signedIn = await Context.APIRequest.GetAsync($"{App.Url}/auth/protected", new() { MaxRedirects = 0 });

        Assert.AreEqual("protected", await signedIn.TextAsync());
    }

    [TestMethod]
    public async Task SignOutAsync_SignsTheContextOut()
    {
        await Context.SignInAsync("alice");

        await Context.SignOutAsync();

        Assert.AreEqual("anonymous", await GetUserAsync());
    }

    // A test that signs in as a user that the app doesn't know fails, with the app's explanation.
    [TestMethod]
    public async Task SignInAsync_AsAnUnknownUser_TheAppReportsIt()
    {
        await Context.SignInAsync("nobody");

        Assert.AreEqual("anonymous", await GetUserAsync());
        await ServerLog.WaitForErrorAsync("The test signed in as 'nobody', which the app doesn't know.");
    }

    private async Task<string> GetUserAsync(string query = "")
        => await (await Context.APIRequest.GetAsync($"{App.Url}/auth/user{query}")).TextAsync();
}
