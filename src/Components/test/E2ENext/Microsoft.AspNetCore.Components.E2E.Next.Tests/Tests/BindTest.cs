// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Migrated from BindTest and its subclass ServerBindTest. The test configurations cover both renderers and the others.
//
// The displayed values use the app's culture, which the tests set to en-US, the culture that the Selenium tests' values
// assume, so that the values they type mean the same on every machine. Text fields commit their value on change: the
// tests fill a field and press Tab, as the Selenium tests typed a value and a tab.
[UITest]
[RequiresInteractivity]
[ScenarioCulture(AppCulture)]
public partial class BindTest : ScenarioTest
{
    private const string AppCulture = "en-US";
    private const string BindCasesUrl = "binding/bind-cases";
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo(AppCulture);

    // Values that the app parses without a year get the current year from the app's clock.
    private static int CurrentYear => DateTime.Today.Year;

    [TestMethod]
    public async Task CanBindTextbox_InitiallyBlank()
    {
        var bindCase = await GoToBindCaseAsync("textbox-initially-blank");
        await Expect(bindCase.Target).ToHaveValueAsync("");
        await ExpectBoundValueAsync(bindCase, "");

        // Modify target; the value doesn't update until the change event
        await bindCase.Target.PressSequentiallyAsync("Changed value");
        await FenceAsync();
        await ExpectBoundValueAsync(bindCase, "");
        await bindCase.Target.PressAsync("Tab");
        await ExpectBoundValueAsync(bindCase, "Changed value");

        // Remove the value altogether
        await Page.Locator("#textbox-initially-blank-setnull").ClickAsync();
        await Expect(bindCase.Target).ToHaveValueAsync("");
        await ExpectBoundValueAsync(bindCase, "");
    }

    [TestMethod]
    public Task CanBindTextbox_InitiallyPopulated()
        => CanBindInitiallyPopulatedTextboxAsync("textbox-initially-populated");

    [TestMethod]
    public Task CanBindTextbox_WithBindSuffixInitiallyPopulated()
        => CanBindInitiallyPopulatedTextboxAsync("bind-with-suffix-textbox-initially-populated");

    [TestMethod]
    public async Task CanBindTextArea_InitiallyBlank()
    {
        await NavigateToScenarioAsync(BindCasesUrl);
        var target = Page.Locator("#textarea-initially-blank");
        var boundValue = Page.Locator("#textarea-initially-blank-value");
        await Expect(target).ToHaveValueAsync("");
        await Expect(boundValue).ToHaveTextAsync("");

        // Modify target; the value doesn't update until the change event
        await target.PressSequentiallyAsync("Changed value");
        await FenceAsync();
        await Expect(boundValue).ToHaveTextAsync("");
        await target.PressAsync("Tab");
        await Expect(boundValue).ToHaveTextAsync("Changed value");
    }

    [TestMethod]
    public async Task CanBindTextArea_InitiallyPopulated()
    {
        await NavigateToScenarioAsync(BindCasesUrl);
        var target = Page.Locator("#textarea-initially-populated");
        var boundValue = Page.Locator("#textarea-initially-populated-value");
        await Expect(target).ToHaveValueAsync("Hello");
        await Expect(boundValue).ToHaveTextAsync("Hello");

        await ChangeAsync(target, "Changed value");
        await Expect(boundValue).ToHaveTextAsync("Changed value");
    }

    [TestMethod]
    public Task CanBindCheckbox_InitiallyNull()
        => CanBindCheckboxAsync("checkbox-initially-null", initiallyChecked: false, initialValue: "");

    [TestMethod]
    public Task CanBindCheckbox_InitiallyUnchecked()
        => CanBindCheckboxAsync("checkbox-initially-unchecked", initiallyChecked: false, initialValue: "False");

    [TestMethod]
    public Task CanBindCheckbox_InitiallyChecked()
        => CanBindCheckboxAsync("checkbox-initially-checked", initiallyChecked: true, initialValue: "True");

    [TestMethod]
    public async Task CanBindSelect()
    {
        await NavigateToScenarioAsync(BindCasesUrl);
        var target = Page.Locator("#select-box");
        var selectedOption = target.Locator("option:checked");
        var boundValue = Page.Locator("#select-box-value");
        await Expect(selectedOption).ToHaveTextAsync("Second choice");
        await Expect(boundValue).ToHaveTextAsync("Second");

        // Modify target; verify value is updated
        await target.SelectOptionAsync(new SelectOptionValue { Label = "Third choice" });
        await Expect(boundValue).ToHaveTextAsync("Third");

        // Also verify we can add and select new options atomically
        await Page.Locator("#select-box-add-option").ClickAsync();
        await Expect(boundValue).ToHaveTextAsync("Fourth");
        await Expect(selectedOption).ToHaveTextAsync("Fourth choice");

        // Verify that changing an option value and selected value at the same time works
        await Page.Locator("#change-variable-value").ClickAsync();
        await Expect(boundValue).ToHaveTextAsync("Sixth");

        // Verify we can select options whose value is empty (https://github.com/dotnet/aspnetcore/issues/17735)
        await target.SelectOptionAsync(new SelectOptionValue { Label = "Empty value" });
        await Expect(boundValue).ToHaveTextAsync("");
        await Expect(selectedOption).ToHaveTextAsync("Empty value");
    }

