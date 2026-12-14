// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Outside Development, the Web App renders its error page for an unhandled exception, like the Blazor Web App template.
// The framework renders the error page without interactivity, so the Server component in its layout stays static.
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
[AppEnvironment("Production")]
public partial class ErrorHandlingTest : ScenarioTest
{
    private const string PageError = "This page throws on purpose.";

    [TestMethod]
    public async Task RendersExceptionFromComponent()
    {
        var response = await Page.GotoAsync("error-handling/throws");
        Assert.AreEqual(500, response?.Status);
        await ServerLog.WaitForErrorAsync(PageError);
        await BrowserConsole.WaitForErrorAsync("the server responded with a status of 500");

        // The page is ready once Blazor has started and every interactive component in it has rendered, so an
        // interactive component that Blazor would activate has done so by now. The Selenium test waited 3 seconds.
        await Page.WaitForBlazorReadyAsync();

        await Expect(Page).ToHaveTitleAsync("Error");
        await Expect(Page.Locator(".text-danger")).ToHaveTextAsync(["Error.", "An error occurred while processing your request."]);
        await Expect(Page.Locator("#is-interactive-server")).ToHaveTextAsync("False");
    }
}
