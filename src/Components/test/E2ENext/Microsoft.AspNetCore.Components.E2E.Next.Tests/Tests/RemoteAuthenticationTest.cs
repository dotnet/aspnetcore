// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// From the Selenium suite: the WebAssembly components of a Blazor Web App sign in with OIDC (BlazorE2E.RemoteAuthApp).
// They pass the identity provider extra query parameters, which the trimmer mustn't remove; the published Release runs
// check that. The MSAL page checks MSAL's initialization. The tests don't depend on the run's configuration, so they run
// once.
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
public partial class RemoteAuthenticationTest : PageTest<BlazorE2E.RemoteAuthApp.Program>
{
    [TestMethod]
    public async Task ConcurrentMsalInitialization_UsesSingleInitializedClient()
    {
        await Page.GotoAsync("msal-initialization.html");

        var result = Page.Locator("#result");
        await Expect(result).ToHaveAttributeAsync("data-status", "PASS");

        await Page.ReloadAsync();
        await Expect(result).ToHaveAttributeAsync("data-status", "PASS");
    }

    // The identity provider signs in only when the request has the extra query parameter.
    [TestMethod]
    public async Task NavigateToLogin_PreservesExtraQueryParams()
    {
        await Page.GotoAsync("test-remote-authentication");

        await Expect(Page.Locator("h1")).ToHaveTextAsync("Hello, Jane Doe!");
    }
}
