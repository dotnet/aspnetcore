// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Blazor WebAssembly apps that BlazorE2E.ClassicHost hosts with UseBlazorFrameworkFiles and MapFallbackToFile: one at the
// root, another one at /app, and the one at the root again in a branch of the pipeline (Map) for /subdir. The Selenium
// tests of HostedInAspNetTest, HostedInAlternativeBasePathTest, MultipleHostedAppTest, and ClientSideHostingTest, whose
// app mapped the apps by configuration. The tests don't depend on the run's configuration, so they run once.
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
public partial class HostedWebAssemblyTest : PageTest<BlazorE2E.ClassicHost.Program>
{
    [TestMethod]
    public async Task ServesTheAppAtTheRoot()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/");

        await Expect(Page).ToHaveTitleAsync("Hosted WebAssembly app");
        await Expect(Page.Locator("#hosted-app")).ToHaveTextAsync("Hello from the app at the root");
    }

    [TestMethod]
    public async Task ServesStaticFilesFromTheAppsWebRoot()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/");

        Assert.IsTrue(await Page.EvaluateAsync<bool>("() => window.customJsWasLoaded === true"));
    }

    [TestMethod]
    public async Task ServesAnotherAppAtItsPathBase()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("app/");

        await Expect(Page).ToHaveTitleAsync("App loaded on custom path");
        await Expect(Page.Locator("#path-base-app")).ToHaveTextAsync("Hello from the app at /app");
        await Expect(Page.Locator("#path-base-image")).ToHaveJSPropertyAsync("complete", true);
        Assert.IsTrue(await Page.Locator("#path-base-image").EvaluateAsync<bool>("image => image.naturalWidth > 0"));
    }

    // MapFallbackToFile with a file, and with a route pattern and a file, in branches of the branch for /subdir.
    [TestMethod]
    [DataRow("subdir/filepath")]
    [DataRow("subdir/pattern/test/page")]
    public async Task ServesTheAppInABranchOfThePipeline(string path)
    {
        await Page.GotoAndWaitForBlazorReadyAsync(path);

        await Expect(Page).ToHaveTitleAsync("Hosted WebAssembly app in a branch");
        await Expect(Page.Locator("#hosted-app")).ToHaveTextAsync("Hello from the app at the root");
    }
}
