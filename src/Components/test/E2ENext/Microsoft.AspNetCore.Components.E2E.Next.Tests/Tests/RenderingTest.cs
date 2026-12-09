// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Rendering of statically rendered pages, and of components with their own render modes on them.
[UITest]
public partial class RenderingTest : ScenarioTest
{
    [TestMethod]
    [RequiresMixedRenderModes]
    public async Task CanRenderLargeComponentsWithServerRenderMode()
    {
        await NavigateToScenarioAsync("rendering/large-html");

        var result = new string('*', 50000);
        foreach (var (id, renderer) in new[] { ("webassembly-prerender", "WebAssembly"), ("server-no-prerender", "Server"), ("server-prerender", "Server") })
        {
            await Expect(Page.Locator($"#{id}")).ToHaveTextAsync(result);

            // The interactive renderer rendered it, not only the server's prerendering.
            await Expect(Page.Locator($"#{id}-renderer")).ToHaveTextAsync(renderer);
        }
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task CanUseHttpContextRequestAndResponse()
    {
        await NavigateToScenarioAsync("rendering/httpcontext");
        await Expect(Page.Locator("#request-method")).ToHaveTextAsync("GET");
        await Expect(Page.Locator("#request-path")).ToHaveTextAsync("/rendering/httpcontext");

        var response = await Page.APIRequest.GetAsync("rendering/httpcontext");
        Assert.AreEqual(201, response.Status);
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task RendersEndStateOfComponentsOnSSRPage()
    {
        // The server waits for the asynchronous components before it returns the HTML.
        await NavigateToScenarioAsync(
            "rendering/ssr-page-that-delays-loading",
            () => Expect(Page.Locator("#child")).ToHaveTextAsync("loaded child"));
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task PostRequestRendersEndStateOfComponentsOnSSRPage()
    {
        await NavigateToScenarioAsync("rendering/post-form-with-component-that-delays-loading");

        await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator("#submit-button").ClickAsync());

        await Expect(Page.Locator("#child")).ToHaveTextAsync("loaded child");
    }
}
