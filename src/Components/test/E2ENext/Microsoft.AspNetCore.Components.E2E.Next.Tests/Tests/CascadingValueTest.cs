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
public partial class CascadingValueTest : ScenarioTest
{
    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("cascading-values/cascading-value-supplier");
    }

    [TestMethod]
    public async Task CanUpdateValuesMatchedByType()
    {
        var currentCount = Page.Locator("#current-count");
        var incrementButton = Page.Locator("#increment-count");

        // We have the correct initial value
        await Expect(currentCount).ToHaveTextAsync("100");

        // Updates are propagated
        await ClickAsync(incrementButton);
        await Expect(currentCount).ToHaveTextAsync("101");
        await ClickAsync(incrementButton);
        await Expect(currentCount).ToHaveTextAsync("102");

        // Didn't re-render unrelated descendants
        await Expect(Page.Locator("#receive-by-interface-num-renders")).ToHaveTextAsync("1");
    }

    [TestMethod]
    public async Task CanUpdateValuesMatchedByName()
    {
        var currentFlag1Value = Page.Locator("#flag-1");
        var currentFlag2Value = Page.Locator("#flag-2");

        await Expect(currentFlag1Value).ToHaveTextAsync("False");
        await Expect(currentFlag2Value).ToHaveTextAsync("False");

        // Observe that the correct cascading parameter updates
        await ClickAsync(Page.Locator("#toggle-flag-1"));
        await Expect(currentFlag1Value).ToHaveTextAsync("True");
        await Expect(currentFlag2Value).ToHaveTextAsync("False");
        await ClickAsync(Page.Locator("#toggle-flag-2"));
        await Expect(currentFlag1Value).ToHaveTextAsync("True");
        await Expect(currentFlag2Value).ToHaveTextAsync("True");

        // Didn't re-render unrelated descendants
        await Expect(Page.Locator("#receive-by-interface-num-renders")).ToHaveTextAsync("1");
    }

    [TestMethod]
    public async Task CanUpdateFixedValuesMatchedByInterface()
    {
        var currentCount = Page.Locator("#current-count");
        var decrementButton = Page.Locator("#decrement-count");

        // We have the correct initial value
        await Expect(currentCount).ToHaveTextAsync("100");

        // Updates are propagated
        await ClickAsync(decrementButton);
        await Expect(currentCount).ToHaveTextAsync("99");
        await ClickAsync(decrementButton);
        await Expect(currentCount).ToHaveTextAsync("98");

        // Didn't re-render descendants
        await Expect(Page.Locator("#receive-by-interface-num-renders")).ToHaveTextAsync("1");
    }

    // Waits until the app has handled the click, including the renders that it causes, so that the render counts
    // that a test reads afterward are final.
    private Task ClickAsync(ILocator button) => Page.RunAndWaitForBlazorEventsAsync(() => button.ClickAsync());
}