    [TestMethod]
    public async Task CanBindSelectToMarkup()
    {
        await NavigateToScenarioAsync(BindCasesUrl);
        var target = Page.Locator("#select-markup-box");
        var selectedOption = target.Locator("option:checked");
        var boundValue = Page.Locator("#select-markup-box-value");
        await Expect(selectedOption).ToHaveTextAsync("Second choice");
        await Expect(boundValue).ToHaveTextAsync("Second");

        // Modify target; verify value is updated
        await target.SelectOptionAsync(new SelectOptionValue { Label = "Third choice" });
        await Expect(boundValue).ToHaveTextAsync("Third");

        // Verify we can select options whose value is empty (https://github.com/dotnet/aspnetcore/issues/17735)
        await target.SelectOptionAsync(new SelectOptionValue { Label = "Empty value" });
        await Expect(boundValue).ToHaveTextAsync("");
        await Expect(selectedOption).ToHaveTextAsync("Empty value");
    }

    [TestMethod]
    public Task CanBindTextboxInt()
        => CanBindTextboxWithLeadingZerosAsync("textbox-int");

    [TestMethod]
    public Task CanBindTextboxNullableInt()
        => CanBindNullableTextboxAsync("textbox-nullable-int", ("-42", "-42"), ("42", "42"));

    [TestMethod]
    public async Task CanBindTextboxLong()
    {
        var bindCase = await GoToBindCaseAsync("textbox-long");
        await ExpectValuesAsync(bindCase, "3000000000");

        // Clear target; value resets to zero
        await ChangeAsync(bindCase.Target, "");
        await ExpectValuesAsync(bindCase, "0");

        await ChangeAsync(bindCase.Target, "-3000000000");
        await ExpectValuesAsync(bindCase, "-3000000000");
    }

    [TestMethod]
    public Task CanBindTextboxNullableLong()
        => CanBindNullableTextboxAsync("textbox-nullable-long", ("3000000000", "3000000000"), ("-3000000000", "-3000000000"));

    [TestMethod]
    public Task CanBindTextboxShort()
        => CanBindTextboxWithLeadingZerosAsync("textbox-short");

    [TestMethod]
    public Task CanBindTextboxNullableShort()
        => CanBindNullableTextboxAsync("textbox-nullable-short", ("-42", "-42"), ("42", "42"));

    [TestMethod]
    public async Task CanBindTextboxFloat()
    {
        var bindCase = await GoToBindCaseAsync("textbox-float");
        await ExpectValuesAsync(bindCase, "3.141");

        // Clear target; value resets to zero
        await ChangeAsync(bindCase.Target, "");
        await ExpectValuesAsync(bindCase, "0");

        await ChangeAsync(bindCase.Target, "-3.141");
        await ExpectValuesAsync(bindCase, "-3.141");
    }

    [TestMethod]
    public Task CanBindTextboxNullableFloat()
        => CanBindNullableTextboxAsync("textbox-nullable-float", ("3.141", "3.141"), ("-3.141", "-3.141"));

    [TestMethod]
    public async Task CanBindTextboxDouble()
    {
        var bindCase = await GoToBindCaseAsync("textbox-double");
        await ExpectValuesAsync(bindCase, "3.14159265359");

        // Clear target; value resets to default
        await ChangeAsync(bindCase.Target, "");
        await ExpectValuesAsync(bindCase, "0");

        await ChangeAsync(bindCase.Target, "-3.14159265359");
        await ExpectBoundValueAsync(bindCase, "-3.14159265359");

        // Double shouldn't preserve trailing zeros
        await ChangeAsync(bindCase.Target, "0.010");
        await ExpectValuesAsync(bindCase, "0.01");
    }

    [TestMethod]
    public Task CanBindTextboxNullableDouble()
        => CanBindNullableTextboxAsync(
            "textbox-nullable-double",
            ("3.14159265359", "3.14159265359"),
            ("-3.14159265359", "-3.14159265359"),
            // Double shouldn't preserve trailing zeros
            ("0.010", "0.01"));

    [TestMethod]
    public async Task CanBindTextboxDecimal()
    {
        var bindCase = await GoToBindCaseAsync("textbox-decimal");
        await ExpectValuesAsync(bindCase, "0.0000000000000000000000000001");

        // Clear textbox; value updates to zero because that's the default
        await ChangeAsync(bindCase.Target, "");
        await ExpectValuesAsync(bindCase, "0");

        // Decimal should preserve trailing zeros
        await ChangeAsync(bindCase.Target, "0.010");
        await ExpectBoundValueAsync(bindCase, "0.010");
    }

    [TestMethod]
    public Task CanBindTextboxNullableDecimal()
        => CanBindNullableTextboxAsync(
            "textbox-nullable-decimal",
            ("0.0000000000000000000000000001", "0.0000000000000000000000000001"),
            // Decimal should preserve trailing zeros
            ("0.010", "0.010"));

    // This tests what happens you put invalid (unconvertable) input in. This is separate from the
    // other tests because it requires type="text" - the other tests use type="number"
    [TestMethod]
    public Task CanBindTextbox_Decimal_InvalidInput()
        => CanBindDecimalTextboxWithInvalidInputAsync("textbox-decimal-invalid", "0.0000000000000000000000000001");

    // This tests what happens you put invalid (unconvertable) input in. This is separate from the
    // other tests because it requires type="text" - the other tests use type="number"
    [TestMethod]
    public Task CanBindTextbox_NullableDecimal_InvalidInput()
        => CanBindDecimalTextboxWithInvalidInputAsync("textbox-nullable-decimal-invalid", "");

