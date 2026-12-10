// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Migrated from FormsTest and its subclass ServerFormsTest. The test configurations cover both renderers and the others.
//
// Text fields commit their value on change: the tests replace the field's value and take the focus away from it
// (ChangeValueAsync), where the Selenium tests typed text and a tab after the field's text, so the tests enter the whole
// value that the field had then. Selects get their whole selection at once (SelectOptionAsync), where Selenium clicked
// the options one by one.
[UITest]
[RequiresInteractivity]
public partial class FormsTest : ScenarioTest
{
    private const string SimpleValidationUrl = "forms/simple-validation";
    private const string TypicalValidationUrl = "forms/typical-validation";
    private const string InputsWithMutatingSettersUrl = "forms/inputs-with-mutating-setters";
    private const string SelectVariantsUrl = "forms/select-variants";

    private static readonly Regex AnyValue = new(".*");

    [TestMethod]
    public async Task EditFormWorksWithDataAnnotationsValidator()
    {
        await NavigateToScenarioAsync(SimpleValidationUrl);
        var userNameInput = Page.Locator(".user-name input");
        var acceptsTermsInput = Page.Locator(".accepts-terms input");
        var submitButton = Page.Locator("button[type=submit]");
        var messages = VisibleMessages(Page.Locator(".validation-message"));
        var lastCallback = Page.Locator("#last-callback");

        // The form emits unmatched attributes
        await Expect(Page.Locator("form")).ToHaveAttributeAsync("autocomplete", "off");

        // Editing a field doesn't trigger validation on its own
        await Page.RunAndWaitForBlazorEventsAsync(async () =>
        {
            await userNameInput.ChangeValueAsync("Bert");
            await acceptsTermsInput.ClickAsync(); // Accept terms
            await acceptsTermsInput.ClickAsync(); // Un-accept terms
        });
        await Expect(messages).ToHaveCountAsync(0);
        await Expect(lastCallback).ToHaveCountAsync(0);

        // Submitting the form does validate
        await submitButton.ClickAsync();
        await Expect(messages).ToHaveTextAsync(["You must accept the terms"]);
        await Expect(lastCallback).ToHaveTextAsync("OnInvalidSubmit");

        // Can make another field invalid. The form lists the fields in the order they first got a message.
        await userNameInput.ChangeValueAsync("");
        await submitButton.ClickAsync();
        await Expect(messages).ToHaveTextAsync(["You must accept the terms", "Please choose a username"]);
        await Expect(lastCallback).ToHaveTextAsync("OnInvalidSubmit");

        // Can make valid
        await userNameInput.ChangeValueAsync("Bert");
        await acceptsTermsInput.ClickAsync();
        await submitButton.ClickAsync();
        await Expect(lastCallback).ToHaveTextAsync("OnValidSubmit");
        await Expect(messages).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task EditFormWorksWithDataAnnotationsValidatorAndDI()
    {
        await NavigateToScenarioAsync("forms/validation-component-di");
        var userNameInput = Page.Locator(".the-quiz input");
        var submitButton = Page.Locator("button[type=submit]");
        var messages = VisibleMessages(Page.Locator(".validation-message"));

        await userNameInput.ChangeValueAsync("Bacon");
        await submitButton.ClickAsync();

        // We can only have this error message when DI is working
        await Expect(messages).ToHaveTextAsync(["You should not put that in a salad!"]);

        await userNameInput.ChangeValueAsync("Watermelon");
        await submitButton.ClickAsync();
        await Expect(messages).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task InputTextInteractsWithEditContext()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var nameInput = Page.Locator(".name input");
        var messages = VisibleMessages(Page.Locator(".validation-message"));

        // Shows that the default class name for ValidationSummary is validation-errors
        var summaryMessage = Page.Locator(".all-errors .validation-errors > .validation-message")
            .GetByText("That name is too long", new() { Exact = true });

        // InputText emits unmatched attributes
        await Expect(nameInput).ToHaveAttributeAsync("placeholder", "Enter your name");

        // Validates on edit
        await Expect(nameInput).ToHaveAttributeAsync("class", "valid");
        await nameInput.ChangeValueAsync("Bert");
        await Expect(nameInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(nameInput).Not.ToHaveAttributeAsync("aria-invalid", AnyValue);

        // Can become invalid
        await nameInput.ChangeValueAsync("Bert01234567890123456789");
        await Expect(nameInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(nameInput).ToHaveAttributeAsync("aria-invalid", "true");
        await Expect(messages).ToHaveTextAsync(["That name is too long"]);
        await Expect(summaryMessage).ToHaveCountAsync(1);

        // Can become valid
        await nameInput.ChangeValueAsync("Bert");
        await Expect(nameInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(nameInput).Not.ToHaveAttributeAsync("aria-invalid", AnyValue);
        await Expect(messages).ToHaveCountAsync(0);
        await Expect(summaryMessage).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task InputNumberInteractsWithEditContext_NonNullableInt()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var ageInput = Page.Locator(".age input");
        var messages = VisibleMessages(Page.Locator(".validation-message"));

        // InputNumber emits unmatched attributes
        await Expect(ageInput).ToHaveAttributeAsync("placeholder", "Enter your age");

        // Validates on edit
        await Expect(ageInput).ToHaveAttributeAsync("class", "valid");
        await ageInput.ChangeValueAsync("123");
        await Expect(ageInput).ToHaveAttributeAsync("class", "modified valid");

        // Can become invalid
        await ageInput.ChangeValueAsync("123e100");
        await Expect(ageInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["The AgeInYears field must be a number."]);

        // Empty is invalid, because it's not a nullable int. The field stays invalid, so the test waits until the app
        // has handled the change.
        await Page.RunAndWaitForBlazorEventsAsync(() => ageInput.ChangeValueAsync(""));
        await Expect(ageInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["The AgeInYears field must be a number."]);
        await Expect(ageInput).ToHaveValueAsync(""); // We can display 'empty' even though it's not representable within the bound property

        // Zero is within the allowed range
        await ageInput.ChangeValueAsync("0");
        await Expect(ageInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(messages).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task InputNumberInteractsWithEditContext_NullableFloat()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var heightInput = Page.Locator(".height input");
        var messages = VisibleMessages(Page.Locator(".validation-message"));

        // Validates on edit
        await Expect(heightInput).ToHaveAttributeAsync("class", "valid");
        await heightInput.ChangeValueAsync("123.456");
        await Expect(heightInput).ToHaveAttributeAsync("class", "modified valid");

        // Can become invalid
        await heightInput.ChangeValueAsync("123.456e100");
        await Expect(heightInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["The OptionalHeight field must be a number."]);

        // Empty is valid, because it's a nullable float
        await heightInput.ChangeValueAsync("");
        await Expect(heightInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(messages).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task InputTextAreaInteractsWithEditContext()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var descriptionInput = Page.Locator(".description textarea");
        var messages = VisibleMessages(Page.Locator(".validation-message"));

        // InputTextArea emits unmatched attributes
        await Expect(descriptionInput).ToHaveAttributeAsync("placeholder", "Tell us about yourself");

        // Validates on edit
        await Expect(descriptionInput).ToHaveAttributeAsync("class", "valid");
        await descriptionInput.ChangeValueAsync("Hello");
        await Expect(descriptionInput).ToHaveAttributeAsync("class", "modified valid");

        // Can become invalid
        await descriptionInput.ChangeValueAsync("Hellotoo long too long too long too long too long");
        await Expect(descriptionInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["Description is max 20 chars"]);

        // Can become valid
        await descriptionInput.ChangeValueAsync("Hello");
        await Expect(descriptionInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(messages).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task InputSelectInteractsWithEditContext()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var select = Page.Locator(".ticket-class select");
        var messages = VisibleMessages(Page.Locator(".validation-message"));

        // InputSelect emits unmatched attributes
        await Expect(select).ToHaveAttributeAsync("size", "4");

        // Validates on edit
        await Expect(select).ToHaveAttributeAsync("class", "valid");
        await select.SelectOptionAsync(new SelectOptionValue { Label = "First class" });
        await Expect(select).ToHaveAttributeAsync("class", "modified valid");

        // Can become invalid
        await select.SelectOptionAsync(new SelectOptionValue { Label = "(select)" });
        await Expect(select).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["The TicketClass field is not valid."]);
    }

    [TestMethod]
    public async Task InputSelectInteractsWithEditContext_BoolValues()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var select = Page.Locator(".select-bool-values select");
        var messages = VisibleMessages(Page.Locator(".validation-message"));

        // Invalidates on edit
        await Expect(select).ToHaveAttributeAsync("class", "valid");
        await select.SelectOptionAsync(new SelectOptionValue { Label = "true" });
        await Expect(select).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["77 + 33 = 100 is a false statement, unfortunately."]);

        // Nullable conversion can fail
        await select.SelectOptionAsync(new SelectOptionValue { Label = "(select)" });
        await Expect(messages).ToHaveTextAsync(
        [
            "77 + 33 = 100 is a false statement, unfortunately.",
            "The IsSelectMathStatementTrue field is not valid.",
        ]);
        await Expect(select).ToHaveAttributeAsync("class", "modified invalid");

        // Can become valid
        await select.SelectOptionAsync(new SelectOptionValue { Label = "false" });
        await Expect(select).ToHaveAttributeAsync("class", "modified valid");
    }

    [TestMethod]
    public async Task InputSelectInteractsWithEditContext_MultipleAttribute()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var select = Page.Locator(".cities select");
        var messages = VisibleMessages(Page.Locator(".validation-message"));

        // Binding applies to option selection
        await Expect(select).ToHaveValuesAsync(["SanFrancisco"]);

        // Validates on edit
        await Expect(select).ToHaveAttributeAsync("class", "valid");
        await select.SelectOptionAsync(["SanFrancisco", "London"]);
        await Expect(select).ToHaveAttributeAsync("class", "modified valid");

        // Can become invalid
        await select.SelectOptionAsync(["SanFrancisco", "Tokyo", "London", "Madrid"]);
        await Expect(select).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["The field SelectedCities must be a string or array type with a maximum length of '3'."]);
    }

    [TestMethod]
    public async Task InputSelectIgnoresMultipleAttribute()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var select = Page.Locator(".ticket-class select");
        var selectedOptions = select.Locator("option:checked");

        // Select does not have the 'multiple' attribute
        await Expect(select).ToHaveJSPropertyAsync("multiple", false);

        // Check initial selection
        await Expect(selectedOptions).ToHaveTextAsync(["Economy class"]);

        await select.SelectOptionAsync(new SelectOptionValue { Label = "First class" });
        await Expect(Page.Locator("#selected-ticket-class")).ToHaveTextAsync("First");

        // Only one option selected
        await Expect(selectedOptions).ToHaveCountAsync(1);
    }

    [TestMethod]
    public async Task InputSelectHandlesHostileStringValues()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var selectParagraph = Page.Locator(".select-multiple-hostile");
        var select = selectParagraph.Locator("select");

        // Check initial selection
        await Expect(select.Locator("option:checked")).ToHaveTextAsync(["\"", "{"]);

        await select.SelectOptionAsync([new SelectOptionValue { Index = 1 }, new SelectOptionValue { Index = 2 }]);

        // Bindings work from JS -> C#
        await Expect(selectParagraph.Locator("span")).ToHaveTextAsync("{,");
    }

