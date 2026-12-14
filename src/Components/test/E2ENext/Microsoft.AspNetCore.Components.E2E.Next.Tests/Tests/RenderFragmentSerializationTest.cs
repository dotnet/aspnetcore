// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// RenderFragment parameters that a static page passes to an interactive component cross the render mode boundary.
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
public partial class RenderFragmentSerializationTest : ScenarioTest
{
    [TestMethod]
    [DataRow("server")]
    [DataRow("wasm")]
    public async Task RenderFragmentCrossesBoundary_SimpleText(string mode)
    {
        await GoToTestAsync(1, mode);
        await Expect(Page.Locator("#simple-text")).ToHaveTextAsync("Hello from SSR");
        await Page.Locator("#increment-test1").ClickAsync();
        await Expect(Page.Locator("#count-test1")).ToHaveTextAsync("1");
    }

    [TestMethod]
    [DataRow("server")]
    [DataRow("wasm")]
    public async Task RenderFragmentCrossesBoundary_NestedElements(string mode)
    {
        await GoToTestAsync(2, mode);
        var nested = Page.Locator("#nested-elements");
        await Expect(nested.Locator("h2")).ToContainTextAsync("Title");
        await Expect(nested.Locator("li")).ToHaveTextAsync(new[] { "Item 1", "Item 2" });
    }

    [TestMethod]
    [DataRow("server")]
    [DataRow("wasm")]
    public async Task RenderFragmentCrossesBoundary_MixedContent(string mode)
    {
        await GoToTestAsync(3, mode);
        await Expect(Page.Locator("#mixed-content strong")).ToContainTextAsync("bold");
        await Expect(Page.Locator("#mixed-content em")).ToContainTextAsync("italic");
    }

    [TestMethod]
    [DataRow("server")]
    [DataRow("wasm")]
    public async Task RenderFragmentCrossesBoundary_WithAttributes(string mode)
    {
        await GoToTestAsync(4, mode);
        var element = Page.Locator("#with-attributes");
        await Expect(element).ToHaveTextAsync("Attributed content");
        await Expect(element).ToHaveAttributeAsync("class", "styled");
        await Expect(element).ToHaveAttributeAsync("data-value", "42");
    }

    [TestMethod]
    [DataRow("server")]
    [DataRow("wasm")]
    public async Task RenderFragmentCrossesBoundary_NestedRenderFragment(string mode)
    {
        await GoToTestAsync(5, mode);
        await Expect(Page.Locator("#nested-child")).ToHaveTextAsync("Nested RenderFragment content");
        await Page.Locator("#increment-test5").ClickAsync();
        await Expect(Page.Locator("#count-test5")).ToHaveTextAsync("1");
        await Page.Locator("#increment-test5-inner").ClickAsync();
        await Expect(Page.Locator("#count-test5-inner")).ToHaveTextAsync("1");
    }

    [TestMethod]
    [DataRow("server")]
    [DataRow("wasm")]
    public async Task RenderFragmentCrossesBoundary_ComponentWithTypedParameters(string mode)
    {
        await GoToTestAsync(6, mode);
        await Expect(Page.Locator("#int-value-typed")).ToHaveTextAsync("42");
        await Expect(Page.Locator("#double-value-typed")).ToHaveTextAsync("3.14");
        await Expect(Page.Locator("#bool-value-typed")).ToHaveTextAsync("True");
    }

    [TestMethod]
    [DataRow("server")]
    [DataRow("wasm")]
    public async Task RenderFragmentCrossesBoundary_KeyedElements(string mode)
    {
        await GoToTestAsync(7, mode);
        for (var i = 1; i <= 3; i++)
        {
            await Expect(Page.Locator($"#keyed-{i}")).ToHaveTextAsync($"Item {i}");
        }
    }

    // The component is interactive once the page is ready; it shows that it rendered interactively, with the fragment.
    private async Task GoToTestAsync(int test, string mode)
    {
        await NavigateToScenarioAsync($"mixed-render-modes/render-fragment-interactive?test={test}&mode={mode}");
        await Expect(Page.Locator($"#is-interactive-test{test}")).ToHaveTextAsync("True");
    }
}