    [TestMethod]
    public async Task CanBindTextboxGenericInt()
    {
        var bindCase = await GoToBindCaseAsync("textbox-generic-int");
        await ExpectValuesAsync(bindCase, "-42");

        // Clear target; value resets to zero
        await ChangeAsync(bindCase.Target, "");
        await ExpectValuesAsync(bindCase, "0");

        await ChangeAsync(bindCase.Target, "42");
        await ExpectBoundValueAsync(bindCase, "42");
    }

    [TestMethod]
    public async Task CanBindTextboxGenericGuid()
    {
        var empty = Guid.Empty.ToString();
        var bindCase = await GoToBindCaseAsync("textbox-generic-guid");
        await ExpectValuesAsync(bindCase, empty);

        // Clear target; the value doesn't change. The component binds without @bind, so the field doesn't show the value
        // again, and the test waits for the fence instead.
        await ChangeAsync(bindCase.Target, "");
        await FenceAsync();
        await ExpectBoundValueAsync(bindCase, empty);

        var newValue = Guid.NewGuid().ToString();
        await ChangeAsync(bindCase.Target, newValue);
        await ExpectBoundValueAsync(bindCase, newValue);
    }

    [TestMethod]
    public Task CanBindTextboxDateTime()
        => CanBindTextboxPreservedWhenClearedAsync(
            "textbox-datetime",
            Format(new DateTime(1985, 3, 4)),
            "01/02/2000 00:00:00",
            Format(new DateTime(2000, 1, 2)));

    [TestMethod]
    public Task CanBindTextboxNullableDateTime()
        => CanBindNullableTextboxAsync("textbox-nullable-datetime", ("01/02/2000 00:00:00", Format(new DateTime(2000, 1, 2))));

    [TestMethod]
    public Task CanBindTextboxDateTimeOffset()
        => CanBindTextboxPreservedWhenClearedAsync(
            "textbox-datetimeoffset",
            Format(new DateTimeOffset(new DateTime(1985, 3, 4), TimeSpan.FromHours(8))),
            "01/02/2000 00:00:00 +08:00",
            Format(new DateTimeOffset(new DateTime(2000, 1, 2), TimeSpan.FromHours(8))));

    [TestMethod]
    public Task CanBindTextboxNullableDateTimeOffset()
        => CanBindNullableTextboxAsync(
            "textbox-nullable-datetimeoffset",
            ("01/02/2000 00:00:00 +08:00", Format(new DateTimeOffset(new DateTime(2000, 1, 2), TimeSpan.FromHours(8)))));

    [TestMethod]
    public Task CanBindTextboxDateOnly()
        => CanBindTextboxPreservedWhenClearedAsync(
            "textbox-dateonly",
            Format(new DateOnly(1985, 3, 4)),
            "01/02/2000",
            Format(new DateOnly(2000, 1, 2)));

    [TestMethod]
    public Task CanBindTextboxNullableDateOnly()
        => CanBindNullableTextboxAsync("textbox-nullable-dateonly", ("01/02/2000", Format(new DateOnly(2000, 1, 2))));

    [TestMethod]
    public Task CanBindTextboxTimeOnly()
        => CanBindTextboxPreservedWhenClearedAsync("textbox-timeonly", Format(new TimeOnly(8, 5)), "10:42", Format(new TimeOnly(10, 42)));

    [TestMethod]
    public Task CanBindTextboxNullableTimeOnly()
        => CanBindNullableTextboxAsync("textbox-nullable-timeonly", ("08:05", Format(new TimeOnly(8, 5))));

    [TestMethod]
    public Task CanBindTextboxDateTimeWithFormat()
        => CanBindFormattedTextboxPreservedWhenClearedAsync(
            "textbox-datetime-format",
            "03-04",
            Text(Format(new DateTime(1985, 3, 4))),
            "01-02",
            Text(Format(new DateTime(CurrentYear, 1, 2))));

    [TestMethod]
    public Task CanBindTextboxNullableDateTimeWithFormat()
        => CanBindNullableTextboxAsync("textbox-nullable-datetime-format", ("01-02", Format(new DateTime(CurrentYear, 1, 2))));

    // The app parses a date without an offset in the local time zone where it runs, so the tests accept any offset for it,
    // as the Selenium tests compared only the date and time.
    [TestMethod]
    public Task CanBindTextboxDateTimeOffsetWithFormat()
        => CanBindFormattedTextboxPreservedWhenClearedAsync(
            "textbox-datetimeoffset-format",
            "03-04",
            Text(Format(new DateTimeOffset(new DateTime(1985, 3, 4), TimeSpan.FromHours(8)))),
            "01-02",
            WithAnyOffset(new DateTime(CurrentYear, 1, 2)));

    // The Selenium test used the field without a format (textbox-nullable-datetimeoffset), which parses "01-02" too. The
    // migrated test keeps the field, so the scenario's textbox-nullable-datetimeoffset-format stays untested.
    [TestMethod]
    public async Task CanBindTextboxNullableDateTimeOffsetWithFormat()
    {
        var bindCase = await GoToBindCaseAsync("textbox-nullable-datetimeoffset");
        await ExpectValuesAsync(bindCase, "");

        await ChangeAsync(bindCase.Target, "01-02");
        await ExpectBoundValueAsync(bindCase, WithAnyOffset(new DateTime(CurrentYear, 1, 2)));

        await ChangeAsync(bindCase.Target, "");
        await ExpectBoundValueAsync(bindCase, "");
    }

