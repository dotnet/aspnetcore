// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2ETest.Infrastructure;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure.ServerFixtures;
using Microsoft.AspNetCore.E2ETesting;
using OpenQA.Selenium;
using TestServer;
using Xunit.Abstractions;

namespace Microsoft.AspNetCore.Components.E2ETest.Tests;

public class RemoteAuthenticationTest :
    ServerTestBase<TrimmingServerFixture<RemoteAuthenticationStartup>>
{
    public RemoteAuthenticationTest(
        BrowserFixture browserFixture,
        TrimmingServerFixture<RemoteAuthenticationStartup> serverFixture,
        ITestOutputHelper output)
        : base(browserFixture, serverFixture, output)
    {
    }

    [Fact]
    public void ConcurrentMsalInitialization_UsesSingleInitializedClient()
    {
        Navigate("/subdir/msal-initialization.html");

        var result = Browser.Exists(By.Id("result"));
        Browser.Equal("PASS", () => result.GetDomAttribute("data-status"));

        Browser.Navigate().Refresh();
        result = Browser.Exists(By.Id("result"));
        Browser.Equal("PASS", () => result.GetDomAttribute("data-status"));
    }

    [Fact]
    public void LoginCallback_OffersNavigationToApplicationBase()
    {
        Navigate("/subdir/authentication/login-callback");

        var recoveryLink = Browser.Exists(By.LinkText("return to the application"));
        var applicationBaseUri = new Uri(_serverFixture.RootUri, "/subdir/").AbsoluteUri;
        Browser.Equal(applicationBaseUri, () => recoveryLink.GetDomProperty("href"));
        Browser.Equal(new Uri(_serverFixture.RootUri, "/subdir/authentication/login-callback").AbsoluteUri, () => Browser.Url);

        recoveryLink.Click();

        Browser.Equal(applicationBaseUri, () => Browser.Url);
    }

    [Fact]
    public void NavigateToLogin_PreservesExtraQueryParams()
    {
        // If the preservedExtraQueryParams passed to NavigateToLogin by RedirectToLogin gets trimmed,
        // the OIDC endpoints will fail to authenticate the user.
        Navigate("/subdir/test-remote-authentication");

        var heading = Browser.Exists(By.TagName("h1"));
        Browser.Equal("Hello, Jane Doe!", () => heading.Text);
    }
}
