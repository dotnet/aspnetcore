// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[UITest]
[RequiresStaticRendering]
public partial class NoInteractivityTest : ScenarioTest
{
    // A form post's handler navigates, and the server answers with a redirection.
    [TestMethod]
    [DataRow(false, true)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    [AppContextSwitch(FrameworkSwitches.DisableThrowNavigationException, FromParameter = nameof(disableThrowNavigationException))]
    public async Task NavigatesWithoutInteractivityByRequestRedirection(bool disableThrowNavigationException, bool isStreaming)
    {
        await NavigateToScenarioAsync(isStreaming ? "routing/ssr-streaming-navigate-to" : "routing/ssr-navigate-to");
        await Expect(Page.Locator("#test-info")).ToHaveTextAsync("Click submit to navigate to home");

        await Page.Locator("#redirectButton").ClickAsync();
        await Expect(Page.Locator("#test-info")).ToHaveTextAsync("Routing test cases");
    }
}
