// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Client-side validation of EditForms in static SSR. The pages (in the Web App) emit a <blazor-client-validation-data>
// carrier per form, which blazor.web.js reads. Like the Selenium test, valid submits are canceled by a document-level
// bubble listener, so the page stays (the validation library cancels invalid submits in the capture phase).
[TestClass]
[RequiresStaticRendering]
public partial class ClientValidationTest : ScenarioTest
{
    private ILocator Summary => Page.Locator("ul[data-valmsg-summary]");

    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.ConfigureTestServices(LockedStreamingControl.Register);
        return Task.CompletedTask;
    }

    [TestMethod]
    public async Task BasicForm_InvalidSubmit_DisplaysErrors_ValidSubmit_Clears()
    {
        await GoToClientValidationPageAsync("basic-validation");

        // The message placeholders are present but hidden, so no empty message box shows before validation runs.
        var messageFields = new[] { "Form.Name", "Form.Email", "Form.Password", "Form.ConfirmPassword" };
        await Expect(Page.Locator("[data-valmsg-for]")).ToHaveCountAsync(messageFields.Length);
        foreach (var field in messageFields)
        {
            await Expect(FieldMessage(field)).ToHaveCSSAsync("display", "none");
        }

        await Expect(Summary).ToHaveCSSAsync("display", "none");

        // Empty submit: the three [Required] fields report errors.
        await Page.Locator("#submit").ClickAsync();
        await Expect(FieldMessage("Form.Name")).ToHaveTextAsync("Name is required.");
        await Expect(FieldMessage("Form.Email")).ToHaveTextAsync("Email is required.");
        await Expect(FieldMessage("Form.Password")).ToHaveTextAsync("Password is required.");

        // The summary is revealed and lists the same errors.
        await Expect(Summary).ToHaveCSSAsync("display", "block");
        var summaryItems = Summary.Locator("> li.validation-message");
        await Expect(summaryItems).ToHaveCountAsync(3);
        CollectionAssert.AreEquivalent(
            new[] { "Name is required.", "Email is required.", "Password is required." },
            (await summaryItems.AllInnerTextsAsync()).ToArray());
        await Expect(Summary).ToHaveClassAsync(new Regex(@"\bvalidation-summary-errors\b"));
        await Expect(Summary).Not.ToHaveClassAsync(new Regex(@"\bvalidation-summary-valid\b"));

        // Fire one non-required rule to test integration end-to-end.
        await Page.Locator("#name").FillAsync("Alice");
        await Page.Locator("#email").FillAsync("not-an-email");
        await Page.Locator("#password").FillAsync("longenoughpassword");
        await Page.Locator("#confirmpassword").FillAsync("longenoughpassword");
        await Page.Locator("#submit").ClickAsync();
        await Expect(FieldMessage("Form.Email")).ToHaveTextAsync("Email is not valid.");
        await Expect(FieldMessage("Form.Name")).ToHaveTextAsync("");
        await Expect(FieldMessage("Form.Password")).ToHaveTextAsync("");
        await Expect(FieldMessage("Form.ConfirmPassword")).ToHaveTextAsync("");

        // Fix the email and submit: all errors clear and the form reports valid.
        await Page.Locator("#email").FillAsync("alice@example.com");
        await Page.Locator("#submit").ClickAsync();
        await Expect(Page.Locator("#event-log")).ToHaveTextAsync("valid:true;errors:0");
        await Expect(FieldMessage("Form.Email")).ToHaveTextAsync("");
        var name = Page.Locator("#name");
        await Expect(name).ToHaveClassAsync(new Regex(@"\bmodified\b"));
        await Expect(name).ToHaveClassAsync(new Regex(@"\bvalid\b"));
        await Expect(name).Not.ToHaveClassAsync(new Regex(@"\binvalid\b"));
        foreach (var field in messageFields)
        {
            await Expect(FieldMessage(field)).ToHaveCSSAsync("display", "none");
        }

        await Expect(Summary).ToHaveCSSAsync("display", "none");
        await Expect(Summary.Locator("> li")).ToHaveCountAsync(0);
        await Expect(Summary).ToHaveClassAsync(new Regex(@"\bvalidation-summary-valid\b"));
        await Expect(Summary).Not.ToHaveClassAsync(new Regex(@"\bvalidation-summary-errors\b"));
    }

    [TestMethod]
    public async Task CarrierElement_IsRenderedInsideForm_WithExpectedJsonShape()
    {
        await GoToClientValidationPageAsync("basic-validation");

        var carrier = Page.Locator("form blazor-client-validation-data");
        await Expect(carrier).ToHaveCountAsync(1);
        using var document = JsonDocument.Parse(await carrier.GetAttributeAsync("data-rules") ?? "");
        var fields = document.RootElement.GetProperty("fields").EnumerateArray().ToList();

        // Exactly the four validatable fields on this page.
        CollectionAssert.AreEqual(
            new[] { "Form.ConfirmPassword", "Form.Email", "Form.Name", "Form.Password" },
            fields.Select(f => f.GetProperty("name").GetString()).OrderBy(n => n, StringComparer.Ordinal).ToArray());

        // The Email field carries exactly a 'required' and an 'email' rule.
        CollectionAssert.AreEqual(
            new[] { "email", "required" },
            fields.Single(f => f.GetProperty("name").GetString() == "Form.Email")
                .GetProperty("rules").EnumerateArray()
                .Select(r => r.GetProperty("name").GetString())
                .OrderBy(r => r, StringComparer.Ordinal)
                .ToArray());
    }

    // Enhanced navigation updates the page by DOM morphing, which reuses the carrier element (its connectedCallback
    // doesn't run again) and strips the novalidate attribute that JavaScript added.
    [TestMethod]
    public async Task EnhancedNavigation_FormToFormAndBack_EachValidatesOwnRules()
    {
        await GoToClientValidationPageAsync("enhanced-nav-a");

        await NavigateEnhancedAsync("#go-to-b", "Enhanced navigation form B");
        await Page.Locator("#submit").ClickAsync();
        await Expect(FieldMessage("Form.Beta")).ToHaveTextAsync("Beta is required.");

        // B -> A: the reused carrier's payload changes back to A's rules.
        await NavigateEnhancedAsync("#go-to-a", "Enhanced navigation form A");
        await Expect(Page.Locator("form[novalidate]")).ToHaveCountAsync(1);
        await Page.Locator("#submit").ClickAsync();
        await Expect(FieldMessage("Form.Alpha")).ToHaveTextAsync("Alpha is required.");
    }

    [TestMethod]
    public async Task EnhancedNavigation_FormToNoFormAndBack_RevalidatesForm()
    {
        await GoToClientValidationPageAsync("enhanced-nav-a");

        await NavigateEnhancedAsync("#go-to-noform", "Enhanced navigation no-form page");
        await Expect(Page.Locator("blazor-client-validation-data")).ToHaveCountAsync(0);

        // no-form -> A: the form must be registered again even though the service already exists.
        await NavigateEnhancedAsync("#go-to-a", "Enhanced navigation form A");
        await Expect(Page.Locator("form[novalidate]")).ToHaveCountAsync(1);
        await Page.Locator("#submit").ClickAsync();
        await Expect(FieldMessage("Form.Alpha")).ToHaveTextAsync("Alpha is required.");
    }

    [TestMethod]
    public async Task EnhancedNavigation_NoFormToForm_RegistersValidation()
    {
        await GoToClientValidationPageAsync("enhanced-nav-noform", expectTrackedForm: false, interceptSubmit: false);
        Assert.IsTrue(await Page.EvaluateAsync<bool>("() => typeof window.Blazor?.formValidation?.addValidator === 'function'"));

        await NavigateEnhancedAsync("#go-to-a", "Enhanced navigation form A");
        await Expect(Page.Locator("form[novalidate]")).ToHaveCountAsync(1);
        await InterceptSubmitAsync();
        await Page.Locator("#submit").ClickAsync();
        await Expect(FieldMessage("Form.Alpha")).ToHaveTextAsync("Alpha is required.");
    }

    [TestMethod]
    public async Task StreamingRendering_FormDeliveredViaStream_RegistersValidation()
    {
        // The form arrives in a streamed update, after the test releases the page.
        await Page.GotoAsync("forms/client-validation/streaming-validation", new() { WaitUntil = WaitUntilState.Commit });
        await GetServerLock(LockedStreamingControl.End).WaitUntilReachedAsync();
        await Page.WaitForBlazorStartedAsync();
        await Expect(Page.Locator("form")).ToHaveCountAsync(0);
        await GetServerLock(LockedStreamingControl.End).ReleaseAsync();
        await Expect(Page.Locator("form[novalidate]")).ToHaveCountAsync(1);
        await InterceptSubmitAsync();

        await Page.Locator("#submit").ClickAsync();

        await Expect(FieldMessage("Form.Gamma")).ToHaveTextAsync("Gamma is required.");
    }

    [TestMethod]
    public async Task MultipleForms_OnSamePage_ValidateIndependently()
    {
        await GoToClientValidationPageAsync("multiple-forms");

        await Page.Locator("#submit-a").ClickAsync();
        await Expect(Page.Locator("#form-a [data-valmsg-for='FormA.Name']")).ToHaveTextAsync("Name A is required.");
        await Expect(Page.Locator("#form-b [data-valmsg-for='FormB.Name']")).ToHaveTextAsync("");

        await Page.Locator("#submit-b").ClickAsync();
        await Expect(Page.Locator("#form-b [data-valmsg-for='FormB.Name']")).ToHaveTextAsync("Name B is required.");
    }

    [TestMethod]
    public async Task CustomValidator_RegisteredViaAddValidator_FiresFromEmittedRule()
    {
        await GoToClientValidationPageAsync("custom-validator");
        await Page.WaitForFunctionAsync("() => typeof window.registerCustomValidator === 'function'");
        await Page.EvaluateAsync("() => registerCustomValidator()");

        await Page.Locator("#code").FillAsync("XYZ-123");
        await Page.Locator("#submit").ClickAsync();
        await Expect(FieldMessage("Form.Code")).ToHaveTextAsync("Code must start with 'ABC-'.");

        await Page.Locator("#code").FillAsync("ABC-123");
        await Page.Locator("#submit").ClickAsync();
        await Expect(FieldMessage("Form.Code")).ToHaveTextAsync("");
    }

    [TestMethod]
    public async Task DisableClientValidationTrue_EmitsNoCarrier()
    {
        await GoToClientValidationPageAsync("basic-validation?disable-client-validation=true", expectTrackedForm: false);
        await Expect(Page.Locator("blazor-client-validation-data")).ToHaveCountAsync(0);
        await Expect(Page.Locator("form[novalidate]")).ToHaveCountAsync(0);
    }

    // The server localizes the display names and messages for the request's culture into the form's carrier, so the
    // browser shows them without a round trip. One request's culture doesn't leak into the next.
    [TestMethod]
    [ClientValidationLocalization]
    public async Task LocalizedValidation_RoundTripsAcrossCultureSwitches()
    {
        await GoToClientValidationPageAsync("localized-validation?culture=fr");
        await Page.Locator("#submit").ClickAsync();
        await Expect(FieldMessage("Form.Email")).ToHaveTextAsync("Le champ Adresse e-mail est requis (fr)");

        await GoToClientValidationPageAsync("localized-validation?culture=de");
        await Page.Locator("#submit").ClickAsync();
        await Expect(FieldMessage("Form.Email")).ToHaveTextAsync("Das Feld E-Mail-Adresse ist erforderlich (de)");
    }

    // After a full-page POST, the server renders the summary with a model-level message that client validation can't
    // produce. Client validation leaves the summary as the server rendered it when it registers the form.
    [TestMethod]
    public async Task ServerRenderedSummaryMessage_SurvivesFormRegistration()
    {
        // The submit isn't canceled: the valid form posts, so that the server validates the model.
        await GoToClientValidationPageAsync("server-rendered-summary", interceptSubmit: false);
        await Expect(Page.Locator("#post-state")).ToHaveTextAsync("get");

        await Page.Locator("#email").FillAsync("taken@example.com");
        await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator("#submit").ClickAsync());

        // Client validation registers the form when it adds novalidate, in the same task.
        await Expect(Page.Locator("#post-state")).ToHaveTextAsync("posted");
        await Expect(Page.Locator("form[novalidate]")).ToHaveCountAsync(1);
        await Expect(Summary.Locator("> li.validation-message")).ToHaveTextAsync(["That email address is already registered."]);
        await Expect(Summary).ToHaveCSSAsync("display", "block");
    }

    private ILocator FieldMessage(string fieldName) => Page.Locator($"[data-valmsg-for='{fieldName}']");

    private async Task GoToClientValidationPageAsync(string page, bool expectTrackedForm = true, bool interceptSubmit = true)
    {
        await NavigateToScenarioAsync($"forms/client-validation/{page}");
        await Expect(Page.Locator("#page-title")).ToBeAttachedAsync();
        if (expectTrackedForm)
        {
            await Expect(Page.Locator("form[novalidate]").First).ToBeAttachedAsync();
        }

        if (interceptSubmit)
        {
            await InterceptSubmitAsync();
        }
    }

    private Task InterceptSubmitAsync()
        => Page.EvaluateAsync("() => document.addEventListener('submit', e => e.preventDefault(), false)");

    private async Task NavigateEnhancedAsync(string linkSelector, string expectedTitle)
    {
        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator(linkSelector).ClickAsync());
        Assert.AreEqual(BlazorNavigationKind.Enhanced, navigation.Kind);
        await Expect(Page.Locator("#page-title")).ToHaveTextAsync(expectedTitle);
    }
}