    [TestMethod]
    public Task CanBindTextboxDateOnlyWithFormat()
        => CanBindFormattedTextboxPreservedWhenClearedAsync(
            "textbox-dateonly-format",
            "03-04",
            Text(Format(new DateOnly(1985, 3, 4))),
            "01-02",
            Text(Format(new DateOnly(CurrentYear, 1, 2))));

    [TestMethod]
    public Task CanBindTextboxNullableDateOnlyWithFormat()
        => CanBindNullableTextboxAsync("textbox-nullable-dateonly-format", ("01-02", Format(new DateOnly(CurrentYear, 1, 2))));

    [TestMethod]
    public Task CanBindTextboxTimeOnlyWithFormat()
        => CanBindFormattedTextboxPreservedWhenClearedAsync(
            "textbox-timeonly-format",
            "08:05:00",
            Text(Format(new TimeOnly(8, 5))),
            "10:42:00",
            Text(Format(new TimeOnly(10, 42))));

    [TestMethod]
    public Task CanBindTextboxNullableTimeOnlyWithFormat()
        => CanBindNullableTextboxAsync("textbox-nullable-timeonly-format", ("08:05:00", Format(new TimeOnly(8, 5))));

    [TestMethod]
    public Task CanBindTextboxNullableDateTime_InvalidValue()
        => CanBindTextboxWithInvalidValueAsync(
            "textbox-nullable-datetime-invalid",
            initialTarget: "",
            initialValue: Text(""),
            ("01/02/2000 00:00:00", Text(Format(new DateTime(2000, 1, 2)))),
            invalidInput: "05/06X",
            ("05/06", Text(Format(new DateTime(CurrentYear, 5, 6)))));

    [TestMethod]
    public Task CanBindTextboxDateTimeOffset_InvalidValue()
        => CanBindTextboxWithInvalidValueAsync(
            "textbox-datetimeoffset-invalid",
            initialTarget: Text(Format(new DateTimeOffset(new DateTime(1985, 3, 4), TimeSpan.FromHours(8)))),
            initialValue: Text(Format(new DateTimeOffset(new DateTime(1985, 3, 4), TimeSpan.FromHours(8)))),
            ("01/02/2000 00:00:00", WithAnyOffset(new DateTime(2000, 1, 2))),
            invalidInput: "05/06X",
            ("05/06", WithAnyOffset(new DateTime(CurrentYear, 5, 6))));

    [TestMethod]
    public Task CanBindTextboxDateTimeWithFormat_InvalidValue()
        => CanBindTextboxWithInvalidValueAsync(
            "textbox-datetime-format-invalid",
            initialTarget: Text("03-04"),
            initialValue: Text(Format(new DateTime(1985, 3, 4))),
            validChange: null,
            invalidInput: "05/06",
            ("05-06", Text(Format(new DateTime(CurrentYear, 5, 6)))));

    // The field has a format of its own, so it shows the input of the last valid change again, not the displayed value.
    [TestMethod]
    public async Task CanBindTextboxNullableDateTimeOffsetWithFormat_InvalidValue()
    {
        var bindCase = await GoToBindCaseAsync("textbox-nullable-datetimeoffset-format-invalid");
        await ExpectValuesAsync(bindCase, "");

        await ChangeAsync(bindCase.Target, "01-02");
        await ExpectBoundValueAsync(bindCase, WithAnyOffset(new DateTime(CurrentYear, 1, 2)));

        // Modify target to something invalid - the invalid change is reverted back to the last valid value
        await bindCase.Target.FillAsync("05/06");
        await Expect(bindCase.Target).ToHaveValueAsync("05/06");
        await bindCase.Target.PressAsync("Tab");
        await Expect(bindCase.Target).ToHaveValueAsync("01-02");
        await ExpectBoundValueAsync(bindCase, WithAnyOffset(new DateTime(CurrentYear, 1, 2)));

        // Now change it to something valid
        await ChangeAsync(bindCase.Target, "05-06");
        await ExpectBoundValueAsync(bindCase, WithAnyOffset(new DateTime(CurrentYear, 5, 6)));
    }

    [TestMethod]
    public Task CanBindTextboxNullableDateOnly_InvalidValue()
        => CanBindTextboxWithInvalidValueAsync(
            "textbox-nullable-dateonly-invalid",
            initialTarget: "",
            initialValue: Text(""),
            ("01/02/2000", Text(Format(new DateOnly(2000, 1, 2)))),
            invalidInput: "05/06X",
            ("05/06", Text(Format(new DateOnly(CurrentYear, 5, 6)))));

    [TestMethod]
    public Task CanBindTextboxDateOnlyWithFormat_InvalidValue()
        => CanBindTextboxWithInvalidValueAsync(
            "textbox-dateonly-format-invalid",
            initialTarget: Text("03-04"),
            initialValue: Text(Format(new DateOnly(1985, 3, 4))),
            validChange: null,
            invalidInput: "05/06",
            ("05-06", Text(Format(new DateOnly(CurrentYear, 5, 6)))));

    [TestMethod]
    public Task CanBindTextboxNullableTimeOnly_InvalidValue()
        => CanBindTextboxWithInvalidValueAsync(
            "textbox-nullable-timeonly-invalid",
            initialTarget: "",
            initialValue: Text(""),
            ("08:05:00", Text(Format(new TimeOnly(8, 5)))),
            invalidInput: "10:42:00X",
            ("10:42:00", Text(Format(new TimeOnly(10, 42)))));

