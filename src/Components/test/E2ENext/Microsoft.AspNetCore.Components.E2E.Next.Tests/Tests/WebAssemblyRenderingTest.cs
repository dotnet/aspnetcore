// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The legacy tests were added for how the WebAssembly renderer reads bool attributes from its render batches
// (https://github.com/dotnet/aspnetcore/pull/65029). Each renderer encodes render batches its own way, so they run in
// every interactive configuration. CanUseAddMultipleAttributes_BoolAndStringValues was the same as
// ComponentRenderingTest.CanUseAddMultipleAttributes, which covers it.
[UITest]
[RequiresInteractivity]
public partial class WebAssemblyRenderingTest : ScenarioTest
{
    // Matches any value, so that assertions about it check whether an attribute is present.
    private static readonly Regex AnyValue = new(".*");

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("rendering/duplicate-attributes");
    }

    [TestMethod]
    public async Task CanToggleBoolAttributeViaSplattedDictionary()
    {
        var toggleButton = Page.Locator("#bool-toggle-button");
        var stateLabel = Page.Locator("#bool-toggle-state");
        var target = Page.Locator("#bool-toggle-target");

        // Initial state: isBoolEnabled=true, so data-enabled is present, hidden is absent
        await Expect(stateLabel).ToHaveTextAsync("True");
        await Expect(target).ToHaveAttributeAsync("data-enabled", AnyValue);
        await Expect(target).Not.ToHaveAttributeAsync("hidden", AnyValue);

        // Toggle to false: data-enabled removed, hidden added
        await toggleButton.ClickAsync();
        await Expect(stateLabel).ToHaveTextAsync("False");
        await Expect(target).Not.ToHaveAttributeAsync("data-enabled", AnyValue);
        await Expect(target).ToHaveAttributeAsync("hidden", AnyValue);

        // Toggle back to true: data-enabled present again, hidden removed
        await toggleButton.ClickAsync();
        await Expect(stateLabel).ToHaveTextAsync("True");
        await Expect(target).ToHaveAttributeAsync("data-enabled", AnyValue);
        await Expect(target).Not.ToHaveAttributeAsync("hidden", AnyValue);
    }

    [TestMethod]
    public async Task CanBindSelectWithBoolAttributes()
    {
        var select = Page.Locator("#select-with-bool-attrs");
        var boundValue = Page.Locator("#select-with-bool-attrs-value");
        var toggleDisabledButton = Page.Locator("#select-toggle-disabled");
        var disabledState = Page.Locator("#select-disabled-state");

        // Initial state: select is enabled, value is "Second"
        await Expect(select.Locator("option:checked")).ToHaveTextAsync("Second choice");
        await Expect(boundValue).ToHaveTextAsync("Second");
        await Expect(disabledState).ToHaveTextAsync("False");
        await Expect(select).Not.ToHaveAttributeAsync("disabled", AnyValue);
        await Expect(select).ToHaveAttributeAsync("data-custom", "custom-value");

        // Change selection while enabled
        await select.SelectOptionAsync(new SelectOptionValue { Label = "Third choice" });
        await Expect(boundValue).ToHaveTextAsync("Third");

        // Disable the select via bool attribute toggle
        await toggleDisabledButton.ClickAsync();
        await Expect(disabledState).ToHaveTextAsync("True");
        await Expect(select).ToHaveAttributeAsync("disabled", AnyValue);

        // Re-enable the select
        await toggleDisabledButton.ClickAsync();
        await Expect(disabledState).ToHaveTextAsync("False");
        await Expect(select).Not.ToHaveAttributeAsync("disabled", AnyValue);

        // Verify select still works after re-enabling
        await select.SelectOptionAsync(new SelectOptionValue { Label = "First choice" });
        await Expect(boundValue).ToHaveTextAsync("First");
    }

    [TestMethod]
    public async Task CanToggleMixedBoolAndStringAttributes()
    {
        var input = Page.Locator("#mixed-attrs-input");
        var toggleButton = Page.Locator("#mixed-attrs-toggle");
        var stateLabel = Page.Locator("#mixed-attrs-state");

        // Initial state: readonly=false (absent), data-active=true (present), placeholder is string
        await Expect(stateLabel).ToHaveTextAsync("False");
        await Expect(input).Not.ToHaveAttributeAsync("readonly", AnyValue);
        await Expect(input).ToHaveAttributeAsync("data-active", AnyValue);
        await Expect(input).ToHaveAttributeAsync("placeholder", "type here");

        // Toggle: readonly=true (present), data-active=false (absent), placeholder unchanged
        await toggleButton.ClickAsync();
        await Expect(stateLabel).ToHaveTextAsync("True");
        await Expect(input).ToHaveAttributeAsync("readonly", AnyValue);
        await Expect(input).Not.ToHaveAttributeAsync("data-active", AnyValue);
        await Expect(input).ToHaveAttributeAsync("placeholder", "type here");

        // Toggle back: readonly removed, data-active restored
        await toggleButton.ClickAsync();
        await Expect(stateLabel).ToHaveTextAsync("False");
        await Expect(input).Not.ToHaveAttributeAsync("readonly", AnyValue);
        await Expect(input).ToHaveAttributeAsync("data-active", AnyValue);
        await Expect(input).ToHaveAttributeAsync("placeholder", "type here");
    }
}
