// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// A Razor page of BlazorE2E.ClassicHost that prerenders WebAssembly components with the component tag helper, among
// them a HeadOutlet in the page's head. The test chooses its own render mode, so it runs once.
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
[StartBlazorManually]
public partial class WebAssemblyPrerenderedTest : PageTest<BlazorE2E.ClassicHost.Program>
{
    [TestMethod]
    public async Task CanPrerenderAndAddHeadOutletRootComponent()
    {
        await Page.GotoAsync("webassembly-prerendered");
        await Expect(Page).ToHaveTitleAsync("Current count: 0");

        await Page.StartBlazorAsync();
        await Page.WaitForBlazorReadyAsync();

        // The interactive HeadOutlet renders the title that the counter sets.
        await Page.Locator("#increment-count").ClickAsync();
        await Expect(Page).ToHaveTitleAsync("Current count: 1");
    }
}
