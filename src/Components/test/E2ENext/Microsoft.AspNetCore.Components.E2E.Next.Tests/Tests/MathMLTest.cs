// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[UITest]
[RequiresInteractivity]
public partial class MathMLTest : ScenarioTest
{
    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("mathml");
    }

    [TestMethod]
    public async Task CanRenderMathMLWithCorrectNamespace()
    {
        var mathElement = Page.Locator("#mathml-with-callback");

        // Verify the math element has the correct MathML namespace
        await Expect(MathMLElements(mathElement, "mrow")).ToHaveCountAsync(1);

        // Verify child elements also have the correct namespace
        var mathMnElement = MathMLElements(mathElement, "mn");
        await Expect(mathMnElement).ToHaveTextAsync("10");

        // Click button to update and verify the value changes while maintaining correct namespace
        await Page.Locator("#increment-btn").ClickAsync();
        await Expect(mathMnElement).ToHaveTextAsync("11");
    }

    [TestMethod]
    public async Task CanRenderStaticMathMLWithCorrectNamespace()
    {
        var mathElement = Page.Locator("#mathml-static");

        // Verify msup elements have the correct namespace
        await Expect(MathMLElements(mathElement, "msup")).ToHaveCountAsync(3);
    }

    [TestMethod]
    public async Task CanRenderMathMLChildComponentWithCorrectNamespace()
    {
        var mathElement = Page.Locator("#mathml-with-child-component");

        // The child component should render mrow with correct namespace
        await Expect(MathMLElements(mathElement, "mrow")).ToHaveCountAsync(1);

        // Verify mi element from child component
        await Expect(MathMLElements(mathElement, "mi")).ToHaveTextAsync("z");
    }

    [TestMethod]
    public async Task CanRenderConditionalMathMLWithCorrectNamespace()
    {
        // Initially the conditional MathML should not be present
        var mathElement = Page.Locator("#mathml-conditional");
        await Expect(mathElement).ToHaveCountAsync(0);

        // Click toggle to show the conditional MathML
        await Page.Locator("#toggle-btn").ClickAsync();

        // Now the MathML should be present with correct namespace
        await Expect(MathMLElements(mathElement, "mrow")).ToHaveCountAsync(1);
    }

    [TestMethod]
    public async Task CanRenderComplexMathMLWithCorrectNamespace()
    {
        var mathElement = Page.Locator("#mathml-complex");

        // Verify mfrac element has the correct namespace
        await Expect(MathMLElements(mathElement, "mfrac")).ToHaveCountAsync(1);

        // Verify msqrt element has the correct namespace
        await Expect(MathMLElements(mathElement, "msqrt")).ToHaveCountAsync(1);
    }

    private static ILocator MathMLElements(ILocator container, string localName)
        => container.Locator($"xpath=.//*[local-name()='{localName}' and namespace-uri()='http://www.w3.org/1998/Math/MathML']");
}
