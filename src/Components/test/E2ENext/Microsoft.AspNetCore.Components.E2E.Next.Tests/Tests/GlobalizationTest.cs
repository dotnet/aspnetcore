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

// Binding numbers and dates in the culture of the app's .NET code, with the renderer of the run's configuration. Text
// fields use the culture's formats, and number and date fields use the browser's culture-invariant formats.
[UITest]
[RequiresInteractivity]
[ScenarioCulture(FromParameter = "culture")]
public partial class GlobalizationTest : ScenarioTest
{
    private static readonly DateTime InitialDate = new(1985, 3, 4);
    private static readonly DateTime NewDate = new(2000, 1, 2);

    [TestMethod]
    [DataRow("en-US")]
    [DataRow("fr-FR")]
    public async Task CanSetCultureAndParseCultureSensitiveNumbersAndDates(string culture)
    {
        var cultureInfo = await GoToBindCasesAsync(culture);

        await ExpectValueAsync("input_type_text_int", 42.ToString(cultureInfo));
        await ChangeAsync("input_type_text_int", 9000.ToString("0,000", cultureInfo));
        await ExpectValueAsync("input_type_text_int", 9000.ToString(cultureInfo));

        await ExpectValueAsync("input_type_text_decimal", 4.2m.ToString(cultureInfo));
        await ChangeAsync("input_type_text_decimal", 9000.42m.ToString("0,000.00", cultureInfo));
        await ExpectValueAsync("input_type_text_decimal", 9000.42m.ToString(cultureInfo));

        await ExpectValueAsync("input_type_text_datetime", InitialDate.ToString(cultureInfo));
        await ChangeAsync("input_type_text_datetime", NewDate.ToString(cultureInfo));
        await ExpectValueAsync("input_type_text_datetime", NewDate.ToString(cultureInfo));

        await ExpectValueAsync("input_type_text_datetimeoffset", WithAnyOffset(InitialDate.ToString(cultureInfo)));
        await ChangeAsync("input_type_text_datetimeoffset", new DateTimeOffset(NewDate).ToString(cultureInfo));
        await ExpectValueAsync("input_type_text_datetimeoffset", new DateTimeOffset(NewDate).ToString(cultureInfo));
    }

    [TestMethod]
    [DataRow("en-US")]
    [DataRow("fr-FR")]
    public async Task CanSetCultureAndParseCultureInvariantNumbersAndDatesWithInputFields(string culture)
    {
        var cultureInfo = await GoToBindCasesAsync(culture);

        await ExpectValueAsync("input_type_number_int", 42.ToString(cultureInfo), fieldValue: "42");
        await ChangeAsync("input_type_number_int", "9000");
        await ExpectValueAsync("input_type_number_int", 9000.ToString(cultureInfo), fieldValue: "9000");

        await ExpectValueAsync("input_type_number_decimal", 4.2m.ToString(cultureInfo), fieldValue: "4.2");
        await ChangeAsync("input_type_number_decimal", "9000.42");
        await ExpectValueAsync("input_type_number_decimal", 9000.42m.ToString(cultureInfo), fieldValue: "9000.42");

        // Typing in a date field depends on the browser's locale, so the test changes the value through a text field
        // bound to the same value.
        await ExpectDateAsync("input_type_date_datetime", InitialDate, InitialDate.ToString(cultureInfo));
        await ChangeAsync("input_type_date_datetime_extrainput", NewDate.ToString(cultureInfo));
        await ExpectDateAsync("input_type_date_datetime", NewDate, NewDate.ToString(cultureInfo));

        await ExpectDateAsync("input_type_date_datetimeoffset", InitialDate, WithAnyOffset(InitialDate.ToString(cultureInfo)));
        await ChangeAsync("input_type_date_datetimeoffset_extrainput", new DateTimeOffset(NewDate).ToString(cultureInfo));
        await ExpectDateAsync("input_type_date_datetimeoffset", NewDate, new DateTimeOffset(NewDate).ToString(cultureInfo));
    }