    [TestMethod]
    public async Task InputCheckboxInteractsWithEditContext()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var acceptsTermsInput = Page.Locator(".accepts-terms input");
        var isEvilInput = Page.Locator(".is-evil input");
        var messages = VisibleMessages(Page.Locator(".validation-message"));

        // InputCheckbox emits unmatched attributes
        await Expect(acceptsTermsInput).ToHaveAttributeAsync("title", "You have to check this");

        // Correct initial checkedness
        await Expect(acceptsTermsInput).Not.ToBeCheckedAsync();
        await Expect(isEvilInput).ToBeCheckedAsync();

        // Validates on edit
        await Expect(acceptsTermsInput).ToHaveAttributeAsync("class", "valid");
        await Expect(isEvilInput).ToHaveAttributeAsync("class", "valid");
        await acceptsTermsInput.ClickAsync();
        await isEvilInput.ClickAsync();
        await Expect(acceptsTermsInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(isEvilInput).ToHaveAttributeAsync("class", "modified valid");

        // Can become invalid
        await acceptsTermsInput.ClickAsync();
        await isEvilInput.ClickAsync();
        await Expect(acceptsTermsInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(isEvilInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["Must accept terms", "Must not be evil"]);
    }

    [TestMethod]
    public async Task InputRadioGroupWithoutNameInteractsWithEditContext()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var messages = VisibleMessages(Page.Locator(".validation-message"));
        var unknownAirlineInput = Page.Locator(".airline input[value=Unknown]");
        var bestAirlineInput = Page.Locator(".airline input[value=BestAirline]");

        // By capturing the inputradio elements just once up front, we're implicitly showing that they are retained as
        // their values change: the test checks at the end that they're still in the document.
        await using var unknownAirlineElement = await unknownAirlineInput.ElementHandleAsync();
        await using var bestAirlineElement = await bestAirlineInput.ElementHandleAsync();

        // Validate selected inputs
        await Expect(unknownAirlineInput).ToBeCheckedAsync();
        await Expect(bestAirlineInput).Not.ToBeCheckedAsync();

        // InputRadio emits additional attributes
        await Expect(unknownAirlineInput).ToHaveAttributeAsync("extra", "additional");

        // Validates on edit
        await Expect(unknownAirlineInput).ToHaveAttributeAsync("class", "valid");
        await Expect(bestAirlineInput).ToHaveAttributeAsync("class", "valid");

        await bestAirlineInput.ClickAsync();

        await Expect(unknownAirlineInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(bestAirlineInput).ToHaveAttributeAsync("class", "modified valid");

        // Can become invalid
        await unknownAirlineInput.ClickAsync();

        await Expect(unknownAirlineInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(bestAirlineInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["Pick a valid airline."]);

        Assert.IsTrue(await unknownAirlineElement.EvaluateAsync<bool>("e => e.isConnected"));
        Assert.IsTrue(await bestAirlineElement.EvaluateAsync<bool>("e => e.isConnected"));
    }

    [TestMethod]
    public async Task InputRadioGroupsWithNamesNestedInteractWithEditContext()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var submitButton = Page.Locator("button[type=submit]");
        var group = Page.Locator(".nested-radio-group");
        var countryInputs = group.Locator("input[name=country]");
        var colorInputs = group.Locator("input[name=color]");
        await Expect(countryInputs).ToHaveCountAsync(3);
        await Expect(colorInputs).ToHaveCountAsync(4);

        // Validate unselected inputs
        await Expect(group.Locator("input:checked")).ToHaveCountAsync(0);

        // Invalidates on submit
        await ExpectClassOfEachAsync(countryInputs, "valid");
        await ExpectClassOfEachAsync(colorInputs, "valid");

        await submitButton.ClickAsync();

        await ExpectClassOfEachAsync(countryInputs, "invalid");
        await ExpectClassOfEachAsync(colorInputs, "invalid");

        // Validates on edit
        await countryInputs.First.ClickAsync();

        await ExpectClassOfEachAsync(countryInputs, "modified valid");
        await ExpectClassOfEachAsync(colorInputs, "invalid");

        await colorInputs.First.ClickAsync();

        await ExpectClassOfEachAsync(colorInputs, "modified valid");
    }

    [TestMethod]
    public async Task InputRadioGroupWithBoolValuesInteractsWithEditContext()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var messages = VisibleMessages(Page.Locator(".validation-message"));
        var trueInput = Page.Locator(".radio-group-bool-values input[value=True]");
        var falseInput = Page.Locator(".radio-group-bool-values input[value=False]");

        // Validate selected inputs
        await Expect(trueInput).Not.ToBeCheckedAsync();
        await Expect(falseInput).ToBeCheckedAsync();

        // Validates on edit
        await Expect(trueInput).ToHaveAttributeAsync("class", "valid");
        await Expect(falseInput).ToHaveAttributeAsync("class", "valid");

        await trueInput.ClickAsync();

        await Expect(trueInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(falseInput).ToHaveAttributeAsync("class", "modified valid");

        // Can become invalid
        await falseInput.ClickAsync();

        await Expect(trueInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(falseInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["7 * 3 = 21 is a true statement."]);
    }

    [TestMethod]
    public async Task CanWireUpINotifyPropertyChangedToEditContext()
    {
        await NavigateToScenarioAsync("forms/notify-property-changed-validation");
        var userNameInput = Page.Locator(".user-name input");
        var acceptsTermsInput = Page.Locator(".accepts-terms input");
        var submitButton = Page.Locator("button[type=submit]");
        var messages = VisibleMessages(Page.Locator(".validation-message"));
        var submissionStatus = Page.Locator("#submission-status");

        // Editing a field triggers validation immediately
        await Expect(userNameInput).ToHaveAttributeAsync("class", "valid");
        await userNameInput.ChangeValueAsync("Too long too long");
        await Expect(userNameInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["That name is too long"]);

        // Submitting the form validates remaining fields
        await submitButton.ClickAsync();
        await Expect(messages).ToHaveTextAsync(["That name is too long", "You must accept the terms"]);
        await Expect(userNameInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(acceptsTermsInput).ToHaveAttributeAsync("class", "invalid");

        // Can make fields valid
        await userNameInput.ChangeValueAsync("Bert");
        await Expect(userNameInput).ToHaveAttributeAsync("class", "modified valid");
        await acceptsTermsInput.ClickAsync();
        await Expect(acceptsTermsInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(submissionStatus).ToHaveTextAsync("");
        await submitButton.ClickAsync();
        await Expect(submissionStatus).ToHaveTextAsync(new Regex("^Submitted"));

        // Fields can revert to unmodified
        await Expect(userNameInput).ToHaveAttributeAsync("class", "valid");
        await Expect(acceptsTermsInput).ToHaveAttributeAsync("class", "valid");
    }

    [TestMethod]
    public async Task ValidationMessageDisplaysMessagesForField()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var emailContainer = Page.Locator(".email");
        var emailInput = emailContainer.Locator("input");
        var emailMessages = VisibleMessages(emailContainer.Locator(".special-email-css-class-override"));
        var submitButton = Page.Locator("button[type=submit]");

        // Doesn't show messages for other fields. The validation summary shows them in the same render.
        await submitButton.ClickAsync();
        await Expect(VisibleMessages(Page.Locator(".all-errors .validation-message")).GetByText("Enter a name", new() { Exact = true })).ToHaveCountAsync(1);
        await Expect(emailMessages).ToHaveCountAsync(0);

        // Updates on edit
        await emailInput.ChangeValueAsync("abc");
        await Expect(emailMessages).ToHaveTextAsync(["That doesn't look like a real email address"]);

        // Can show more than one message
        await emailInput.ChangeValueAsync("abctoo long too long too long");
        await Expect(emailMessages).ToHaveTextAsync(["That doesn't look like a real email address", "We only accept very short email addresses (max 10 chars)"]);

        // Can become valid
        await emailInput.ChangeValueAsync("a@b.com");
        await Expect(emailMessages).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task ErrorsFromCompareAttribute()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var emailInput = Page.Locator(".email input");
        var confirmEmailContainer = Page.Locator(".confirm-email");
        var confirmInput = confirmEmailContainer.Locator("input");
        var confirmEmailValidationMessages = VisibleMessages(confirmEmailContainer.Locator(".validation-message"));
        var submitButton = Page.Locator("button[type=submit]");

        // Updates on edit
        await emailInput.ChangeValueAsync("a@b.com");

        await submitButton.ClickAsync();
        await Expect(confirmEmailValidationMessages).ToHaveTextAsync(["Email and confirm email do not match."]);

        // The field's class shows that the app has validated the new value.
        await confirmInput.ChangeValueAsync("not-test@example.com");
        await Expect(confirmInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(confirmEmailValidationMessages).ToHaveTextAsync(["Email and confirm email do not match."]);

        // Can become correct
        await confirmInput.ChangeValueAsync("a@b.com");
        await Expect(confirmInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(confirmEmailValidationMessages).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task DisplayNameReadsAttributesCorrectly()
    {
        await NavigateToScenarioAsync("forms/display-name");

        // Check that DisplayAttribute.Name is displayed
        await Expect(Page.Locator("#product-name-label")).ToHaveTextAsync("Product Name");

        // Check that DisplayNameAttribute is displayed
        await Expect(Page.Locator("#price-label")).ToHaveTextAsync("Unit Price");

        // Check that DisplayAttribute takes precedence over DisplayNameAttribute
        await Expect(Page.Locator("#stock-label")).ToHaveTextAsync("Stock Quantity");

        // Check fallback to property name when no attributes present
        await Expect(Page.Locator("#description-label")).ToHaveTextAsync("Description");

        // Check that ResourceType localization works with English resources
        await Expect(Page.Locator("#localized-label")).ToHaveTextAsync("Product Name");
    }

    [TestMethod]
    public async Task InputNumberParsingErrorUsesDisplayNameAttribute()
    {
        await NavigateToScenarioAsync("forms/display-name");
        var priceInput = Page.Locator("#price-input");

        await priceInput.ChangeValueAsync("");
        await Expect(VisibleMessages(Page.Locator(".validation-message"))).ToHaveTextAsync(["The Unit Price field must be a number."]);
    }

    [TestMethod]
    public async Task InputComponentsCauseContainerToRerenderOnChange()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var select = Page.Locator(".ticket-class select");
        var selectedTicketClassDisplay = Page.Locator("#selected-ticket-class");
        var messages = VisibleMessages(Page.Locator(".validation-message"));

        // Shows initial state
        await Expect(selectedTicketClassDisplay).ToHaveTextAsync("Economy");

        // Refreshes on edit
        await select.SelectOptionAsync("Premium");
        await Expect(selectedTicketClassDisplay).ToHaveTextAsync("Premium");

        // Leaves previous value unchanged if new entry is unparseable
        await select.SelectOptionAsync(new SelectOptionValue { Label = "(select)" });
        await Expect(messages).ToHaveTextAsync(["The TicketClass field is not valid."]);
        await Expect(selectedTicketClassDisplay).ToHaveTextAsync("Premium");
    }

    [TestMethod]
    public async Task InputComponentsRespondToAsynchronouslyAddedMessages()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var input = Page.Locator(".username input");
        var triggerAsyncErrorButton = Page.Locator(".username button");
        var messages = VisibleMessages(Page.Locator(".validation-message"));

        // Initially shows no error
        await Expect(messages).ToHaveCountAsync(0);
        await Expect(input).ToHaveAttributeAsync("class", "valid");

        // Can trigger async error
        await triggerAsyncErrorButton.ClickAsync();
        await Expect(messages).ToHaveTextAsync(["This is invalid, asynchronously"]);
        await Expect(input).ToHaveAttributeAsync("class", "invalid");
    }

    [TestMethod]
    public async Task SelectComponentSupportsOptionsComponent()
    {
        await NavigateToScenarioAsync(SelectVariantsUrl);
        var input = Page.Locator("#input-value");
        var showAdditionalOptionButton = Page.Locator("#show-additional-option");
        var selectWithComponent = Page.Locator("#select-with-component");
        var selectWithoutComponent = Page.Locator("#select-without-component");

        // Select with custom options component and HTML component behave the
        // same when the selectElement.value is provided
        await Expect(selectWithoutComponent).ToHaveValueAsync("B");
        await Expect(selectWithComponent).ToHaveValueAsync("B");

        // Reset to a value that doesn't exist
        await input.ChangeValueAsync("D");

        // Confirm that both values are cleared
        await Expect(selectWithComponent).ToHaveValueAsync("");
        await Expect(selectWithoutComponent).ToHaveValueAsync("");

        // Dynamically showing the fourth option updates the selected value
        await showAdditionalOptionButton.ClickAsync();

        await Expect(selectWithComponent).ToHaveValueAsync("D");
        await Expect(selectWithoutComponent).ToHaveValueAsync("D");

        // Change the value to one that does really doesn't exist
        await input.ChangeValueAsync("F");

        await Expect(selectWithComponent).ToHaveValueAsync("");
        await Expect(selectWithoutComponent).ToHaveValueAsync("");
    }

    [TestMethod]
    public async Task SelectWithMultipleAttributeCanBindValue()
    {
        await NavigateToScenarioAsync(SelectVariantsUrl);
        var select = Page.Locator("#select-cities");

        // Assert that the binding works in the .NET -> JS direction
        await Expect(select).ToHaveValuesAsync(["\"sf\"", "\"sea\""]);

        await select.SelectOptionAsync([new SelectOptionValue { Index = 1 }, new SelectOptionValue { Index = 2 }, new SelectOptionValue { Index = 3 }]);

        // Assert that the binding works in the JS -> .NET direction
        await Expect(Page.Locator("#selected-cities-label")).ToHaveTextAsync("\"la\", \"pdx\", \"sea\"");
    }

    [TestMethod]
    public async Task SelectWithMultipleAttributeCanUseOnChangedCallback()
    {
        await NavigateToScenarioAsync(SelectVariantsUrl);
        var select = Page.Locator("#select-cars");

        await select.SelectOptionAsync([new SelectOptionValue { Index = 2 }, new SelectOptionValue { Index = 3 }]);

        // Assert that the callback was invoked and the selected options were correctly passed.
        await Expect(Page.Locator("#selected-cars-label")).ToHaveTextAsync("opel, audi");
    }

    [TestMethod]
    public async Task RespectsCustomFieldCssClassProvider()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var socksInput = Page.Locator(".socks input");

        // Validates on edit
        await Expect(socksInput).ToHaveAttributeAsync("class", "valid-socks");
        await socksInput.ChangeValueAsync("Purple");
        await Expect(socksInput).ToHaveAttributeAsync("class", "modified valid-socks");

        // Can become invalid
        await socksInput.ChangeValueAsync("Purple with yellow spots");
        await Expect(socksInput).ToHaveAttributeAsync("class", "modified invalid-socks");
    }

    [TestMethod]
    public async Task NavigateOnSubmitWorks()
    {
        await NavigateToScenarioAsync("forms/navigate-on-submit");
        var input = Page.Locator("#text-input");

        // The scenario navigates with a full page load, which the input's blur handler doesn't block (#21241).
        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => input.PressAsync("Enter"));

        Assert.AreEqual(BlazorNavigationKind.FullPageLoad, navigation.Kind);
        await Expect(Page.Locator("#nav-home")).ToHaveTextAsync("Hello");
    }

    [TestMethod]
    public async Task CanRemoveAndReAddDataAnnotationsSupport()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var messages = VisibleMessages(Page.Locator(".validation-message"));
        var nameInput = Page.Locator(".name input");
        var lastLogEntry = Page.Locator(".submission-log-entry:last-of-type");
        var toggleButton = Page.Locator("#toggle-dataannotations");

        await nameInput.ChangeValueAsync("01234567890123456789");
        await Expect(nameInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["That name is too long"]);

        // Remove DataAnnotations support
        await toggleButton.ClickAsync();
        await Expect(lastLogEntry).ToHaveTextAsync("DataAnnotations support is now disabled");
        await Expect(nameInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(messages).ToHaveCountAsync(0);

        // Re-add DataAnnotations support
        await toggleButton.ClickAsync();
        await nameInput.ChangeValueAsync("012345678901234567890");
        await Expect(lastLogEntry).ToHaveTextAsync("DataAnnotations support is now enabled");
        await Expect(nameInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["That name is too long"]);
    }

    [TestMethod]
    public async Task InputRangeAttributeOrderDoesNotAffectValue()
    {
        // Regression test for https://github.com/dotnet/aspnetcore/issues/33499
        await NavigateToScenarioAsync("forms/input-range");

        // Value never gets incorrectly clamped.
        await Expect(Page.Locator("#range-value-first")).ToHaveValueAsync("210");
        await Expect(Page.Locator("#range-value-last")).ToHaveValueAsync("210");
    }

    [TestMethod]
    public Task InputTextWorksWithMutatingSetter()
        => CanReenterValueThatSetterMutatesAsync("#inputtext-with-mutating-setter", "24h", "24:00:00");

    [TestMethod]
    public Task InputTextAreaWorksWithMutatingSetter()
        => CanReenterValueThatSetterMutatesAsync("#inputtextarea-with-mutating-setter", "24h", "24:00:00");

    [TestMethod]
    public async Task InputCheckboxWorksWithMutatingSetter()
    {
        await NavigateToScenarioAsync(InputsWithMutatingSettersUrl);
        var input = Page.Locator("#inputcheckbox-with-mutating-setter");

        // Observe that the value can be mutated by the setter, and this shows up in the DOM. The click checks the box
        // until the app renders.
        await Expect(input).Not.ToBeCheckedAsync();
        await input.ClickAsync();
        await Expect(input).Not.ToBeCheckedAsync(); // i.e., it was reverted back to false
    }

    [TestMethod]
    public Task InputDateWorksWithMutatingSetter()
        => CanReenterValueThatSetterMutatesAsync("#inputdate-with-mutating-setter", "2000-01-01", "2222-02-02");

    [TestMethod]
    public Task InputNumberWorksWithMutatingSetter()
        => CanReenterValueThatSetterMutatesAsync("#inputnumber-with-mutating-setter", "123", "100");

    [TestMethod]
    public async Task InputRadioGroupWorksWithMutatingSetter()
    {
        await NavigateToScenarioAsync(InputsWithMutatingSettersUrl);
        var monday = Page.Locator("#inputradiogroup-with-mutating-setter-monday");
        var tuesday = Page.Locator("#inputradiogroup-with-mutating-setter-tuesday");

        // Observe that the value can be mutated by the setter, and this shows up in the DOM. The click checks Tuesday
        // until the app renders.
        await tuesday.ClickAsync();
        await Expect(monday).ToBeCheckedAsync();
        await Expect(tuesday).Not.ToBeCheckedAsync();

        // If the user then re-enters the same value, even though the setter doesn't cause any
        // change to the .NET model (because it's re-mutated to the same value again), the diff
        // still knows to update the DOM
        await tuesday.ClickAsync();
        await Expect(monday).ToBeCheckedAsync();
        await Expect(tuesday).Not.ToBeCheckedAsync();
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(2)]
    public async Task InputRadioGroupWorksWithParentImplementingIHandleEvent(int n)
    {
        await NavigateToScenarioAsync($"forms/input-radio-parent-implements-ihandle-event?n={n}");
        var zero = Page.Locator("#inputradiogroup-parent-ihandle-event-0");
        var one = Page.Locator("#inputradiogroup-parent-ihandle-event-1");

        if (n == 0)
        {
            await Expect(zero).ToBeCheckedAsync();
        }
        else
        {
            await Expect(zero).Not.ToBeCheckedAsync();
        }

        await Expect(one).Not.ToBeCheckedAsync();

        // Observe the changes after a click. The browser checks the clicked radio button, so the test waits until the
        // app has rendered too.
        await Page.RunAndWaitForBlazorEventsAsync(() => one.ClickAsync());
        await Expect(zero).Not.ToBeCheckedAsync();
        await Expect(one).ToBeCheckedAsync();

        // Ensure other options can be selected
        await Page.RunAndWaitForBlazorEventsAsync(() => zero.ClickAsync());
        await Expect(one).Not.ToBeCheckedAsync();
        await Expect(zero).ToBeCheckedAsync();
    }

    [TestMethod]
    public async Task InputSelectWorksWithMutatingSetter()
    {
        await NavigateToScenarioAsync(InputsWithMutatingSettersUrl);
        var select = Page.Locator("#inputselect-with-mutating-setter");
        var selectedOption = select.Locator("option:checked");

        // Observe that the value can be mutated by the setter, and this shows up in the DOM
        await select.SelectOptionAsync("Wednesday");
        await Expect(selectedOption).ToHaveTextAsync("Wednesday");
        await select.SelectOptionAsync("Tuesday");
        await Expect(selectedOption).ToHaveTextAsync("Monday");

        // If the user then re-enters the same value, even though the setter doesn't cause any
        // change to the .NET model (because it's re-mutated to the same value again), the diff
        // still knows to update the DOM
        await select.SelectOptionAsync("Tuesday");
        await Expect(selectedOption).ToHaveTextAsync("Monday");
    }

    [TestMethod]
    public async Task InputSelectMultipleWorksWithMutatingSetter()
    {
        await NavigateToScenarioAsync(InputsWithMutatingSettersUrl);
        var select = Page.Locator("#inputselectmultiple-with-mutating-setter");
        var selectedOptions = select.Locator("option:checked");

        // Observe that the value can be mutated by the setter, and this shows up in the DOM
        await select.SelectOptionAsync(["Wednesday"]);
        await Expect(selectedOptions).ToHaveTextAsync(["Wednesday"]);
        await select.SelectOptionAsync(["Tuesday", "Wednesday"]);
        await Expect(selectedOptions).ToHaveTextAsync(["Monday", "Wednesday"]);

        // If the user then re-enters the same value, even though the setter doesn't cause any
        // change to the .NET model (because it's re-mutated to the same value again), the diff
        // still knows to update the DOM
        await select.SelectOptionAsync(["Monday", "Tuesday", "Wednesday"]);
        await Expect(selectedOptions).ToHaveTextAsync(["Monday", "Wednesday"]);
    }

    [TestMethod]
    public async Task InputWithCustomParserPreservesInvalidValueWhenParsingFails()
    {
        await NavigateToScenarioAsync(InputsWithMutatingSettersUrl);
        var input = Page.Locator("#input-with-custom-parser");

        // should not replace the input contents with last known component value (null)
        await input.ChangeValueAsync("INVALID");
        await Expect(input).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(input).ToHaveValueAsync("INVALID");
    }

    [TestMethod]
    public Task InputWithCustomParserCanMutateValueDuringParsing()
        => CanReenterValueThatSetterMutatesAsync("#input-with-custom-parser", "24h", "24:00:00");

    [TestMethod]
    public async Task InputSelectWorksWithoutEditContext()
    {
        await NavigateToScenarioAsync("forms/inputs-without-edit-form");
        var select = Page.Locator("#selected-cities-input-select");
        var selectedElementText = Page.Locator("#selected-cities-text");

        // The bound value is expected and no class attribute exists
        await Expect(selectedElementText).ToHaveTextAsync("SanFrancisco");
        await Expect(select).Not.ToHaveAttributeAsync("class", AnyValue);

        await select.SelectOptionAsync([new SelectOptionValue { Index = 0 }, new SelectOptionValue { Index = 2 }]);
        await Expect(selectedElementText).ToHaveTextAsync("SanFrancisco, London");
        await select.SelectOptionAsync([new SelectOptionValue { Index = 0 }, new SelectOptionValue { Index = 2 }, new SelectOptionValue { Index = 3 }]);

        // Value binding continues to work without an edit context and the class attribute is unchanged
        await Expect(selectedElementText).ToHaveTextAsync("SanFrancisco, London, Madrid");
        await Expect(select).Not.ToHaveAttributeAsync("class", AnyValue);
    }

    [TestMethod]
    public async Task InputRadioGroupWorksWithoutEditContext()
    {
        await NavigateToScenarioAsync("forms/inputs-without-edit-form");
        var selectedInputText = Page.Locator("#selected-airline-text");
        var radioInputs = Page.Locator(".airlines input");
        var radioInputsWithClass = Page.Locator(".airlines input[class]");
        await Expect(radioInputs).ToHaveCountAsync(4);

        // The bound value is expected and no inputs have a class attribute
        await Expect(radioInputsWithClass).ToHaveCountAsync(0);
        await Expect(Page.Locator(".airlines input[value=Unknown]")).ToBeCheckedAsync();
        await Expect(selectedInputText).ToHaveTextAsync("Unknown");

        await radioInputs.First.ClickAsync();

        // Value binding continues to work without an edit context and class attributes are unchanged
        await Expect(selectedInputText).ToHaveTextAsync("BestAirline");
        await Expect(radioInputsWithClass).ToHaveCountAsync(0);
        await Expect(Page.Locator(".airlines input[value=BestAirline]")).ToBeCheckedAsync();
    }

    [TestMethod]
    public async Task CanHaveModelLevelValidationErrors()
    {
        await NavigateToScenarioAsync("forms/model-level-validation");
        var isCatCheckbox = Page.Locator(".cattiness input");
        var ageInput = Page.Locator(".age input");
        var submitButton = Page.Locator("button[type=submit]");

        // This shows we can override the ul's CSS class
        var modelMessages = Page.Locator(".model-errors ul.model-summary-custom-class > .validation-message");
        var allMessages = Page.Locator(".all-errors .validation-message");

        // Cause a property-level validation error. The click on the submit button takes the focus away from the field,
        // which commits its value first.
        await ageInput.FillAsync("-1");
        await submitButton.ClickAsync();
        await Expect(allMessages).ToHaveTextAsync(["Under-zeros should not be filling out forms"]);
        await Expect(modelMessages).ToHaveCountAsync(0);

        // Cause a model-level validation error
        await ageInput.FillAsync("10");
        await submitButton.ClickAsync();
        await Expect(allMessages).ToHaveTextAsync(["Sorry, you're not old enough as a non-cat"]);
        await Expect(modelMessages).ToHaveTextAsync(["Sorry, you're not old enough as a non-cat"]);

        // Become valid
        await isCatCheckbox.ClickAsync();
        await submitButton.ClickAsync();
        await Expect(Page.Locator(".submission-log-entry")).ToHaveTextAsync(["OnValidSubmit"]);
        await Expect(allMessages).ToHaveCountAsync(0);
        await Expect(modelMessages).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task CannotSubmitEditFormSynchronouslyAfterItWasRemoved()
    {
        await NavigateToScenarioAsync(SimpleValidationUrl);
        var submitButton = Page.Locator("button[type=submit]");
        await Expect(submitButton).ToHaveCountAsync(1);

        // Remove the form, then submit it in the same browser task, so that the page dispatches both events before it
        // applies the render that removes the form. WebAssembly handles the first click synchronously, so the form is
        // already gone; the other renderers receive the 'remove' and 'submit' events (in that order) before the page
        // updates the UI. The test waits until the app has handled the events.
        var submitted = false;
        await Page.RunAndWaitForBlazorEventsAsync(async () =>
        {
            submitted = await Page.EvaluateAsync<bool>("""
                () => {
                    document.getElementById('remove-form').click();
                    const submitButton = document.querySelector('button[type=submit]');
                    submitButton?.click();
                    return submitButton !== null;
                }
                """);
        });
        Assert.AreEqual(TestRoot.Configuration.PageRendererName != "WebAssembly", submitted);
        await Expect(submitButton).ToHaveCountAsync(0);

        // Verify that the form submit event was not processed
        await Expect(Page.Locator("#last-callback")).ToHaveCountAsync(0);
    }

    private async Task CanReenterValueThatSetterMutatesAsync(string selector, string value, string mutatedValue)
    {
        await NavigateToScenarioAsync(InputsWithMutatingSettersUrl);
        var input = Page.Locator(selector);

        // Observe that the value can be mutated by the setter, and this shows up in the DOM
        await input.ChangeValueAsync(value);
        await Expect(input).ToHaveValueAsync(mutatedValue);

        // If the user then re-enters the same value, even though the setter doesn't cause any
        // change to the .NET model (because it's re-mutated to the same value again), the diff
        // still knows to update the DOM
        await input.ChangeValueAsync(value);
        await Expect(input).ToHaveValueAsync(mutatedValue);
    }

    private static async Task ExpectClassOfEachAsync(ILocator inputs, string expectedClass)
    {
        var count = await inputs.CountAsync();
        for (var i = 0; i < count; i++)
        {
            await Expect(inputs.Nth(i)).ToHaveAttributeAsync("class", expectedClass);
        }
    }

    // The messages that the user sees. Where nothing assigns a render mode (standalone WebAssembly and WebView),
    // ValidationMessage renders a hidden, empty placeholder for client-side validation; the Selenium tests ignored empty
    // texts.
    private static ILocator VisibleMessages(ILocator messages) => messages.Filter(new() { Visible = true });
}
