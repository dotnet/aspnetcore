// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// A form whose model nests objects and a collection, validated through Microsoft.Extensions.Validation (AddValidation).
// The Selenium test ran it with Server interactivity; the scenario renders with the run's interactive render mode.
[TestClass]
[RequiresInteractivity]
public partial class AddValidationIntegrationTest : ScenarioTest
{
    private static readonly string[] ExpectedMessages =
    [
        "Order Name is required.",
        "Full Name is required.",
        "Email is required.",
        "Street is required.",
        "Zip Code is required.",
        "Product Name is required.",
    ];

    [TestMethod]
    public async Task FormWithNestedValidation_Works()
    {
        await NavigateToScenarioAsync("forms/add-validation-form");
        await Expect(Page.Locator("#is-interactive")).ToBeAttachedAsync();

        await Page.Locator("#submit-form").ClickAsync();
        await Expect(Page.Locator("#is-invalid")).ToBeAttachedAsync();

        // The validation summary's order isn't defined.
        var summary = Page.Locator(".validation-errors > .validation-message");
        await Expect(summary).ToHaveCountAsync(ExpectedMessages.Length);
        CollectionAssert.AreEquivalent(ExpectedMessages, (await summary.AllInnerTextsAsync()).ToArray());

        // The fields' messages, in the form's order. The shipping address has [SkipValidation]. Like the Selenium test, only
        // messages with text count: in a web view, components have no render mode, so ValidationMessage renders its static
        // markup, with a hidden empty placeholder for each field without errors.
        await Expect(Page.Locator(".mb-3 > .validation-message").Filter(new() { HasTextRegex = new Regex(".") })).ToHaveTextAsync(ExpectedMessages);
    }
}
