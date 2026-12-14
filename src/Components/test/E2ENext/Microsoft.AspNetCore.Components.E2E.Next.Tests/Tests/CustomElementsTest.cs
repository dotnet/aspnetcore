// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using BlazorE2E.Scenarios;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[TestClass]
[RequiresInteractivity]
// With Auto, the Blazor Web App registers the custom elements on the server only when a test asks for it.
[AppConfiguration(ScenarioJSComponentConfigurationExtensions.RegisterOnServerConfigurationKey, "true")]
// The parameter values that the custom elements render are formatted with the app's culture.
[ScenarioCulture("en-US")]
[DependsOnConfiguration(ConfigurationDimensions.Interactivity | ConfigurationDimensions.Prerendering)]
public partial class CustomElementsTest : ScenarioTest
{
    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await NavigateToScenarioAsync("custom-elements");
    }

    [TestMethod]
    public async Task CanAddAndRemoveCustomElements()
    {
        // Custom elements can be added.
        await Page.Locator("#add-custom-element").ClickAsync();
        await Expect(Page.Locator("#custom-element-0")).ToHaveCountAsync(1);

        await Page.Locator("#add-custom-element").ClickAsync();
        await Expect(Page.Locator("#custom-element-1")).ToHaveCountAsync(1);

        // Custom elements are correctly removed.
        await Page.Locator("#remove-custom-element").ClickAsync();
        await Expect(Page.Locator("#custom-element-1")).ToHaveCountAsync(0);

        await Page.Locator("#remove-custom-element").ClickAsync();
        await Expect(Page.Locator("#custom-element-0")).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task CanUpdateSimpleParameters()
    {
        await Page.Locator("#add-custom-element").ClickAsync();
        await Expect(Page.Locator("#custom-element-0")).ToHaveCountAsync(1);

        // Initial parameter values are correct.
        await ValidateSimpleParameterValuesAsync(id: 0, clickCount: 0);

        await Page.Locator("#increment-0").ClickAsync();

        // Parameter values have been updated.
        await ValidateSimpleParameterValuesAsync(id: 0, clickCount: 1);

        async Task ValidateSimpleParameterValuesAsync(int id, int clickCount)
        {
            // Nullable parameters will be "null" every other click.
            var doNullableParamsHaveValues = clickCount % 2 == 0;

            var customElement = Page.Locator($"#custom-element-{id}");

            var expectedStringValue = $"Custom element {id} (Clicked {clickCount} times)";
            await Expect(customElement.Locator(".string-param")).ToHaveTextAsync(expectedStringValue);

            var expectedBoolValue = clickCount % 2 == 0 ? bool.TrueString : bool.FalseString;
            await Expect(customElement.Locator(".bool-param")).ToHaveTextAsync(expectedBoolValue);

            var expectedNullableBoolValue = doNullableParamsHaveValues ? expectedBoolValue : "null";
            await Expect(customElement.Locator(".nullable-bool-param")).ToHaveTextAsync(expectedNullableBoolValue);

            var expectedIntegerValue = clickCount.ToString(CultureInfo.InvariantCulture);
            await Expect(customElement.Locator(".int-param")).ToHaveTextAsync(expectedIntegerValue);
            await Expect(customElement.Locator(".long-param")).ToHaveTextAsync(expectedIntegerValue);

            var expectedNullableIntegerValue = doNullableParamsHaveValues ? expectedIntegerValue : "null";
            await Expect(customElement.Locator(".nullable-int-param")).ToHaveTextAsync(expectedNullableIntegerValue);
            await Expect(customElement.Locator(".nullable-long-param")).ToHaveTextAsync(expectedNullableIntegerValue);

            var expectedFloatValue = expectedIntegerValue + ".5";
            await Expect(customElement.Locator(".float-param")).ToHaveTextAsync(expectedFloatValue);
            await Expect(customElement.Locator(".double-param")).ToHaveTextAsync(expectedFloatValue);
            await Expect(customElement.Locator(".decimal-param")).ToHaveTextAsync(expectedFloatValue);

            var expectedNullableFloatValue = doNullableParamsHaveValues ? expectedFloatValue : "null";
            await Expect(customElement.Locator(".nullable-float-param")).ToHaveTextAsync(expectedNullableFloatValue);
            await Expect(customElement.Locator(".nullable-double-param")).ToHaveTextAsync(expectedNullableFloatValue);
            await Expect(customElement.Locator(".nullable-decimal-param")).ToHaveTextAsync(expectedNullableFloatValue);
        }
    }

    [TestMethod]
    public async Task CanUpdateComplexParameters()
    {
        await Page.Locator("#add-custom-element").ClickAsync();
        await Expect(Page.Locator("#custom-element-0")).ToHaveCountAsync(1);

        var incrementButton = Page.Locator("#increment-0");
        await incrementButton.ClickAsync();
        await incrementButton.ClickAsync();

        await Page.Locator("#update-complex-parameters-0").ClickAsync();

        // The complex object parameter was updated.
        var customElement = Page.Locator("#custom-element-0");
        var expectedComplexObjectValue = @"{ Property = ""Clicked 2 times"" }";
        await Expect(customElement.Locator(".complex-type-param")).ToHaveTextAsync(expectedComplexObjectValue);

        await customElement.Locator(".invoke-callback").ClickAsync();

        // The callback parameter was invoked.
        var expectedMessage = "Callback with count = 2";
        await Expect(Page.Locator("#message")).ToHaveTextAsync(expectedMessage);
    }
}
