// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Migrated from FormsInputDateTest. The Selenium tests only ran on WebAssembly: on Server, they were flaky (#35018,
// #34884) because renders arrived while the test was still typing into the field. These tests type into the date and
// time fields with the same keystrokes, and wait until the app has handled each keystroke before the next one (an event
// fence), so they run in every interactive configuration. Without the waits, a render that reaches the field in the
// middle of a part restarts the part (DateTimeLocalInput_Step got 0970-11-11T11:42:06 on Server and WebView).
//
// The keystrokes assume a layout of the fields with the month or the day first. The browser's own locale decides it, not
// the browser context's (BrowserNewContextOptions.Locale doesn't change it), and the values are the same with either
// order and with 12-hour or 24-hour times, like the Selenium tests' values. The tests check the validation messages that
// the user sees, as FormsTest does.
[UITest]
[RequiresInteractivity]
public partial class FormsInputDateTest : ScenarioTest
{
    private const string TypicalValidationUrl = "forms/typical-validation";

    [TestMethod]
    public async Task InputDateInteractsWithEditContext_NonNullableDateTime()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var renewalDateInput = Page.Locator(".renewal-date input");
        var messages = Page.Locator(".validation-message").Filter(new() { Visible = true });

        // InputDate emits unmatched attributes
        await Expect(renewalDateInput).ToHaveAttributeAsync("placeholder", "Enter the date");

        // Validates on edit
        await Expect(renewalDateInput).ToHaveAttributeAsync("class", "valid");
        await ClearDateAsync(renewalDateInput);
        await SetDateAsync(renewalDateInput, "01/01/2000\t");
        await Expect(renewalDateInput).ToHaveAttributeAsync("class", "modified valid");

        // Can become invalid
        await SetDateAsync(renewalDateInput, "11-11-11111\t");
        await Expect(renewalDateInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["The RenewalDate field must be a date."]);

        // Empty is invalid, because it's not nullable
        await ClearDateAsync(renewalDateInput);
        await Expect(renewalDateInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["The RenewalDate field must be a date."]);