    [TestMethod]
    public Task CanBindTextboxTimeOnlyWithFormat_InvalidValue()
        => CanBindTextboxWithInvalidValueAsync(
            "textbox-timeonly-format-invalid",
            initialTarget: Text("08:05:00"),
            initialValue: Text(Format(new TimeOnly(8, 5))),
            validChange: null,
            invalidInput: "10:42",
            ("10:42:00", Text(Format(new TimeOnly(10, 42)))));

    // Date and time fields: Playwright's FillAsync sets the value and dispatches input and change, like the Selenium
    // tests' script. It requires the value in the browser's normalized format, so 2000-01-02T04:05:00 is 2000-01-02T04:05,
    // which is also the value that the browser gave the app for it. The fields show the browser's normalized values too.
    [TestMethod]
    public Task CanBindDateTimeLocalTextboxDateTime()
        => CanBindDateFieldPreservedWhenClearedAsync(
            "datetime-local-textbox-datetime",
            "1985-03-04T00:00",
            Format(new DateTime(1985, 3, 4)),
            "2000-01-02T04:05:06",
            Format(new DateTime(2000, 1, 2, 4, 5, 6)));

    [TestMethod]
    public Task CanBindDateTimeLocalTextboxNullableDateTime()
        => CanBindNullableDateFieldAsync(
            "datetime-local-textbox-nullable-datetime",
            "2000-01-02T04:05:06",
            Format(new DateTime(2000, 1, 2, 4, 5, 6)));

    [TestMethod]
    public Task CanBindDateTimeLocalTextboxDateOnly()
        => CanBindDateFieldPreservedWhenClearedAsync(
            "datetime-local-textbox-dateonly",
            "1985-03-04T00:00",
            Format(new DateOnly(1985, 3, 4)),
            "2000-01-02T04:05:06",
            Format(new DateOnly(2000, 1, 2)));

    [TestMethod]
    public Task CanBindDateTimeLocalTextboxNullableDateOnly()
        => CanBindNullableDateFieldAsync(
            "datetime-local-textbox-nullable-dateonly",
            "2000-01-02T04:05:06",
            Format(new DateOnly(2000, 1, 2)));

    [TestMethod]
    public Task CanBindDateTimeLocalTextboxTimeOnly()
        => CanBindDateFieldPreservedWhenClearedAsync(
            "datetime-local-textbox-timeonly",
            "0001-01-01T08:05",
            Format(new TimeOnly(8, 5)),
            "2000-01-02T04:05",
            Format(new TimeOnly(4, 5)));

    [TestMethod]
    public Task CanBindDateTimeLocalTextboxNullableTimeOnly()
        => CanBindNullableDateFieldAsync("datetime-local-textbox-nullable-timeonly", "2000-01-02T04:05", Format(new TimeOnly(4, 5)));

    // The month field shows the 1st of the month, and the value stays the same until it changes.
    [TestMethod]
    public Task CanBindMonthTextboxDateTime()
        => CanBindDateFieldPreservedWhenClearedAsync(
            "month-textbox-datetime",
            "1985-03",
            Format(new DateTime(1985, 3, 4)),
            "2000-02",
            Format(new DateTime(2000, 2, 1)));

    [TestMethod]
    public Task CanBindMonthTextboxNullableDateTime()
        => CanBindNullableDateFieldAsync("month-textbox-nullable-datetime", "2000-02", Format(new DateTime(2000, 2, 1)));

    // The month field shows the 1st of the month, and the value stays the same until it changes.
    [TestMethod]
    public Task CanBindMonthTextboxDateOnly()
        => CanBindDateFieldPreservedWhenClearedAsync(
            "month-textbox-dateonly",
            "1985-03",
            Format(new DateOnly(1985, 3, 4)),
            "2000-02",
            Format(new DateOnly(2000, 2, 1)));

    [TestMethod]
    public Task CanBindMonthTextboxNullableDateOnly()
        => CanBindNullableDateFieldAsync("month-textbox-nullable-dateonly", "2000-02", Format(new DateOnly(2000, 2, 1)));

    // A time field bound to a DateTime keeps the date of today, from the app's clock.
    [TestMethod]
    public Task CanBindTimeTextboxDateTime()
        => CanBindDateFieldPreservedWhenClearedAsync(
            "time-textbox-datetime",
            "08:05",
            Format(DateTime.Today.Add(new TimeSpan(8, 5, 0))),
            "04:05",
            Format(DateTime.Today.Add(new TimeSpan(4, 5, 0))));

    [TestMethod]
    public Task CanBindTimeTextboxNullableDateTime()
        => CanBindNullableDateFieldAsync("time-textbox-nullable-datetime", "05:06", Format(DateTime.Today.Add(new TimeSpan(5, 6, 0))));

    [TestMethod]
    public Task CanBindTimeTextboxTimeOnly()
        => CanBindDateFieldPreservedWhenClearedAsync(
            "time-textbox-timeonly",
            "08:05",
            Format(new TimeOnly(8, 5)),
            "04:05",
            Format(new TimeOnly(4, 5)));

    [TestMethod]
    public Task CanBindTimeTextboxNullableTimeOnly()
        => CanBindNullableDateFieldAsync("time-textbox-nullable-timeonly", "05:06", Format(new TimeOnly(5, 6)));

