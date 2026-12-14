// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using BlazorE2E.Scenarios.RouterTest;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[TestClass]
[DependsOnConfiguration(ConfigurationDimensions.Interactivity | ConfigurationDimensions.Prerendering)]
public partial class PrerenderingTest : ScenarioTest
{
    // The Selenium suite prerendered a router that loads assemblies lazily, on a Blazor Server host. On the server, the
    // loader finds the assemblies that the app has already (LazyRouteAssemblies), and the router renders the page.
    [TestMethod]
    [RequiresCircuit]
    [RequiresPrerendering]
    [AppConfiguration(LazyRouteAssemblies.ConfigurationKey, "true")]
    public async Task IsCompatibleWithLazyLoadWebAssembly()
    {
        await NavigateToScenarioAsync("router-test/WithLazyAssembly");
        await ServerLog.WaitForEntryAsync("Loaded Newtonsoft.Json.wasm for router-test/WithLazyAssembly");

        await Page.Locator("#use-package-button").ClickAsync();
        await Expect(Page.Locator("#package-result")).ToHaveTextAsync("Deserialized type: Test");
    }
    [TestMethod]
    [RequiresServerSideRendering]
    [RequiresInteractivity]
    public async Task CanTransitionFromPrerenderedToInteractiveMode()
    {
        var connectedState = Page.Locator("#connected-state");

        // Prerendered output shows "not connected"
        await NavigateToScenarioAsync(
            "prerendered-transition",
            () => Expect(connectedState).ToHaveTextAsync("not connected"));

        // Once connected, output changes
        await Expect(connectedState).ToHaveTextAsync("connected");

        // ... and now the counter works
        await Page.Locator("#increment-count").ClickAsync();
        await Expect(Page.Locator("#count")).ToHaveTextAsync("1");
    }

    [TestMethod]
    [RequiresServerSideRendering]
    public async Task PrerenderingWaitsForAsyncDisposableComponents()
    {
        // The server finishes disposing components asynchronously before it returns the HTML
        await NavigateToScenarioAsync(
            "prerendered-async-disposal",
            () => Expect(Page.Locator("#disposal-message")).ToHaveTextAsync("After async disposal"));
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task CanUseJSInteropFromOnAfterRenderAsync()
    {
        var valueGetByInterop = Page.Locator("#val-get-by-interop");
        var valueSetByInterop = Page.Locator("#val-set-by-interop");

        // Prerendered output can't use JS interop
        await NavigateToScenarioAsync("prerendered-interop", async () =>
        {
            await Expect(valueGetByInterop).ToHaveTextAsync("No value yet");
            await Expect(valueSetByInterop).ToHaveValueAsync("");
        });

        // Once interactive, we can
        await Expect(valueGetByInterop).ToHaveTextAsync("Hello from interop call");
        await Expect(valueSetByInterop).ToHaveValueAsync("Hello from interop call");
    }

    [TestMethod]
    [RequiresServerSideRendering]
    [RequiresInteractivity]
    public async Task CanReadUrlHashOnlyOnceConnected()
    {
        var currentUri = Page.Locator("#current-uri");

        // The server doesn't receive the hash part of the URL, so you can't read it during prerendering
        await NavigateToScenarioAsync(
            "show-uri?my=query&another=value#some/hash?tokens",
            () => Expect(currentUri).ToHaveTextAsync(new Regex(@"/show-uri\?my=query&another=value$")));

        // Once connected, you do have access to the full URL
        await Expect(currentUri).ToHaveTextAsync(Page.Url);
    }
}