        // Can become valid
        await SetDateAsync(renewalDateInput, "01/01/01\t");
        await Expect(renewalDateInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(messages).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task InputDateInteractsWithEditContext_NullableDateTimeOffset()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var expiryDateInput = Page.Locator(".expiry-date input");
        var messages = Page.Locator(".validation-message").Filter(new() { Visible = true });

        // Validates on edit
        await Expect(expiryDateInput).ToHaveAttributeAsync("class", "valid");
        await SetDateAsync(expiryDateInput, "01-01-2000\t");
        await Expect(expiryDateInput).ToHaveAttributeAsync("class", "modified valid");

        // Can become invalid
        await SetDateAsync(expiryDateInput, "11-11-11111\t");
        await Expect(expiryDateInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["The OptionalExpiryDate field must be a date."]);

        // Empty is valid, because it's nullable
        await ClearDateAsync(expiryDateInput);
        await Expect(expiryDateInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(messages).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task InputDateInteractsWithEditContext_TimeInput()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var messages = Page.Locator(".validation-message").Filter(new() { Visible = true });
        var departureTimeInput = Page.Locator(".departure-time #time-input");

        // Ensure we're not using a custom step
        await Expect(Page.Locator(".departure-time #time-seconds-checkbox")).Not.ToBeCheckedAsync();
        await Expect(departureTimeInput).ToHaveAttributeAsync("step", "60");

        // Validates on edit
        await Expect(departureTimeInput).ToHaveAttributeAsync("class", "valid");
        await TypeAsync(departureTimeInput, "06:43\t");
        await Expect(departureTimeInput).ToHaveAttributeAsync("class", "modified valid");

        // Can become invalid
        // Strictly speaking the following is equivalent to the empty state, because that's how incomplete input is represented
        // We don't know of any way to produce a different (non-empty-equivalent) state using UI gestures, so there's nothing else to test
        await SetDateAsync(departureTimeInput, "20", "Backspace", "Tab");
        await Expect(departureTimeInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["The DepartureTime field must be a time."]);
    }

    // The Selenium test was skipped because typing into a time field with step=1 lost keystrokes in Chrome (#38471,
    // closed without a fix). It doesn't reproduce in this browser, with or without the waits between keystrokes.
    [TestMethod]
    public async Task InputDateInteractsWithEditContext_TimeInput_Step()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var departureTimeInput = Page.Locator(".departure-time #time-input");

        // Ensure we're using a custom step
        await Page.Locator(".departure-time #time-seconds-checkbox").ClickAsync();
        await Expect(departureTimeInput).ToHaveAttributeAsync("step", "1");

        // Input works with seconds value of zero and has the expected final value
        await Expect(departureTimeInput).ToHaveAttributeAsync("class", "valid");
        await TypeAsync(departureTimeInput, "111111");
        await Expect(departureTimeInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(departureTimeInput).ToHaveValueAsync("11:11:11");

        // Input works with non-zero seconds value
        // Move to the beginning of the input and put the new time
        await TypeAsync(departureTimeInput, "ArrowLeft", "ArrowLeft", "ArrowLeft", "101010");
        await Expect(departureTimeInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(departureTimeInput).ToHaveValueAsync("10:10:10");
    }

    [TestMethod]
    public async Task InputDateInteractsWithEditContext_MonthInput()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var visitMonthInput = Page.Locator(".visit-month input");
        var messages = Page.Locator(".validation-message").Filter(new() { Visible = true });

        // Validates on edit
        await Expect(visitMonthInput).ToHaveAttributeAsync("class", "valid");
        await TypeAsync(visitMonthInput, "03", "ArrowRight", "2005\t");
        await Expect(visitMonthInput).ToHaveAttributeAsync("class", "modified valid");

        // Empty is invalid because it's not nullable
        await ClearAsync(visitMonthInput);
        await Expect(visitMonthInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["The VisitMonth field must be a year and month."]);

        // Invalid year (11111)
        await TypeAsync(visitMonthInput, "11", "ArrowRight", "11111\t");
        await Expect(visitMonthInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["The VisitMonth field must be a year and month."]);

        // Can become valid again
        await ClearAsync(visitMonthInput);
        await TypeAsync(visitMonthInput, "11", "ArrowRight", "1111\t");
        await Expect(visitMonthInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(messages).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task InputDateInteractsWithEditContext_DateTimeLocalInput()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var messages = Page.Locator(".validation-message").Filter(new() { Visible = true });
        var appointmentInput = Page.Locator(".appointment-date-time #datetime-local-input");

        // Ensure we're not using a custom step
        await Expect(Page.Locator(".appointment-date-time #datetime-local-seconds-checkbox")).Not.ToBeCheckedAsync();
        await Expect(appointmentInput).ToHaveAttributeAsync("step", "60");

        // Validates on edit and has the expected value
        await Expect(appointmentInput).ToHaveAttributeAsync("class", "valid");
        await TypeAsync(appointmentInput, "01011970", "ArrowRight", "05421");
        await Expect(appointmentInput).ToHaveAttributeAsync("class", "modified valid");

        // Empty is invalid because it's not nullable
        await ClearAsync(appointmentInput);
        await Expect(appointmentInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["The AppointmentDateAndTime field must be a date and time."]);

        // Invalid year (11111)
        await TypeAsync(appointmentInput, "111111111", "ArrowRight", "11111");
        await Expect(appointmentInput).ToHaveAttributeAsync("class", "modified invalid");
        await Expect(messages).ToHaveTextAsync(["The AppointmentDateAndTime field must be a date and time."]);

        // Can become valid again
        await ClearAsync(appointmentInput);
        await TypeAsync(appointmentInput, "11111111", "ArrowRight", "11111");
        await Expect(appointmentInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(messages).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task InputDateInteractsWithEditContext_DateTimeLocalInput_Step()
    {
        await NavigateToScenarioAsync(TypicalValidationUrl);
        var appointmentInput = Page.Locator(".appointment-date-time #datetime-local-input");

        // Ensure we're using a custom step
        await Page.Locator(".appointment-date-time #datetime-local-seconds-checkbox").ClickAsync();
        await Expect(appointmentInput).ToHaveAttributeAsync("step", "1");

        // Input works with seconds value of zero (as in, starting from a zero value, which is the default) and has the expected final value
        await Expect(appointmentInput).ToHaveAttributeAsync("class", "valid");
        await TypeAsync(appointmentInput, "11111970", "ArrowRight", "114216");
        await Expect(appointmentInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(appointmentInput).ToHaveValueAsync("1970-11-11T11:42:16");

        // Input works when starting with a non-zero seconds value
        // Move to the beginning of the input and put the new value
        await TypeAsync(appointmentInput, "ArrowLeft", "ArrowLeft", "ArrowLeft", "ArrowLeft", "ArrowLeft", "ArrowLeft", "10101970", "ArrowRight", "105321");
        await Expect(appointmentInput).ToHaveAttributeAsync("class", "modified valid");
        await Expect(appointmentInput).ToHaveValueAsync("1970-10-10T10:53:21");
    }

    // Like Selenium's SendKeys: focuses the field (its first part, unless it already has the focus) and types.
    private async Task TypeAsync(ILocator input, params string[] keys)
    {
        await input.FocusAsync();
        await PressKeysAsync(keys);
    }

    // Clicks the field, moves to its first part, and types.
    private async Task SetDateAsync(ILocator input, params string[] keys)
    {
        await input.ClickAsync();
        await PressKeysAsync("ArrowLeft", "ArrowLeft", "ArrowLeft");
        await PressKeysAsync(keys);
    }

    // Like Selenium's Clear: empties the field, which fires change, and takes the focus away from it.
    private static async Task ClearAsync(ILocator input)
    {
        await input.ClearAsync();
        await input.BlurAsync();
    }

    // Clears the field from the keyboard.
    private async Task ClearDateAsync(ILocator input)
    {
        await input.ClickAsync();
        await PressKeysAsync("ControlOrMeta+a", "Delete", "Tab");
    }

    // Presses each key, and waits until the app has handled it before the next one, so that a render can't reach the
    // field in the middle of typing. Each item is a key name such as ArrowLeft, or text that the method types character
    // by character (a tab presses Tab).
    private async Task PressKeysAsync(params string[] keys)
    {
        foreach (var item in keys)
        {
            var isKeyName = item.Length > 1 && char.IsLetter(item[0]);
            foreach (var key in isKeyName ? new[] { item } : item.Select(c => c == '\t' ? "Tab" : c.ToString()))
            {
                await Page.Keyboard.PressAsync(key);
                await Page.PassEventFenceAsync();
            }
        }
    }
}
