// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Fingerprinted static assets of the Blazor Web App: the resource collection and the import map.
[TestClass]
public partial class ResourceCollectionTest : ScenarioTest
{
    [TestMethod]
    [RequiresStaticRendering]
    public Task StaticRendering_CanUseFingerprintedResources()
        => AssertFingerprintedResourcesAsync("resource-collection", "Static");

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [DataRow("Server")]
    [DataRow("WebAssembly")]
    public Task StaticRendering_CanUseFingerprintedResources_InteractiveModes(string renderMode)
        => AssertFingerprintedResourcesAsync($"resource-collection?render-mode={renderMode}", renderMode);

    // Blazor imports the libraries' JavaScript initializers before it starts, so the page has loaded the fingerprinted
    // auto-pause initializer once its Server component is interactive.
    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    public async Task StaticRendering_ImportsFingerprintedAutoPauseInitializer()
    {
        await NavigateToScenarioAsync("resource-collection?render-mode=Server");
        await Expect(Page.Locator("#platform-name")).ToHaveTextAsync("Server");

        Assert.IsTrue(await Page.EvaluateAsync<bool>("""
            () => performance.getEntriesByType('resource').some(resource =>
                /\/Microsoft\.AspNetCore\.Components\.Server\.AutoPause\.[a-z0-9]{10}\.lib\.module\.js$/.test(resource.name))
            """));
    }

    private async Task AssertFingerprintedResourcesAsync(string url, string renderer)
    {
        await NavigateToScenarioAsync(url);
        await Expect(Page.Locator("#platform-name")).ToHaveTextAsync(renderer);
        await Expect(Page.Locator("#app-styles")).ToHaveTextAsync(AppStylesRegex());

        await Page.Locator("#import-module").ClickAsync();

        await Expect(Page.Locator("#js-module")).ToHaveTextAsync(JsModuleRegex());
    }

    [GeneratedRegex(@"BlazorE2E\.WebApp\.[a-zA-Z0-9]{10}\.styles\.css")]
    private static partial Regex AppStylesRegex();

    [GeneratedRegex(@"/Index\.[a-zA-Z0-9]{10}\.mjs$")]
    private static partial Regex JsModuleRegex();
}
