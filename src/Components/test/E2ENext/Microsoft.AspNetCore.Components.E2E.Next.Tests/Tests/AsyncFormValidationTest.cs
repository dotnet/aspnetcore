// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Migrated from AsyncFormValidationTestBase and its subclasses WebAssemblyAsyncFormValidationTest and
// ServerAsyncFormValidationTest, which only chose the renderer; the test configurations cover both and the others.
//
// The validators wait for gates that the test releases with a button, so the pending states are deterministic: the
// component's own TaskCompletionSource gates (AsyncValidationComponent), or the scoped AsyncValidationGate service
// (the DataAnnotations components). The DataAnnotations components also show which path validates their model, which
// the tests check; the Selenium tests couldn't tell the two paths apart.
[UITest]
[RequiresInteractivity]
public partial class AsyncFormValidationTest : ScenarioTest
{
    private const string AsyncValidationUrl = "forms/async-validation";

    [TestMethod]
    public async Task AsyncFieldValidation_ShowsPendingThenSettlesValid()
    {
        // Editing a field starts a per-field async validation that parks the field in the pending
        // state until it settles. The gate keeps it pending until the test releases it.
        await NavigateToScenarioAsync(AsyncValidationUrl);
        var userNameInput = Page.Locator(".user-name input");

        await userNameInput.ChangeValueAsync("available");

        await Expect(Page.Locator("#username-pending")).ToHaveCountAsync(1);

        await Page.Locator("#release-field").ClickAsync();

        // The field leaves the pending state in the render that shows its outcome.
        await Expect(Page.Locator("#username-pending")).ToHaveCountAsync(0);
        await Expect(Page.Locator("#username-faulted")).ToHaveCountAsync(0);
        await Expect(Page.Locator(".username-message")).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task AsyncFieldValidation_ThrowingValidator_ShowsPendingThenFaulted()
    {
        // A per-field validator that throws is contained as a faulted field, observable via
        // IsValidationFaulted rather than as a validation message.
        await NavigateToScenarioAsync(AsyncValidationUrl);
        var userNameInput = Page.Locator(".user-name input");

        await userNameInput.ChangeValueAsync("error");

        await Expect(Page.Locator("#username-pending")).ToHaveCountAsync(1);

        await Page.Locator("#release-field").ClickAsync();

        await Expect(Page.Locator("#username-faulted")).ToHaveCountAsync(1);
        await Expect(Page.Locator("#username-pending")).ToHaveCountAsync(0);
        await Expect(Page.Locator(".username-message")).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task AsyncFieldValidation_ReeditWhilePending_SupersedesPriorValidation()
    {
        // Re-editing a field while its validation is still pending supersedes the prior validation.
        // Only the latest result wins and the field is never left stuck in the pending state.
        await NavigateToScenarioAsync(AsyncValidationUrl);
        var userNameInput = Page.Locator(".user-name input");

        // First edit would resolve to an invalid result, but it stays pending behind the gate.
        await userNameInput.ChangeValueAsync("taken");
        await Expect(Page.Locator("#username-pending")).ToHaveCountAsync(1);

        // Re-edit to a value that resolves valid; this supersedes the prior pending validation. The app handles the
        // change before the click that releases the gate.
        await userNameInput.ChangeValueAsync("available");
        await Expect(Page.Locator("#username-pending")).ToHaveCountAsync(1);

        await Page.Locator("#release-field").ClickAsync();

        // The latest (valid) validation wins: not pending, not faulted, and crucially the superseded
        // "taken" message never appears. The superseded validation has ended (canceled) once two have settled; if
        // it had continued, its message would show in the same render.
        await Expect(Page.Locator("#settled-field-validations")).ToHaveTextAsync("2");
        await Expect(Page.Locator("#username-pending")).ToHaveCountAsync(0);
        await Expect(Page.Locator("#username-faulted")).ToHaveCountAsync(0);
        await Expect(Page.Locator(".username-message")).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task AsyncFormValidation_OnSubmit_ShowsPendingThenInvokesValidSubmit()
    {
        // Submitting awaits the form-level async validation. While it runs, the form reports
        // pending and the submit button is disabled; OnValidSubmit fires only after it settles valid.
        await NavigateToScenarioAsync(AsyncValidationUrl);
        var submitButton = Page.Locator("#submit");

        await submitButton.ClickAsync();

        await Expect(Page.Locator("#form-pending")).ToHaveCountAsync(1);
        await Expect(submitButton).ToBeDisabledAsync();
        await Expect(Page.Locator("#last-callback")).ToHaveCountAsync(0);

        await Page.Locator("#release-form").ClickAsync();

        await Expect(Page.Locator("#last-callback")).ToHaveTextAsync("OnValidSubmit");
        await Expect(Page.Locator("#form-pending")).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task AsyncFormValidation_OnSubmit_CancelsPendingFieldValidation()
    {
        // Submitting supersedes any in-flight per-field validation. The pending field task is
        // cancelled, the field leaves the pending state, and the form-level validation takes over.
        await NavigateToScenarioAsync(AsyncValidationUrl);
        var userNameInput = Page.Locator(".user-name input");

        await userNameInput.ChangeValueAsync("available");
        await Expect(Page.Locator("#username-pending")).ToHaveCountAsync(1);

        await Page.Locator("#submit").ClickAsync();

        // The pending field validation is cancelled and the form-level validation is now pending.
        await Expect(Page.Locator("#username-pending")).ToHaveCountAsync(0);
        await Expect(Page.Locator("#form-pending")).ToHaveCountAsync(1);

        await Page.Locator("#release-form").ClickAsync();

        await Expect(Page.Locator("#last-callback")).ToHaveTextAsync("OnValidSubmit");
        await Expect(Page.Locator("#form-pending")).ToHaveCountAsync(0);
    }

    [TestMethod]
    public Task AsyncDataAnnotationsValidation_ValidatorPath_PerFieldInvalid_ShowsMessage()
        // Exercises the static Validator path (Validator.TryValidatePropertyAsync) for an async
        // [ValidationAttribute] on field change. The model is not registered with MEV.
        => PerFieldInvalidShowsMessageAsync("forms/data-annotations-validator", "Validator");

    [TestMethod]
    public Task AsyncDataAnnotationsValidation_ValidatorPath_FormLevelAsync_OnSubmit()
        // Exercises the static Validator path (Validator.TryValidateObjectAsync + IAsyncValidatableObject)
        // on submit. "reserved" passes the per-field check but is rejected by the form-level async check.
        => FormLevelAsyncOnSubmitAsync("forms/data-annotations-validator", "Validator");

    [TestMethod]
    public Task AsyncDataAnnotationsValidation_MevPath_PerFieldInvalid_ShowsMessage()
        // Exercises the Microsoft.Extensions.Validation path (IValidatablePropertyInfo.ValidateAsync) for
        // an async [ValidationAttribute] on field change. The model is registered by the validation source generator.
        => PerFieldInvalidShowsMessageAsync("forms/data-annotations-validatable-info", "MEV");

    [TestMethod]
    public Task AsyncDataAnnotationsValidation_MevPath_FormLevelAsync_OnSubmit()
        // Exercises the Microsoft.Extensions.Validation path (IValidatableTypeInfo.ValidateAsync +
        // IAsyncValidatableObject) on submit. "reserved" passes the per-field check but is rejected by
        // the form-level async check.
        => FormLevelAsyncOnSubmitAsync("forms/data-annotations-validatable-info", "MEV");

    private async Task PerFieldInvalidShowsMessageAsync(string url, string validationPath)
    {
        await NavigateToScenarioAsync(url);
        await Expect(Page.Locator("#validation-path")).ToHaveTextAsync(validationPath);
        var userNameInput = Page.Locator(".user-name input");

        await userNameInput.ChangeValueAsync("taken");

        // The validator holds the field pending until released, so this is deterministic rather than timed.
        await Expect(Page.Locator("#field-pending")).ToHaveCountAsync(1);

        await Page.Locator("#release-validation").ClickAsync();

        await Expect(Page.Locator(".validation-message")).ToHaveTextAsync(["Username is taken"]);
    }

    private async Task FormLevelAsyncOnSubmitAsync(string url, string validationPath)
    {
        await NavigateToScenarioAsync(url);
        await Expect(Page.Locator("#validation-path")).ToHaveTextAsync(validationPath);
        var userNameInput = Page.Locator(".user-name input");

        await userNameInput.ChangeValueAsync("reserved");
        await Expect(Page.Locator("#field-pending")).ToHaveCountAsync(1);

        await Page.Locator("#submit").ClickAsync();
        await Expect(Page.Locator("#form-pending")).ToHaveCountAsync(1);

        await Page.Locator("#release-validation").ClickAsync();

        await Expect(Page.Locator("#last-callback")).ToHaveTextAsync("OnInvalidSubmit");
        await Expect(Page.Locator(".validation-message")).ToHaveTextAsync(["Username is reserved"]);
    }
}
