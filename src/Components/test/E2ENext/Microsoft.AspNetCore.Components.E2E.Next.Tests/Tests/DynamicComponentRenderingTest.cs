// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[UITest]
[RequiresInteractivity]
public partial class DynamicComponentRenderingTest : ScenarioTest
{
    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("dynamic-components/dynamic-component-rendering");
    }

    private ILocator TestCasePicker => Page.Locator("#dynamic-component-case-picker");

    private ILocator DynamicChild => Page.Locator("#dynamic-child");

    [TestMethod]
    public async Task CanRenderComponentDynamically()
    {
        var hostRenderCountDisplay = Page.Locator("#outer-rendercount");
        await Expect(hostRenderCountDisplay).ToHaveTextAsync("1");

        await SelectCaseAsync("Counter");
        await Expect(hostRenderCountDisplay).ToHaveTextAsync("2");

        // Basic rendering of a dynamic child works
        var currentCountDisplay = DynamicChild.Locator("p").First;
        await Expect(currentCountDisplay).ToHaveTextAsync("Current count: 0");

        // The dynamic child can process events and re-render as normal
        var incrementButton = DynamicChild.Locator("button");
        await Page.RunAndWaitForBlazorEventsAsync(() => incrementButton.ClickAsync());
        await Expect(currentCountDisplay).ToHaveTextAsync("Current count: 1");

        // Re-rendering the child doesn't re-render the host
        await Expect(hostRenderCountDisplay).ToHaveTextAsync("2");

        // Re-rendering the host doesn't lose state in the child (e.g., by recreating it)
        await Page.Locator("#re-render-host").ClickAsync();
        await Expect(hostRenderCountDisplay).ToHaveTextAsync("3");
        await Expect(currentCountDisplay).ToHaveTextAsync("Current count: 1");
        await incrementButton.ClickAsync();
        await Expect(currentCountDisplay).ToHaveTextAsync("Current count: 2");
    }

    [TestMethod]
    public async Task CanPassParameters()
    {
        await SelectCaseAsync("Component with parameters");

        // Regular parameters work
        await Expect(DynamicChild.Locator(".Param1 li")).ToHaveTextAsync("Hello 123");

        // Derived parameters work
        await Expect(DynamicChild.Locator(".Param2")).ToHaveTextAsync("Goodbye Derived");

        // Catch-all parameters work
        await Expect(DynamicChild.Locator(".Param3 li")).ToHaveTextAsync("unmatchedParam This is the unmatched param value");
    }

    [TestMethod]
    public async Task CanChangeDynamicallyRenderedComponent()
    {
        await SelectCaseAsync("Component with parameters");
        await Expect(DynamicChild.Locator("h3")).ToHaveTextAsync("Component With Parameters");

        await SelectCaseAsync("Counter");
        await Expect(DynamicChild.Locator("h1")).ToHaveTextAsync("Counter");
    }

    private Task SelectCaseAsync(string label)
        => TestCasePicker.SelectOptionAsync(new SelectOptionValue { Label = label });
}