    [TestMethod]
    public Task CanBindTimeStepTextboxDateTime()
        => CanBindDateFieldPreservedWhenClearedAsync(
            "time-step-textbox-datetime",
            "08:05:30",
            Format(DateTime.Today.Add(new TimeSpan(8, 5, 30))),
            "04:05:06",
            Format(DateTime.Today.Add(new TimeSpan(4, 5, 6))));

    [TestMethod]
    public Task CanBindTimeStepTextboxNullableDateTime()
        => CanBindNullableDateFieldAsync("time-step-textbox-nullable-datetime", "05:06", Format(DateTime.Today.Add(new TimeSpan(5, 6, 0))));

    // The page shows the TimeOnly values in the long time format, and the read-only field in HH:mm:ss.
    [TestMethod]
    public async Task CanBindTimeStepTextboxTimeOnly()
    {
        var bindCase = await GoToBindCaseAsync("time-step-textbox-timeonly");
        await ExpectTimeStepValuesAsync(bindCase, "08:05:30", new TimeOnly(8, 5, 30));

        // Non-nullable TimeOnly preserved when the field is cleared
        await bindCase.Target.FillAsync("");
        await ExpectTimeStepValuesAsync(bindCase, "08:05:30", new TimeOnly(8, 5, 30));

        await bindCase.Target.FillAsync("04:05:06");
        await ExpectTimeStepValuesAsync(bindCase, "04:05:06", new TimeOnly(4, 5, 6));
    }

    // The page shows the TimeOnly values in the long time format, and the read-only field in HH:mm:ss.
    [TestMethod]
    public async Task CanBindTimeStepTextboxNullableTimeOnly()
    {
        var bindCase = await GoToBindCaseAsync("time-step-textbox-nullable-timeonly");
        await ExpectValuesAsync(bindCase, "");

        await bindCase.Target.FillAsync("05:06");
        await ExpectTimeStepValuesAsync(bindCase, "05:06", new TimeOnly(5, 6));

        await bindCase.Target.FillAsync("");
        await ExpectValuesAsync(bindCase, "");
    }

    // Unlike the other step tests, the field has no step attribute, so its step is 60 seconds, and the framework strips
    // the seconds of the bound value from the field's value (otherwise the browser reports it as invalid, #41731).
    [TestMethod]
    public Task CanBindDateTimeLocalDefaultStepTextboxDateTime()
        => CanBindDefaultStepFieldAsync(
            "datetime-local-default-step-textbox-datetime",
            DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T08:05",
            Format(DateTime.Today.Add(new TimeSpan(8, 5, 30))),
            "2000-01-02T04:05",
            Format(new DateTime(2000, 1, 2, 4, 5, 0)));

    // Unlike the other step tests, the field has no step attribute, so its step is 60 seconds, and the framework strips
    // the seconds of the bound value from the field's value.
    [TestMethod]
    public Task CanBindTimeDefaultStepTextboxDateTime()
        => CanBindDefaultStepFieldAsync(
            "time-default-step-textbox-datetime",
            "08:05",
            Format(DateTime.Today.Add(new TimeSpan(8, 5, 30))),
            "04:05",
            Format(DateTime.Today.Add(new TimeSpan(4, 5, 0))));

    // Unlike the other step tests, the field has no step attribute, so its step is 60 seconds, and the framework strips
    // the seconds of the bound value from the field's value (otherwise the browser reports it as invalid, #41731).
    [TestMethod]
    public Task CanBindTimeDefaultStepTextboxTimeOnly()
        => CanBindDefaultStepFieldAsync(
            "time-default-step-textbox-timeonly",
            "08:05",
            LongTime(new TimeOnly(8, 5, 30)),
            "04:05",
            LongTime(new TimeOnly(4, 5, 0)));

    private async Task CanBindInitiallyPopulatedTextboxAsync(string id)
    {
        var bindCase = await GoToBindCaseAsync(id);
        await ExpectValuesAsync(bindCase, "Hello");

        await ChangeAsync(bindCase.Target, "Changed value");
        await ExpectBoundValueAsync(bindCase, "Changed value");

        // Remove the value altogether
        await Page.Locator($"#{id}-setnull").ClickAsync();
        await ExpectValuesAsync(bindCase, "");
    }

    private async Task CanBindCheckboxAsync(string id, bool initiallyChecked, string initialValue)
    {
        await NavigateToScenarioAsync(BindCasesUrl);
        var target = Page.Locator($"#{id}");
        var boundValue = Page.Locator($"#{id}-value");
        await Expect(target).ToBeCheckedAsync(new() { Checked = initiallyChecked });
        await Expect(boundValue).ToHaveTextAsync(initialValue);

        // Modify target; verify value is updated
        await target.ClickAsync();
        await Expect(target).ToBeCheckedAsync(new() { Checked = !initiallyChecked });
        await Expect(boundValue).ToHaveTextAsync((!initiallyChecked).ToString());

        // Modify data; verify checkbox is updated
        await Page.Locator($"#{id}-invert").ClickAsync();
        await Expect(target).ToBeCheckedAsync(new() { Checked = initiallyChecked });
        await Expect(boundValue).ToHaveTextAsync(initiallyChecked.ToString());
    }

    // Leading zeros are not preserved.
    private async Task CanBindTextboxWithLeadingZerosAsync(string id)
    {
        var bindCase = await GoToBindCaseAsync(id);
        await ExpectValuesAsync(bindCase, "-42");

        // Clear target; value resets to zero
        await ChangeAsync(bindCase.Target, "");
        await ExpectValuesAsync(bindCase, "0");

        await FocusAtEndAsync(bindCase.Target);
        await Page.Keyboard.TypeAsync("42");
        await Expect(bindCase.Target).ToHaveValueAsync("042");
        await Page.Keyboard.PressAsync("Tab");
        await ExpectValuesAsync(bindCase, "42");
    }

