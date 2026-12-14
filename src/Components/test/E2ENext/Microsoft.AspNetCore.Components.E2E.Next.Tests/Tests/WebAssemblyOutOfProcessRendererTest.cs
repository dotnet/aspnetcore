// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.WebApp;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The WebAssembly renderer's out-of-process mode, which sends serialized render batches to the browser, as the Server
// renderer does, instead of sharing memory with it. The Blazor Web App turns it on through the environment of the
// WebAssembly runtime (its browser options).
[TestClass]
[RequiresWebApp]
[RequiresWebAssembly]
[DependsOnConfiguration(ConfigurationDimensions.WebAssemblyHosting)]
[AppConfiguration(BrowserOptionsScenarios.WebAssemblyOutOfProcessRendererKey, "true")]
public partial class WebAssemblyOutOfProcessRendererTest : ScenarioTest
{
    [TestMethod]
    public async Task OutOfProcessRendererIsActiveAndComponentIsInteractive()
    {
        await NavigateToPageAsync();

        await Expect(Page.Locator("#out-of-process-renderer-active")).ToHaveTextAsync("true");
    }

    [TestMethod]
    public async Task OutOfProcessRendererHandlesClickEvents()
    {
        await NavigateToPageAsync();

        var button = Page.Locator("#increment-button");
        await button.ClickAsync();
        await button.ClickAsync();
        await button.ClickAsync();

        await Expect(Page.Locator("#counter-value")).ToHaveTextAsync("3");
    }

    [TestMethod]
    public async Task OutOfProcessRendererHandlesTextInputBinding()
    {
        await NavigateToPageAsync();

        await Page.Locator("#text-input").FillAsync("Hello OOP Renderer");

        await Expect(Page.Locator("#text-output")).ToHaveTextAsync("Hello OOP Renderer");
    }

    [TestMethod]
    public async Task OutOfProcessRendererHandlesJSInterop()
    {
        await NavigateToPageAsync();

        await Page.Locator("#jsinterop-button").ClickAsync();

        await Expect(Page.Locator("#jsinterop-result")).ToHaveTextAsync("Hello from JS");
    }

    [TestMethod]
    public async Task OutOfProcessRendererHandlesConditionalRendering()
    {
        await NavigateToPageAsync();
        var content = Page.Locator("#toggle-content");
        await Expect(content).ToBeVisibleAsync();

        await Page.Locator("#toggle-button").ClickAsync();
        await Expect(content).ToHaveCountAsync(0);

        await Page.Locator("#toggle-button").ClickAsync();
        await Expect(content).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task OutOfProcessRendererHandlesListRendering()
    {
        await NavigateToPageAsync();
        var items = Page.Locator("#item-list li");
        await Expect(items).ToHaveCountAsync(2);

        await Page.Locator("#add-item-button").ClickAsync();

        await Expect(items).ToHaveCountAsync(3);
    }

    private async Task NavigateToPageAsync()
    {
        await NavigateToScenarioAsync("rendering/out-of-process-renderer-interactivity");
        await Expect(Page.Locator("#execution-mode")).ToHaveTextAsync("webassembly");
    }
}
