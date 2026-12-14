// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Antiforgery tokens in forms that interactive components render, on statically rendered pages. The last two tests were
// in the Selenium FormWithParentBindingContextTest, whose other tests run without interactivity.
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
public partial class AntiforgeryTests : ScenarioTest
{
    // The interactive component renders a form after an enhanced navigation. The browser posts it, and the component's
    // prerendering on the server handles the post and redirects to the page with the posted name.
    [TestMethod]
    [DataRow("server")]
    [DataRow("webassembly")]
    public async Task CanUseAntiforgeryAfterInitialRender(string target)
    {
        await Page.GotoAsync($"{target}-antiforgery-form");
        await Expect(Page.Locator("#interactive")).ToBeAttachedAsync();

        await Page.Locator("#render-form").ClickAsync();

        // The submit button exists only in the form that the interactive component renders.
        await Expect(Page.Locator("#submit")).ToBeVisibleAsync();
        await Page.Locator("#name").FillAsync("Test");
        await Page.Locator("#submit").ClickAsync();

        await Expect(Page.Locator("#result")).ToHaveTextAsync("Test");
    }

    // A WebAssembly component posts with HttpClient and sends the token in a header. Its send button exists only in
    // WebAssembly.
    [TestMethod]
    public async Task CanUseAntiforgeryTokenInWasm()
    {
        await Page.GotoAsync("forms/antiforgery-wasm");

        await Page.Locator("#send").ClickAsync();

        await Expect(Page.Locator("#pass")).ToHaveTextAsync("Posting the value succeeded.");
    }

    // An interactive Server page's form posts the token to an endpoint that requires it. Its send button exists only once
    // the page is interactive.
    [TestMethod]
    public async Task CanUseAntiforgeryTokenWithServerInteractivity()
    {
        await Page.GotoAsync("forms/antiforgery-server-interactive");
        await Expect(Page.Locator("#send")).ToBeVisibleAsync();

        await Page.Locator("#value").FillAsync("stranger");
        await Page.Locator("#send").ClickAsync();

        await Expect(Page.Locator("#pass")).ToHaveTextAsync("Hello stranger!");
    }
}