    // A nullable value starts empty, takes each value, and becomes empty again when the field is cleared. (The Selenium
    // tests also cleared the empty field first, which changes nothing.)
    private async Task CanBindNullableTextboxAsync(string id, params (string Input, string Expected)[] changes)
    {
        var bindCase = await GoToBindCaseAsync(id);
        await ExpectValuesAsync(bindCase, "");

        foreach (var (input, expected) in changes)
        {
            await ChangeAsync(bindCase.Target, input);
            await ExpectBoundValueAsync(bindCase, expected);
        }

        await ChangeAsync(bindCase.Target, "");
        await ExpectBoundValueAsync(bindCase, "");
    }

    // An invalid change reverts to the last valid value; then the field keeps working.
    private async Task CanBindDecimalTextboxWithInvalidInputAsync(string id, string initialValue)
    {
        var bindCase = await GoToBindCaseAsync(id);
        await ExpectValuesAsync(bindCase, initialValue);

        await ChangeAsync(bindCase.Target, "0.01");
        await ExpectBoundValueAsync(bindCase, "0.01");

        // Modify target to something invalid - the invalid change is reverted back to the last valid value
        await FocusAtEndAsync(bindCase.Target);
        await Page.Keyboard.TypeAsync("2A");
        await Expect(bindCase.Target).ToHaveValueAsync("0.012A");
        await Page.Keyboard.PressAsync("Tab");
        await ExpectValuesAsync(bindCase, "0.01");

        // Continue editing with valid inputs
        await FocusAtEndAsync(bindCase.Target);
        await Page.Keyboard.PressAsync("Backspace");
        await Page.Keyboard.TypeAsync("2");
        await Page.Keyboard.PressAsync("Tab");
        await ExpectBoundValueAsync(bindCase, "0.02");
    }

    // A non-nullable value doesn't change when the field is cleared: the field shows it again once the app has handled
    // the change.
    private async Task CanBindTextboxPreservedWhenClearedAsync(string id, string initialValue, string input, string expected)
    {
        var bindCase = await GoToBindCaseAsync(id);
        await ExpectValuesAsync(bindCase, initialValue);

        await ChangeAsync(bindCase.Target, "");
        await ExpectValuesAsync(bindCase, initialValue);

        await ChangeAsync(bindCase.Target, input);
        await ExpectBoundValueAsync(bindCase, expected);
    }

    // Like CanBindTextboxPreservedWhenClearedAsync, for a field with a format of its own.
    private async Task CanBindFormattedTextboxPreservedWhenClearedAsync(
        string id,
        string initialTarget,
        Regex initialValue,
        string input,
        Regex expected)
    {
        var bindCase = await GoToBindCaseAsync(id);
        await Expect(bindCase.Target).ToHaveValueAsync(initialTarget);
        await ExpectBoundValueAsync(bindCase, initialValue);

        await ChangeAsync(bindCase.Target, "");
        await Expect(bindCase.Target).ToHaveValueAsync(initialTarget);
        await ExpectBoundValueAsync(bindCase, initialValue);

        await ChangeAsync(bindCase.Target, input);
        await ExpectBoundValueAsync(bindCase, expected);
    }

    // An optional valid change, then an invalid change, which the field reverts to the last valid value, then a valid
    // change. After a valid change, a field without a format of its own shows the displayed value.
    private async Task CanBindTextboxWithInvalidValueAsync(
        string id,
        Regex initialTarget,
        Regex initialValue,
        (string Input, Regex Expected)? validChange,
        string invalidInput,
        (string Input, Regex Expected) lastChange)
    {
        var bindCase = await GoToBindCaseAsync(id);
        await Expect(bindCase.Target).ToHaveValueAsync(initialTarget);
        await ExpectBoundValueAsync(bindCase, initialValue);

        var lastValidTarget = initialTarget;
        var lastValidValue = initialValue;
        if (validChange is var (input, expected))
        {
            await ChangeAsync(bindCase.Target, input);
            await ExpectBoundValueAsync(bindCase, expected);
            lastValidTarget = lastValidValue = expected;
        }

        // Modify target to something invalid - the invalid change is reverted back to the last valid value
        await bindCase.Target.FillAsync(invalidInput);
        await Expect(bindCase.Target).ToHaveValueAsync(invalidInput);
        await bindCase.Target.PressAsync("Tab");
        await Expect(bindCase.Target).ToHaveValueAsync(lastValidTarget);
        await ExpectBoundValueAsync(bindCase, lastValidValue);

        // Now change it to something valid
        await ChangeAsync(bindCase.Target, lastChange.Input);
        await ExpectBoundValueAsync(bindCase, lastChange.Expected);
    }

    private Task CanBindTextboxWithInvalidValueAsync(
        string id,
        string initialTarget,
        Regex initialValue,
        (string Input, Regex Expected)? validChange,
        string invalidInput,
        (string Input, Regex Expected) lastChange)
        => CanBindTextboxWithInvalidValueAsync(id, Text(initialTarget), initialValue, validChange, invalidInput, lastChange);

