// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[UITest]
[RequiresInteractivity]
public partial class SvgTest : ScenarioTest
{
    private const string SvgCircles = "xpath=.//*[local-name()='circle' and namespace-uri()='http://www.w3.org/2000/svg']";

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("svg");
    }

    [TestMethod]
    public async Task CanRenderSvgWithCorrectNamespace()
    {
        var svgCircleElement = Page.Locator("#svg-with-callback").Locator(SvgCircles);
        await Expect(svgCircleElement).ToHaveAttributeAsync("r", "10");

        await Page.Locator("button").ClickAsync();
        await Expect(svgCircleElement).ToHaveAttributeAsync("r", "20");
    }

    [TestMethod]
    public async Task CanRenderSvgWithAttributeRemoval()
    {
        var svgCircleElement = Page.Locator("#svg-with-callback").Locator(SvgCircles);
        await Expect(svgCircleElement).ToHaveAttributeAsync("style", "stroke: red;");

        await Page.Locator("button").ClickAsync();
        await Expect(svgCircleElement).Not.ToHaveAttributeAsync("style", new Regex(".*"));
    }

    [TestMethod]
    public async Task CanRenderSvgChildComponentWithCorrectNamespace()
    {
        await Expect(Page.Locator("#svg-with-child-component").Locator(SvgCircles)).ToHaveCountAsync(1);
    }

    [TestMethod]
    public async Task CanRenderVariablesInForeignObject()
    {
        await Expect(Page.Locator("#svg-with-foreign-object strong")).ToHaveTextAsync(["thestringfoo", "thestringbar"]);
    }

    [TestMethod]
    public async Task CanRenderSvgWithLink()
    {
        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(
            () => Page.Locator("#svg-with-link #navlink-in-svg").ClickAsync());

        // Should have navigated away from current page
        Assert.AreNotEqual(BlazorNavigationKind.FullPageLoad, navigation.Kind);
        StringAssert.EndsWith(Page.Url, "/rendering/counter");
        await Expect(Page.Locator("h1")).ToHaveTextAsync("Counter");
    }

    [TestMethod]
    public async Task CanRenderSvgWithTwoWayBinding()
    {
        var valueElement = Page.Locator("#svg-with-two-way-binding-value");
        await Expect(valueElement).ToHaveTextAsync("10");

        var svgInputElement = Page.Locator("#svg-with-two-way-binding input");

        // An empty input sets the bound value to 0, and the render writes it back to the input. Typing before that
        // render arrives would lose the typed characters when the page runs on the server, so each key waits until the
        // app has handled it.
        await Page.RunAndWaitForBlazorEventsAsync(() => svgInputElement.PressAsync("Backspace"));
        await Page.RunAndWaitForBlazorEventsAsync(() => svgInputElement.PressAsync("Backspace"));
        await Expect(valueElement).ToHaveTextAsync("0");

        await svgInputElement.PressSequentiallyAsync("15");
        await Expect(valueElement).ToHaveTextAsync("15");
    }

    [TestMethod]
    public async Task CanRenderSvgRenderFragment()
    {
        await Expect(Page.Locator("#svg-with-render-fragment foreignObject")).ToContainTextAsync("Hello");
    }

    [TestMethod]
    public async Task CanRenderSvgWithScopedCSS()
    {
        await Expect(Page.Locator("#svg-with-css-scope circle")).ToHaveCSSAsync("fill", "rgb(0, 128, 0)");
    }
}
