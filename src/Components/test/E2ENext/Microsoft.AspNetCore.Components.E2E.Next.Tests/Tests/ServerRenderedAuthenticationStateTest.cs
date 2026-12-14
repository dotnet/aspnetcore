// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Web;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Legacy ServerRenderedAuthenticationStateTest, DefaultAuthenticationStateSerializationOptionsTest, and NoInteractivityTest's
// CanUseServerAuthenticationStateByDefault: the user of the request reaches static components, interactive Server
// components, and (through AddAuthenticationStateSerialization) interactive WebAssembly components. The tests sign in with
// the app's own fake sign-in, whose "Log in" and "Log out" links load the page again, because it lets them choose the
// principal's claim types. The Web App serializes all claims, as the legacy ServerRenderedAuthenticationStateTest set.
[TestClass]
public partial class ServerRenderedAuthenticationStateTest : ScenarioTest
{
    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [DataRow("Static")]
    [DataRow("Server")]
    [DataRow("WebAssembly")]
    public async Task CanUseServerAuthenticationState(string platform)
    {
        var page = platform switch
        {
            "Static" => "auth-state/static",
            "Server" => "auth-state/server-interactive",
            _ => "auth-state/webassembly-interactive",
        };
        await NavigateToScenarioAsync(page);

        await VerifyLoggedOutAsync(platform);

        await ClickAndWaitForPageAsync("Log in", "YourUsername");

        await VerifyLoggedInAsync(platform);

        await ClickAndWaitForPageAsync("Log out", "");

        await VerifyLoggedOutAsync(platform);
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    public async Task CanUseCustomNameAndRoleTypeOnWebAssembly()
    {
        await NavigateToScenarioAsync("auth-state/webassembly-interactive?roleClaimType=role&nameClaimType=name");

        await VerifyLoggedOutAsync("WebAssembly");

        await ClickAndWaitForPageAsync("Log in", "YourUsername");

        await VerifyLoggedInAsync("WebAssembly");
        await Expect(Page.Locator("#additional-claim")).ToHaveTextAsync("(none)");

        await ClickAndWaitForPageAsync("Log out", "");

        await VerifyLoggedOutAsync("WebAssembly");
    }

    // The Web App adds a claim when it deserializes the state in WebAssembly, from the page's additionalClaim parameter.
    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    public async Task CanCustomizeAuthenticationStateDeserialization()
    {
        await NavigateToScenarioAsync("auth-state/webassembly-interactive?additionalClaim=Custom%20claim%20value");

        await VerifyLoggedOutAsync("WebAssembly");
        await Expect(Page.Locator("#additional-claim")).ToHaveTextAsync("(none)");

        await ClickAndWaitForPageAsync("Log in", "YourUsername");

        await VerifyLoggedInAsync("WebAssembly");
        await Expect(Page.Locator("#additional-claim")).ToHaveTextAsync("Custom claim value");

        await ClickAndWaitForPageAsync("Log out", "");

        await VerifyLoggedOutAsync("WebAssembly");
        await Expect(Page.Locator("#additional-claim")).ToHaveTextAsync("(none)");
    }

    // Legacy DefaultAuthenticationStateSerializationOptionsTest: by default, the server passes only the name and role
    // claims to WebAssembly.
    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [AppConfiguration("Auth:SerializeAllClaims", "false")]
    public async Task DoesNotSerializeAllClaimsByDefault()
    {
        await NavigateToScenarioAsync("auth-state/webassembly-interactive?roleClaimType=role&nameClaimType=name");

        await ClickAndWaitForPageAsync("Log in", "YourUsername");

        await Expect(Page.Locator("#is-interactive")).ToHaveTextAsync("True");
        await Expect(Page.Locator("#platform")).ToHaveTextAsync("WebAssembly");
        await Expect(Page.Locator("#identity-authenticated")).ToHaveTextAsync("True");
        await Expect(Page.Locator("#identity-name")).ToHaveTextAsync("YourUsername");
        await Expect(Page.Locator("#is-in-test-role-1")).ToHaveTextAsync("True");
        await Expect(Page.Locator("#is-in-test-role-2")).ToHaveTextAsync("True");

        // While the name and role claims are serialized by default, the test claim is not.
        await Expect(Page.Locator("#test-claim")).ToHaveTextAsync("(none)");
    }

    // Legacy NoInteractivityTest's CanUseServerAuthenticationStateByDefault, in an app without interactivity.
    [TestMethod]
    [RequiresStaticRendering]
    public async Task CanUseServerAuthenticationStateByDefault()
    {
        await NavigateToScenarioAsync("auth-state/static");

        await VerifyLoggedOutAsync("Static");

        await ClickAndWaitForPageAsync("Log in", "YourUsername");

        await VerifyLoggedInAsync("Static");
    }

    // The links load the page again, with the username parameter of the app's fake sign-in. The test waits for that page
    // to be ready.
    private async Task ClickAndWaitForPageAsync(string linkText, string username)
    {
        await Page.GetByRole(AriaRole.Link, new() { Name = linkText, Exact = true }).ClickAsync();
        await Page.WaitForURLAsync(url => HttpUtility.ParseQueryString(new Uri(url).Query)["username"] == username);
        await Page.WaitForBlazorReadyAsync();
    }

    private async Task VerifyPlatformAsync(string platform)
    {
        await Expect(Page.Locator("#is-interactive")).ToHaveTextAsync(platform != "Static" ? "True" : "False");
        await Expect(Page.Locator("#platform")).ToHaveTextAsync(platform);
    }

    private async Task VerifyLoggedOutAsync(string platform)
    {
        await VerifyPlatformAsync(platform);
        await Expect(Page.Locator("#identity-authenticated")).ToHaveTextAsync("False");
        await Expect(Page.Locator("#identity-name")).ToHaveTextAsync("");
        await Expect(Page.Locator("#test-claim")).ToHaveTextAsync("(none)");
        await Expect(Page.Locator("#is-in-test-role-1")).ToHaveTextAsync("False");
        await Expect(Page.Locator("#is-in-test-role-2")).ToHaveTextAsync("False");
    }

    private async Task VerifyLoggedInAsync(string platform)
    {
        await VerifyPlatformAsync(platform);
        await Expect(Page.Locator("#identity-authenticated")).ToHaveTextAsync("True");
        await Expect(Page.Locator("#identity-name")).ToHaveTextAsync("YourUsername");
        await Expect(Page.Locator("#test-claim")).ToHaveTextAsync("Test claim value");
        await Expect(Page.Locator("#is-in-test-role-1")).ToHaveTextAsync("True");
        await Expect(Page.Locator("#is-in-test-role-2")).ToHaveTextAsync("True");
    }
}