    [TestMethod]
    [DataRow("en-US")]
    [DataRow("fr-FR")]
    public async Task CanSetCultureAndParseCultureInvariantNumbersAndDatesWithFormComponents(string culture)
    {
        var cultureInfo = await GoToBindCasesAsync(culture);

        await ExpectValueAsync("inputnumber_int", 42.ToString(cultureInfo), fieldValue: "42");
        await ChangeAsync("inputnumber_int", "9000");
        await ExpectValueAsync("inputnumber_int", 9000.ToString(cultureInfo), fieldValue: "9000");

        await ExpectValueAsync("inputnumber_long", 4200.ToString(cultureInfo), fieldValue: "4200");
        await ChangeAsync("inputnumber_long", "90000000000");
        await ExpectValueAsync("inputnumber_long", 90000000000.ToString(cultureInfo), fieldValue: "90000000000");

        await ExpectValueAsync("inputnumber_short", 42.ToString(cultureInfo), fieldValue: "42");
        await ChangeAsync("inputnumber_short", "127");
        await ExpectValueAsync("inputnumber_short", 127.ToString(cultureInfo), fieldValue: "127");

        await ExpectValueAsync("inputnumber_decimal", 4.2m.ToString(cultureInfo), fieldValue: "4.2");
        await ChangeAsync("inputnumber_decimal", "9000.42");
        await ExpectValueAsync("inputnumber_decimal", 9000.42m.ToString(cultureInfo), fieldValue: "9000.42");

        await ExpectDateAsync("inputdate_datetime", InitialDate, InitialDate.ToString(cultureInfo));
        await ChangeAsync("inputdate_datetime_extrainput", NewDate.ToString(cultureInfo));
        await ExpectDateAsync("inputdate_datetime", NewDate, NewDate.ToString(cultureInfo));

        await ExpectDateAsync("inputdate_datetimeoffset", InitialDate, WithAnyOffset(InitialDate.ToString(cultureInfo)));
        await ChangeAsync("inputdate_datetimeoffset_extrainput", new DateTimeOffset(NewDate).ToString(cultureInfo));
        await ExpectDateAsync("inputdate_datetimeoffset", NewDate, new DateTimeOffset(NewDate).ToString(cultureInfo));
    }

    private async Task<CultureInfo> GoToBindCasesAsync(string culture)
    {
        await NavigateToScenarioAsync("globalization/bind-cases");
        await Expect(Page.Locator("#culture-name-display")).ToHaveTextAsync($"Culture is: {culture}");
        return CultureInfo.GetCultureInfo(culture);
    }

    // Changes a bound field. The browser can't type every space that a culture's formats use, so the test types ordinary
    // spaces, which .NET accepts in their place.
    private async Task ChangeAsync(string id, string value)
    {
        var field = Page.Locator($"#{id}");
        await field.FillAsync(Regex.Replace(value, @"\s", " "));
        await field.DispatchEventAsync("change");
    }

    // Expects the bound value, which the page shows next to the field in the app's culture, and optionally the field's
    // own value.
    private Task ExpectValueAsync(string id, string displayed, string? fieldValue = null)
        => ExpectValueAsync(id, WithAnySpaces(displayed), fieldValue);

    private async Task ExpectValueAsync(string id, Regex displayed, string? fieldValue = null)
    {
        await Expect(Page.Locator($"#{id}_value")).ToHaveTextAsync(displayed);
        if (fieldValue is not null)
        {
            await Expect(Page.Locator($"#{id}")).ToHaveValueAsync(fieldValue);
        }
    }

    // A date field's value has the browser's culture-invariant format.
    private Task ExpectDateAsync(string id, DateTime date, string displayed)
        => ExpectDateAsync(id, date, WithAnySpaces(displayed));

    private Task ExpectDateAsync(string id, DateTime date, Regex displayed)
        => ExpectValueAsync(id, displayed, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    // The app's .NET code and the test can use different ICU data, whose formats differ in the kind of space, for example
    // before AM and PM.
    private static Regex WithAnySpaces(string text) => new($"^{AnySpaces(text)}$");

    // The scenario's initial DateTimeOffset values have the offset of the local time zone where they render, which
    // differs between the app's process and the browser, unless both use UTC.
    private static Regex WithAnyOffset(string dateTime) => new($@"^{AnySpaces(dateTime)}\s[+-]\d\d:\d\d$");

    private static string AnySpaces(string text) => string.Join(@"\s", Regex.Split(text, @"\s").Select(Regex.Escape));
}