    // A non-nullable value doesn't change when the field is cleared: the field shows it again once the app has handled
    // the change.
    private async Task CanBindDateFieldPreservedWhenClearedAsync(
        string id,
        string initialTarget,
        string initialValue,
        string input,
        string expected)
    {
        var bindCase = await GoToBindCaseAsync(id);
        await Expect(bindCase.Target).ToHaveValueAsync(initialTarget);
        await ExpectBoundValueAsync(bindCase, initialValue);

        await bindCase.Target.FillAsync("");
        await Expect(bindCase.Target).ToHaveValueAsync(initialTarget);
        await ExpectBoundValueAsync(bindCase, initialValue);

        await bindCase.Target.FillAsync(input);
        await ExpectBoundValueAsync(bindCase, expected);
    }

    private async Task CanBindNullableDateFieldAsync(string id, string input, string expected)
    {
        var bindCase = await GoToBindCaseAsync(id);
        await ExpectValuesAsync(bindCase, "");

        await bindCase.Target.FillAsync(input);
        await ExpectBoundValueAsync(bindCase, expected);

        await bindCase.Target.FillAsync("");
        await ExpectBoundValueAsync(bindCase, "");
    }

    // The default step fields have no read-only field bound to the same value.
    private async Task CanBindDefaultStepFieldAsync(string id, string initialTarget, string initialValue, string input, string expected)
    {
        await NavigateToScenarioAsync(BindCasesUrl);
        var target = Page.Locator($"#{id}");
        var boundValue = Page.Locator($"#{id}-value");
        await Expect(target).ToHaveValueAsync(initialTarget);
        await Expect(boundValue).ToHaveTextAsync(Text(initialValue));

        // Non-nullable value preserved when the field is cleared; the field shows it again without the seconds
        await target.FillAsync("");
        await Expect(target).ToHaveValueAsync(initialTarget);
        await Expect(boundValue).ToHaveTextAsync(Text(initialValue));

        await target.FillAsync(input);
        await Expect(boundValue).ToHaveTextAsync(Text(expected));
    }

    private async Task ExpectTimeStepValuesAsync(BindCase bindCase, string targetValue, TimeOnly value)
    {
        await Expect(bindCase.Target).ToHaveValueAsync(targetValue);
        await Expect(bindCase.Value).ToHaveTextAsync(Text(LongTime(value)));
        await Expect(bindCase.Mirror).ToHaveValueAsync(value.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
    }

    // A field bound to a value, the element that displays the value, and a read-only field bound to the same value.
    private sealed record BindCase(ILocator Target, ILocator Value, ILocator Mirror);

    private async Task<BindCase> GoToBindCaseAsync(string id)
    {
        await NavigateToScenarioAsync(BindCasesUrl);
        return new(Page.Locator($"#{id}"), Page.Locator($"#{id}-value"), Page.Locator($"#{id}-mirror"));
    }

    // Replaces the field's value and leaves the field, which commits the value with a change event. FillAsync alone
    // fires only input.
    private static async Task ChangeAsync(ILocator field, string value)
    {
        await field.FillAsync(value);
        await field.PressAsync("Tab");
    }

    // Focuses the field with the caret at the end, where Selenium typed. Playwright's PressAsync and
    // PressSequentiallyAsync on a field that isn't focused move the caret to the start.
    private async Task FocusAtEndAsync(ILocator field)
    {
        await field.FocusAsync();
        await Page.Keyboard.PressAsync("End");
    }

    // Clicks the scenario's fence without moving the focus (a real click would blur a field and fire change), and waits
    // until the app has handled it. The app handles the events of the page in order, so it has then also handled every
    // event that the page dispatched before, and rendered their changes.
    private async Task FenceAsync()
    {
        await Page.Locator("#bind-fence").DispatchEventAsync("click");
        await Expect(Page.Locator("#bind-fence-count")).ToHaveTextAsync("1");
    }

    // Expects the field, the displayed value, and the read-only field to show the same text.
    private async Task ExpectValuesAsync(BindCase bindCase, string expected)
    {
        await Expect(bindCase.Target).ToHaveValueAsync(Text(expected));
        await ExpectBoundValueAsync(bindCase, expected);
    }

    private Task ExpectBoundValueAsync(BindCase bindCase, string expected)
        => ExpectBoundValueAsync(bindCase, Text(expected));

    private async Task ExpectBoundValueAsync(BindCase bindCase, Regex expected)
    {
        await Expect(bindCase.Value).ToHaveTextAsync(expected);
        await Expect(bindCase.Mirror).ToHaveValueAsync(expected);
    }

    private static string Format(DateTime value) => value.ToString(Culture);

    private static string Format(DateTimeOffset value) => value.ToString(Culture);

    private static string Format(DateOnly value) => value.ToString(Culture);

    private static string Format(TimeOnly value) => value.ToString(Culture);

    // TimeOnly.ToLongTimeString, in the app's culture.
    private static string LongTime(TimeOnly value) => value.ToString("T", Culture);

    // Matches the text exactly, with any kind of space where it has a space: the app's .NET code and the test can use
    // different ICU data, whose formats differ in the kind of space, for example before AM and PM.
    private static Regex Text(string text) => new($"^{AnySpaces(text)}$");

    // A DateTimeOffset that the app parsed without an offset has the offset of the local time zone where the app's .NET
    // code runs.
    private static Regex WithAnyOffset(DateTime dateTime) => new($@"^{AnySpaces(Format(dateTime))}\s[+-]\d\d:\d\d$");

    private static string AnySpaces(string text) => string.Join(@"\s", Regex.Split(text, @"\s").Select(Regex.Escape));
}
