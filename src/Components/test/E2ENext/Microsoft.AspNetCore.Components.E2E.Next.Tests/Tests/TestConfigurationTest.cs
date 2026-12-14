// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Verifies that the app really runs in the run's configuration, so that a misconfigured run can't pass silently.
[TestClass]
[DependsOnConfiguration(ConfigurationDimensions.All)]
public partial class TestConfigurationTest : ScenarioTest
{
    [TestMethod]
    public async Task AppRunsWithConfiguredHostAndRenderer()
    {
        await NavigateToScenarioAsync("/");

        await Expect(Page.Locator("h1")).ToHaveTextAsync("Components E2E scenarios");
        await Expect(Page.Locator("#e2e-renderer"))
            .ToHaveAttributeAsync("data-renderer", TestRoot.Configuration.PageRendererName);

        // Each hosting model boots with its own script.
        var blazorScript = TestRoot.Configuration.HostingModel switch
        {
            HostingModel.StandaloneWebAssembly => "blazor.webassembly",
            HostingModel.WebView => "blazor.webview",
            _ => "blazor.web",
        };
        await Expect(Page.Locator($"script[src*='_framework/{blazorScript}.']")).ToHaveCountAsync(1);
    }

    [TestMethod]
    public async Task AppRendersOnServerOnlyWhenConfigured()
    {
        await using var blazorScript = await GoToWithBlazorScriptHeldAsync("/");

        // Before Blazor starts, only static server-side rendering or prerendering can have rendered the page.
        await Expect(Page.Locator("#e2e-renderer")).ToHaveCountAsync(TestRoot.Configuration.RendersOnServer ? 1 : 0);
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task AppUsesConfiguredInteractivityLocation()
    {
        await NavigateToScenarioAsync("/");

        await Expect(Page.Locator("#e2e-layout-renderer"))
            .ToHaveAttributeAsync("data-renderer", TestRoot.Configuration.LayoutRendererName);
    }
}
