// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Forms of statically rendered pages, which post to the server. The pages come from the Selenium suite's test app and live
// in the Web App (Components/Pages/Forms), because they use server-only services. The test methods were converted from
// the Selenium test by a script; the legacy suppression of enhanced navigation is the
// 'ssr.disableDomPreservation' start option, which also stops Blazor from enhancing form posts.
[TestClass]
[RequiresStaticRendering]
public partial class FormWithParentBindingContextTest : ScenarioTest
{
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanDispatchToTheDefaultForm(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/default-form",
            FormCssSelector = "form",
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanDispatchToTheDefaultFormWithReExecutionMiddleware(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "reexecution/forms/default-form",
            FormCssSelector = "form",
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    public async Task PlainFormIsNotEnhancedByDefault()
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = $"forms/non-enhanced-plainform",
            FormCssSelector = "form",
            FormIsEnhanced = false,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    public async Task EditFormIsNotEnhancedByDefault()
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = $"forms/non-enhanced-editform",
            FormCssSelector = "form",
            FormIsEnhanced = false,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanBindParameterToTheDefaultForm(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/default-form-bound-parameter",
            FormCssSelector = "form",
            InputFieldId = "Parameter",
            InputFieldCssSelector = "input[name=Parameter]",
            InputFieldValue = "stranger",
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task InputHiddenCanStoreData(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/default-form-input-hidden",
            FormCssSelector = "form",
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);

        await Expect(Page.Locator("#hidden")).ToHaveValueAsync("stranger");
        await Expect(Page.Locator("#pass")).ToHaveTextAsync("Hello stranger!");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanReadFormValuesDuringOnInitialized(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/default-form-with-body-on-initialized",
            FormCssSelector = "form",
            InputFieldValue = "stranger",
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanDispatchToNamedForm(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/named-form",
            FormCssSelector = "form",
            ExpectedHandlerValue = "named-form-handler",
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanBindFormValueFromNamedFormWithBody(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/named-form-bound-parameter",
            FormCssSelector = "form",
            ExpectedHandlerValue = "named-form-handler",
            InputFieldId = "Parameter",
            InputFieldCssSelector = "input[name=Parameter]",
            InputFieldValue = "stranger",
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanDispatchToNamedFormInMappingScope(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/nested-named-form",
            FormCssSelector = "form",
            ExpectedHandlerValue = "[parent-context]named-form-handler",
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanBindFormValueFromNamedFormInMappingScopeWithBody(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/nested-named-form-bound-parameter",
            FormCssSelector = "form",
            ExpectedHandlerValue = "[parent-context]named-form-handler",
            InputFieldId = "Parameter",
            InputFieldCssSelector = "input[name=Parameter]",
            InputFieldValue = "stranger",
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanDispatchToFormDefinedInNonPageComponent(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/form-defined-inside-component",
            FormCssSelector = "form",
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    public async Task CanRenderAmbiguousForms()
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/ambiguous-forms",
            FormCssSelector = "form",
            DispatchEvent = false,
            ShouldCauseInternalServerError = false,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    public async Task CannotSubmitAmbiguousForms()
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/ambiguous-forms",
            FormCssSelector = "form",
            DispatchEvent = true,
            ShouldCauseInternalServerError = true,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    public async Task CanDispatchToFormRenderedAsynchronously()
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/async-rendered-form",
            FormCssSelector = "form",
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    public async Task FormThatDisappearsBeforeQuiesceDoesNotBind()
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/disappears-before-dispatching",
            FormCssSelector = "form",
            SubmitButtonId = "test-send",
            ShouldCauseBadRequest = true,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task FormNoAntiforgeryReturnBadRequestWithReExecutionMiddleware(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "reexecution/forms/no-antiforgery",
            FormCssSelector = "form",
            ShouldCauseBadRequest = true,
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task FormNoAntiforgeryReturnBadRequest(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/no-antiforgery",
            FormCssSelector = "form",
            ShouldCauseBadRequest = true,
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task FormAntiforgeryCheckDisabledOnPage(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/disable-antiforgery-check",
            FormCssSelector = "form",
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [BlazorStartOption("ssr.disableDomPreservation", true)]
    public async Task FormCanAddAntiforgeryAfterTheResponseHasStarted()
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/antiforgery-after-response-started",
            FormCssSelector = "form",
            SuppressEnhancedNavigation = true,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task FormNoHandlerReturnBadRequest(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/no-handler",
            FormCssSelector = "form",
            ShouldCauseBadRequest = true,
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task FormNoHandlerReturnBadRequestWithReExecutionMiddleware(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "reexecution/forms/no-handler",
            FormCssSelector = "form",
            ShouldCauseBadRequest = true,
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    public async Task CanPostRedirectGet_OnGoingRequest()
    {
        await Page.GotoAndWaitForBlazorReadyAsync($"forms/form-posted-while-enhanced-nav-in-progress");

        await Page.Locator("#not-ending").First.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("forms/endpoint-that-never-finishes-rendering") + "$"));
        await Page.Locator("#send").First.ClickAsync();
        await Expect(Page.Locator("#pass").First).ToBeAttachedAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("forms/form-posted-while-enhanced-nav-in-progress") + "$"));
        await Page.GoBackAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape("forms/endpoint-that-never-finishes-rendering") + "$"));
    }

    [TestMethod]
    public async Task SubmitButtonFormmethodAttributeOverridesEnhancedFormMethod()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("forms/form-with-method-and-submit-button-with-formmethod/get/post");
        await Expect(Page.Locator("#submitted")).ToHaveCountAsync(0);

        await Page.Locator("#submit-button").First.ClickAsync();

        await Expect(Page.Locator("#submitted")).ToHaveTextAsync("Form submitted!");
    }

    [TestMethod]
    public async Task FormEnctypeEqualsDefaultWhenNotSpecified()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("forms/form-with-enctype-and-submit-button-with-formenctype");

        await Page.Locator("#submit-button").First.ClickAsync();

        await Expect(Page.Locator("#content-type")).ToHaveTextAsync("application/x-www-form-urlencoded");
    }

    [TestMethod]
    public async Task FormEnctypeSetsContentTypeHeader()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("forms/form-with-enctype-and-submit-button-with-formenctype?enctype=multipart/form-data");

        await Page.Locator("#submit-button").First.ClickAsync();

        await Expect(Page.Locator("#content-type")).ToContainTextAsync("multipart/form-data");
    }

    [TestMethod]
    public async Task SubmitButtonFormenctypeAttributeOverridesEnhancedFormEnctype()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("forms/form-with-enctype-and-submit-button-with-formenctype?enctype=text/plain&formenctype=application/x-www-form-urlencoded");

        await Page.Locator("#submit-button").First.ClickAsync();

        await Expect(Page.Locator("#content-type")).ToHaveTextAsync("application/x-www-form-urlencoded");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task DataAnnotationsWorkForForms(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/default-form-bound-parameter-annotations",
            FormCssSelector = "form",
            InputFieldId = "Parameter.FirstName",
            InputFieldCssSelector = "input[name='Parameter.FirstName']",
            InputFieldValue = "John",
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
            ErrorSelector = "ul.validation-errors li.validation-message",
            AssertErrors = async errors =>
            {
                await Expect(errors).ToHaveTextAsync(["Name is too long"]);
                await Expect(Page.Locator("input[name='Parameter.FirstName']")).ToHaveValueAsync("John");
            },
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task DataContractAttributesWorkForForms(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/default-form-bound-parameter-annotations",
            FormCssSelector = "form",
            InputFieldId = "Parameter.FirstName",
            InputFieldCssSelector = "input[name='Parameter.FirstName']",
            InputFieldValue = "Jon",
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);

        await Expect(Page.Locator("#pass-id")).ToHaveTextAsync("0");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task MultipleParametersMultipleFormsDoNotConflict(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/multiple-forms-bound-parameter-no-conflicts",
            FormCssSelector = "form[name=bind-integer]",
            ExpectedHandlerValue = "bind-integer",
            InputFieldId = "Id",
            InputFieldCssSelector = "form[name=bind-integer] input[name=Id]",
            InputFieldValue = "abc",
            AssertErrors = async errors =>
            {
                await Expect(errors).ToHaveTextAsync(["The value 'abc' is not valid for 'Id'."]);
                await Expect(Page.Locator("form[name=bind-integer] input[name=Id]")).ToHaveValueAsync("abc");
            },
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task MultipleParametersMultipleFormsBindsToCorrectForm(bool suppressEnhancedNavigation)
    {
        var guid = "02385a44-9ea2-4af8-9d82-7a278f71a50c";
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/multiple-forms-bound-parameter-no-conflicts",
            FormCssSelector = "form[name=bind-guid]",
            ExpectedHandlerValue = "bind-guid",
            SubmitButtonId = "send-guid",
            UpdateFormAction = () => Page.Locator("form[name=bind-guid] input[name=Id]").FillAsync(guid),
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);

        await Expect(Page.Locator("#pass-guid")).ToContainTextAsync(guid);
        await Expect(Page.Locator("#errors")).ToHaveCountAsync(0);
        await Expect(Page.Locator("#pass")).ToHaveCountAsync(0);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanBindMultipleParametersToTheDefaultForm(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/default-form-bound-multiple-primitive-parameters",
            FormCssSelector = "form",
            UpdateFormAction = async () =>
            {
                await Page.Locator("input[name=Parameter]").FillAsync("10");
                await Page.Locator("input[name=OtherParameter]").FillAsync("true");
            },
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);

        await Expect(Page.Locator("#ParameterValue")).ToContainTextAsync("10");
        await Expect(Page.Locator("#OtherParameterValue")).ToContainTextAsync("True");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanChangeFormParameterNames(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/default-form-bound-multiple-primitive-parameters-changed-names",
            FormCssSelector = "form",
            UpdateFormAction = async () =>
            {
                await Page.Locator("input[name=UpdatedParameter]").FillAsync("10");
                await Page.Locator("input[name=UpdatedOtherParameter]").FillAsync("true");
            },
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);

        await Expect(Page.Locator("#ParameterValue")).ToContainTextAsync("10");
        await Expect(Page.Locator("#OtherParameterValue")).ToContainTextAsync("True");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanDisplayErrorsFromMultipleParametersToTheDefaultForm(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/default-form-bound-multiple-primitive-parameters",
            FormCssSelector = "form",
            UpdateFormAction = async () =>
            {
                await Page.Locator("input[name=Parameter]").FillAsync("abcd");
                await Page.Locator("input[name=OtherParameter]").FillAsync("invalid");
            },
            AssertErrors = async errors =>
            {
                await Expect(errors).ToHaveTextAsync(
                [
                    "The value 'abcd' is not valid for 'Parameter'.",
                    "The value 'invalid' is not valid for 'OtherParameter'.",
                ]);
                await Expect(Page.Locator("input[name=Parameter]")).ToHaveValueAsync("abcd");
                await Expect(Page.Locator("input[name=OtherParameter]")).ToHaveValueAsync("invalid");
            },
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanHandleBindingErrorsBindParameterToTheDefaultForm(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/default-form-bound-primitive-parameter",
            FormCssSelector = "form",
            InputFieldId = "Parameter",
            InputFieldCssSelector = "input[name=Parameter]",
            InputFieldValue = "abc",
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
            AssertErrors = async errors =>
            {
                await Expect(errors).ToHaveTextAsync(["The value 'abc' is not valid for 'Parameter'."]);
                await Expect(Page.Locator("input[name=Parameter]")).ToHaveValueAsync("abc");
            },
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanHandleBindingErrorsBindParameterToNamedForm(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/named-form-bound-primitive-parameter",
            FormCssSelector = "form[name=my-bound-form]",
            ExpectedHandlerValue = "named-form-handler",
            InputFieldId = "Parameter",
            InputFieldCssSelector = "input[name=Parameter]",
            InputFieldValue = "abc",
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
            AssertErrors = async errors =>
            {
                await Expect(errors).ToHaveTextAsync(["The value 'abc' is not valid for 'Parameter'."]);
                await Expect(Page.Locator("input[name=Parameter]")).ToHaveValueAsync("abc");
            },
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanBindComplexTypeToDefaultForm(bool suppressEnhancedNavigation)
    {
        var form = await GoToFormAsync("forms/default-form-bound-complextype-parameter");

        await Page.Locator("input[name='Model.Name']").FillAsync("John");
        await Page.Locator("input[name='Model.Email']").FillAsync("john@example.com");
        await Page.Locator("input[name='Model.IsPreferred']").ClickAsync();
        await SubmitAsync(form, suppressEnhancedNavigation);

        await Expect(Page.Locator("#name")).ToContainTextAsync("John");
        await Expect(Page.Locator("#email")).ToContainTextAsync("john@example.com");
        await Expect(Page.Locator("#preferred")).ToContainTextAsync("True");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanBreakFormIntoMultipleComponents(bool suppressEnhancedNavigation)
    {
        var form = await GoToFormAsync("forms/default-form-bound-complextype-multiple-components");

        await FillCustomerAsync(shippingAreaCode: "98053");
        await SubmitAsync(form, suppressEnhancedNavigation);

        await Expect(Page.Locator("#name")).ToContainTextAsync("John");
        await Expect(Page.Locator("#email")).ToContainTextAsync("john@example.com");
        await Expect(Page.Locator("#preferred")).ToContainTextAsync("True");
        await Expect(Page.Locator("#billing-address-street")).ToContainTextAsync("One Microsoft Way");
        await Expect(Page.Locator("#billing-address-city")).ToContainTextAsync("Redmond");
        await Expect(Page.Locator("#billing-address-area-code")).ToContainTextAsync("98052");
        await Expect(Page.Locator("#shipping-address-street")).ToContainTextAsync("Two Microsoft Way");
        await Expect(Page.Locator("#shipping-address-city")).ToContainTextAsync("Bellevue");
        await Expect(Page.Locator("#shipping-address-area-code")).ToContainTextAsync("98053");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanBreakFormIntoMultipleComponentsDisplaysErrorsCorrectly(bool suppressEnhancedNavigation)
    {
        var form = await GoToFormAsync("forms/default-form-bound-complextype-multiple-components");

        await FillCustomerAsync(shippingAreaCode: "abcde");
        await SubmitAsync(form, suppressEnhancedNavigation);

        await Expect(Page.Locator("ul.validation-errors > li.validation-message")).ToContainTextAsync("The value 'abcde' is not valid for 'AreaCode'.");
        await Expect(Page.Locator("div > div.validation-message", new() { HasText = "The value 'abcde' is not valid for 'AreaCode'." })).ToHaveCountAsync(1);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanDisplayBindingErrorsComplexTypeToDefaultForm(bool suppressEnhancedNavigation)
    {
        var form = await GoToFormAsync("forms/default-form-bound-complextype-parameter");

        await Page.Locator("input[name='Model.Name']").FillAsync("John");
        await Page.Locator("input[name='Model.Email']").FillAsync("john@example.com");
        var isPreferred = Page.Locator("input[name='Model.IsPreferred']");
        await isPreferred.ClickAsync();

        // A checkbox that posts 'invalid' can't bind to a bool. The Selenium test expected the message to name 'value', but
        // its check didn't assert anything.
        await isPreferred.EvaluateAsync("input => input.setAttribute('value', 'invalid')");
        await SubmitAsync(form, suppressEnhancedNavigation);

        await Expect(Page.Locator("li.validation-message")).ToContainTextAsync("The value 'invalid' is not valid for 'IsPreferred'.");
        await Expect(Page.Locator("div.validation-message", new() { HasText = "The value 'invalid' is not valid for 'IsPreferred'." })).ToHaveCountAsync(1);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanBindDictionaryToDefaultForm(bool suppressEnhancedNavigation)
    {
        var form = await GoToFormAsync("forms/default-form-bound-dictionary-parameter");

        // The values are strings, so IsPreferred is a text box. The Selenium test clicked it, and its check of the result
        // didn't assert anything.
        await Page.Locator("input[name='Model[Name]']").FillAsync("John");
        await Page.Locator("input[name='Model[Email]']").FillAsync("john@example.com");
        await Page.Locator("input[name='Model[IsPreferred]']").FillAsync("True");
        await SubmitAsync(form, suppressEnhancedNavigation);

        await Expect(Page.Locator("#name")).ToContainTextAsync("John");
        await Expect(Page.Locator("#email")).ToContainTextAsync("john@example.com");
        await Expect(Page.Locator("#preferred")).ToContainTextAsync("True");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanDisplayBindingErrorsDictionaryToDefaultForm(bool suppressEnhancedNavigation)
    {
        var form = await GoToFormAsync("forms/default-form-bound-dictionary-parameter-errors");

        await Page.Locator("input[name='Model[Name]']").EvaluateAsync("input => input.setAttribute('value', 'name')");
        await Page.Locator("input[name='Model[Email]']").EvaluateAsync("input => input.setAttribute('value', 'email')");
        await Page.Locator("input[name='Model[IsPreferred]']").EvaluateAsync("input => input.setAttribute('value', 'preferred')");
        await SubmitAsync(form, suppressEnhancedNavigation);

        await Expect(Page.Locator("[data-name='Name']")).ToBeAttachedAsync();
        await Expect(Page.Locator("[data-email='Email']")).ToBeAttachedAsync();
        await Expect(Page.Locator("[data-preferred='IsPreferred']")).ToBeAttachedAsync();
        await Expect(Page.Locator("li.validation-message")).ToHaveCountAsync(3);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanBindCollectionsToDefaultForm(bool suppressEnhancedNavigation)
    {
        var form = await GoToFormAsync("forms/default-form-bound-collection-parameter");

        for (var i = 0; i < 2; i++)
        {
            await Page.Locator($"input[name='Model[{i}].Name']").FillAsync($"John{i + 4}");
            await Page.Locator($"input[name='Model[{i}].Email']").FillAsync($"john{i + 4}@example.com");
            await Page.Locator($"input[name='Model[{i}].IsPreferred']").ClickAsync();
        }

        await SubmitAsync(form, suppressEnhancedNavigation);

        for (var i = 0; i < 2; i++)
        {
            await Expect(Page.Locator($"[id='name[{i}]']")).ToContainTextAsync($"John{i + 4}");
            await Expect(Page.Locator($"[id='email[{i}]']")).ToContainTextAsync($"john{i + 4}@example.com");
            await Expect(Page.Locator($"[id='preferred[{i}]']")).ToContainTextAsync(i % 2 == 0 ? "True" : "False");
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanDisplayBindingErrorsCollectionsToDefaultForm(bool suppressEnhancedNavigation)
    {
        var form = await GoToFormAsync("forms/default-form-bound-collection-parameter");

        for (var i = 0; i < 2; i++)
        {
            await Page.Locator($"input[name='Model[{i}].Name']").FillAsync($"John{i + 4}");
            await Page.Locator($"input[name='Model[{i}].Email']").FillAsync($"john{i + 4}@example.com");
            var preferred = Page.Locator($"input[name='Model[{i}].IsPreferred']");
            await preferred.CheckAsync();

            // A checkbox that posts 'invalid0' can't bind to a bool.
            await preferred.EvaluateAsync($"input => input.setAttribute('value', 'invalid{i}')");
        }

        await SubmitAsync(form, suppressEnhancedNavigation);

        await Expect(Page.Locator("[data-index='0']")).ToContainTextAsync("The value 'invalid0' is not valid for 'IsPreferred'.");
        await Expect(Page.Locator("[data-index='1']")).ToContainTextAsync("The value 'invalid1' is not valid for 'IsPreferred'.");
        await Expect(Page.Locator("li.validation-message")).ToHaveCountAsync(2);
    }

    // The Selenium test typed 01/01/2000 into the date input, which is how a US-English browser shows 2000-01-01.
    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("2000-01-01")]
    public async Task FormWithNullableDateTime(string? value)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/with-nullable-datetime",
            FormCssSelector = "form[id=nullable]",
            ExpectedHandlerValue = "nullable-datetime-testform",
            InputFieldId = "Id",
            InputFieldCssSelector = "form[id=nullable] input[id=datetime]",
            InputFieldValue = value,
            AssertErrors = errors => Expect(errors).ToHaveCountAsync(0),
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanUsePlainForm(bool suppressEnhancedNavigation)
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/plain-form",
            DispatchEvent = false,
            FormCssSelector = "form",
            ExpectedHandlerValue = "my-form",
            SuppressEnhancedNavigation = suppressEnhancedNavigation,
        };
        await DispatchToFormCoreAsync(dispatchToForm);

        await Page.Locator("#StringViaExplicitPropertyName input").FillAsync("StringViaExplicitPropertyName value");
        await Page.Locator("#StringViaOverriddenName input").FillAsync("StringViaOverriddenName value");
        await Page.Locator("#StringViaOverriddenNameUnmatched input").FillAsync("StringViaOverriddenNameUnmatched value");
        await Page.Locator("#StringViaExpression input").FillAsync("StringViaExpression value");
        await Page.Locator("#StringViaExpressionWithHandler input").FillAsync("StringViaExpressionWithHandler value");
        await Page.Locator("#StringViaExpressionWithUnmatchedHandler input").FillAsync("StringViaExpressionWithUnmatchedHandler value");
        await Page.Locator("#PersonName input").FillAsync("PersonName value");
        await Page.Locator("#PersonAge input").FillAsync("123");
        await SubmitAsync(Page.Locator("form").First, suppressEnhancedNavigation);
        await Expect(Page.Locator("#pass")).ToBeAttachedAsync();

        await Expect(Page.Locator("#StringViaExplicitPropertyName input")).ToHaveValueAsync("StringViaExplicitPropertyName value");
        await Expect(Page.Locator("#StringViaOverriddenName input")).ToHaveValueAsync("StringViaOverriddenName value");
        await Expect(Page.Locator("#StringViaOverriddenNameUnmatched input")).ToHaveValueAsync("");
        await Expect(Page.Locator("#StringViaExpression input")).ToHaveValueAsync("StringViaExpression value");
        await Expect(Page.Locator("#StringViaExpressionWithHandler input")).ToHaveValueAsync("StringViaExpressionWithHandler value");
        await Expect(Page.Locator("#StringViaExpressionWithUnmatchedHandler input")).ToHaveValueAsync("");
        await Expect(Page.Locator("#PersonName input")).ToHaveValueAsync("PersonName value");
        await Expect(Page.Locator("#PersonAge input")).ToHaveValueAsync("123");
    }

    // The app's exception handler shows its error page outside Development, as in the Selenium suite's app.
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    [AppEnvironment("Production")]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task HandleErrorsOutsideErrorBoundary_OnInitialRender(bool suppressEnhancedNavigation, bool enableStreaming)
    {
        await Page.GotoAndWaitForBlazorReadyAsync($"forms/error-outside-error-boundary{(enableStreaming ? "-streaming" : "")}");

        await Page.GetByText("Throw during initial render").ClickAsync();

        // The component throws before the response starts, so the exception handler answers even for a streaming page.
        await ExpectErrorPageAsync(streaming: false);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    [AppEnvironment("Production")]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task HandleErrorsOutsideErrorBoundary_SynchronouslyInSubmitEvent(bool suppressEnhancedNavigation, bool enableStreaming)
    {
        await Page.GotoAndWaitForBlazorReadyAsync($"forms/error-outside-error-boundary{(enableStreaming ? "-streaming" : "")}");

        await Page.Locator("#throw-sync").ClickAsync();

        await ExpectErrorPageAsync(enableStreaming);
    }

    // A known framework bug fails the (true, true) row: Blazor imports the JS initializers of a streaming page when the
    // response ends, which is after the streamed error has replaced the page and its base URL, so the imports fail and
    // the browser reports uncaught errors.
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    [AppEnvironment("Production")]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task HandleErrorsOutsideErrorBoundary_AsynchronouslyInSubmitEvent(bool suppressEnhancedNavigation, bool enableStreaming)
    {
        await Page.GotoAndWaitForBlazorReadyAsync($"forms/error-outside-error-boundary{(enableStreaming ? "-streaming" : "")}");

        await Page.Locator("#throw-async").ClickAsync();

        await ExpectErrorPageAsync(enableStreaming);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task HandleErrorsInsideErrorBoundary_OnInitialRender(bool suppressEnhancedNavigation, bool enableStreaming)
    {
        await Page.GotoAndWaitForBlazorReadyAsync($"forms/error-in-error-boundary{(enableStreaming ? "-streaming" : "")}");

        await Page.GetByText("Throw during initial render").ClickAsync();

        await Expect(Page.Locator("#error-content")).ToContainTextAsync("This is a deliberate error during initial render");
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task HandleErrorsInsideErrorBoundary_SynchronouslyInSubmitEvent(bool suppressEnhancedNavigation, bool enableStreaming)
    {
        await Page.GotoAndWaitForBlazorReadyAsync($"forms/error-in-error-boundary{(enableStreaming ? "-streaming" : "")}");

        await Page.Locator("#throw-sync").ClickAsync();

        await Expect(Page.Locator("#error-content")).ToContainTextAsync("This is a deliberate form-event synchronous error");
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task HandleErrorsInsideErrorBoundary_AsynchronouslyInSubmitEvent(bool suppressEnhancedNavigation, bool enableStreaming)
    {
        await Page.GotoAndWaitForBlazorReadyAsync($"forms/error-in-error-boundary{(enableStreaming ? "-streaming" : "")}");

        await Page.Locator("#throw-async").ClickAsync();

        await Expect(Page.Locator("#error-content")).ToContainTextAsync("This is a deliberate form-event asynchronous error");
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanPostRedirectGet_Synchronous(bool suppressEnhancedNavigation, bool enableStreaming)
    {
        await Page.GotoAndWaitForBlazorReadyAsync($"forms/post-redirect-get{(enableStreaming ? "-streaming" : "")}");

        await Page.Locator("#sync-redirect").ClickAsync();

        await Expect(Page.Locator("#nav-home")).ToBeAttachedAsync();
        await Expect(Page).ToHaveURLAsync(new Regex("/nav$"));
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanPostRedirectGet_Asynchronous(bool suppressEnhancedNavigation, bool enableStreaming)
    {
        await Page.GotoAndWaitForBlazorReadyAsync($"forms/post-redirect-get{(enableStreaming ? "-streaming" : "")}");

        await Page.Locator("#async-redirect").ClickAsync();

        await Expect(Page.Locator("#nav-home")).ToBeAttachedAsync();
        await Expect(Page).ToHaveURLAsync(new Regex("/nav$"));
    }

    // The render count starts again with each SSR request, so 2 after a submit shows that the post rendered twice.
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(suppressEnhancedNavigation))]
    public async Task CanMutateDataSuppliedFromForm(bool suppressEnhancedNavigation)
    {
        await Page.GotoAndWaitForBlazorReadyAsync("forms/mutate-and-rerender");

        await Page.Locator("#simple-value").FillAsync("Abc");
        await Page.Locator("#complex-value").FillAsync("Def");
        await Expect(Page.Locator("#render-count")).ToHaveTextAsync("1");

        // A submit that mutates the data and renders the receiver again.
        await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator("#mutate-and-notify").ClickAsync());
        await Expect(Page.Locator("#simple-value")).ToHaveValueAsync("Abc Modified");
        await Expect(Page.Locator("#complex-value")).ToHaveValueAsync("Def Modified");
        await Expect(Page.Locator("#render-count")).ToHaveTextAsync("2");
        await Expect(Page.Locator("#received-notification")).ToBeAttachedAsync();

        // A submit that replaces the received object.
        await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator("#clear-and-notify").ClickAsync());
        await Expect(Page.Locator("#simple-value")).ToHaveValueAsync("");
        await Expect(Page.Locator("#complex-value")).ToHaveValueAsync("");
        await Expect(Page.Locator("#render-count")).ToHaveTextAsync("2");
        await Expect(Page.Locator("#received-notification")).ToBeAttachedAsync();
    }

    [TestMethod]
    [AppConfiguration("RazorComponents:MaxFormMappingCollectionSize", "100")]
    public async Task PostingCollectionsThatExceedTheLimitFails()
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/default-form-max-collection-limit",
            FormCssSelector = "form",
            AssertErrors = errors => Expect(errors).ToHaveTextAsync(["The number of elements in the collection exceeded the maximum number of '100' elements allowed."]),
            ErrorSelector = "ul.validation-errors > li.validation-message",
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [AppConfiguration("RazorComponents:MaxFormMappingRecursionDepth", "5")]
    public async Task PostingMaxRecursionDepthExceedTheLimitFails()
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/default-form-max-recursion-depth",
            FormCssSelector = "form",
            AssertErrors = errors => Expect(errors).ToHaveTextAsync(
            [
                "The maximum recursion depth of '5' was exceeded for 'Values.Tail.Tail.Tail.Tail.Head'.",
                "The maximum recursion depth of '5' was exceeded for 'Values.Tail.Tail.Tail.Tail.Tail'.",
            ]),
            ErrorSelector = "ul.validation-errors > li.validation-message",
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    [AppConfiguration("RazorComponents:MaxFormMappingErrorCount", "10")]
    public async Task PostingFormWithErrorsDoesNotExceedMaximumErrors()
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/default-form-max-collection-limit",
            FormCssSelector = "form",
            UpdateFormAction = async () =>
            {
                foreach (var input in await Page.Locator("input[type='text']").AllAsync())
                {
                    await input.FillAsync("a");
                }
            },
            AssertErrors = errors => Expect(errors).ToHaveCountAsync(10),
            ErrorSelector = "ul.validation-errors > li.validation-message",
        };
        await DispatchToFormCoreAsync(dispatchToForm);
    }

    [TestMethod]
    public async Task CanBindToFormWithFiles()
    {
        var dispatchToForm = new DispatchToForm()
        {
            Url = "forms/with-files",
            FormCssSelector = "form",
            FormIsEnhanced = false,
            UpdateFormAction = async () =>
            {
                await Page.Locator("input[name='Model.ProfilePicture']").SetInputFilesAsync(TextFile("profile.txt", "This is a profile picture."));
                await Page.Locator("input[name='Model.Documents']").SetInputFilesAsync(
                    [TextFile("file1.txt", "This is file 1."), TextFile("file2.txt", "This is file 2.")]);
                await Page.Locator("input[name='Model.Images']").SetInputFilesAsync(
                    [TextFile("file3.txt", "This is file 3."), TextFile("file4.txt", "This is file 4."), TextFile("file5.txt", "This is file 5.")]);
                await Page.Locator("input[name='Model.HeaderPhoto']").SetInputFilesAsync(TextFile("header.txt", "This is a header picture."));
            },
        };
        await DispatchToFormCoreAsync(dispatchToForm);

        await Expect(Page.Locator("#profile-picture")).ToHaveTextAsync("Profile Picture: profile.txt");
        await Expect(Page.Locator("#documents")).ToHaveTextAsync("Documents: 2");
        await Expect(Page.Locator("#images")).ToHaveTextAsync("Images: 3");
        await Expect(Page.Locator("#header-photo")).ToHaveTextAsync("Header Photo: header.txt");
        await Expect(Page.Locator("#form-collection")).ToHaveTextAsync("Total: 7");

        static FilePayload TextFile(string name, string text)
            => new() { Name = name, MimeType = "text/plain", Buffer = System.Text.Encoding.ASCII.GetBytes(text) };
    }

    [TestMethod]
    public async Task EditFormRecursiveBinding()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("forms/recursive-edit-form");
        await Expect(Page.Locator("#result-form")).ToHaveTextAsync("");

        await Page.Locator("#text-input").FillAsync("John");
        await Page.Locator("#submit-button").ClickAsync();

        await Expect(Page.Locator("#result-form")).ToHaveTextAsync("John");
    }

    [TestMethod]
    public async Task RadioButtonGetsResetAfterSubmittingEnhancedForm()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("forms/form-with-checkbox-and-radio-button");
        var checkbox = Page.Locator("#checkbox");
        var radioButton = Page.Locator("#radio-button");
        await Expect(checkbox).Not.ToBeCheckedAsync();
        await Expect(radioButton).Not.ToBeCheckedAsync();

        await checkbox.CheckAsync();
        await radioButton.CheckAsync();

        await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator("#submit-button").ClickAsync());
        await Expect(checkbox).Not.ToBeCheckedAsync();
        await Expect(radioButton).Not.ToBeCheckedAsync();
    }

    [TestMethod]
    public async Task SubmitButtonFormactionAttributeOverridesEnhancedFormAction()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("forms/form-submit-button-with-formaction");

        await Page.Locator("#submit-button").ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex("/test-formaction$"));
        await Expect(Page.Locator("html")).ToHaveTextAsync("Formaction url");
    }

    [TestMethod]
    [DataRow("forms/form-with-method-and-submit-button-with-formmethod/dialog")]
    [DataRow("forms/form-with-method-and-submit-button-with-formmethod/get/dialog")]
    public async Task FormNotEnhancedWhenMethodOrFormmethodEqualsDialog(string url)
    {
        await Page.GotoAndWaitForBlazorReadyAsync(url);

        // The dialog method keeps the page as it is.
        await BrowserConsole.RunAndWaitForMessageAsync(
            () => Page.Locator("#submit-button").ClickAsync(),
            "A form cannot be enhanced when its method is \"dialog\".");
    }

    [TestMethod]
    [DataRow("forms/form-with-target-and-submit-button-with-formtarget/_blank")]
    [DataRow("forms/form-with-target-and-submit-button-with-formtarget/_self/_blank")]
    public async Task FormNotEnhancedWhenTargetOrFormtargetIsNotEqualSelf(string url)
    {
        await Page.GotoAndWaitForBlazorReadyAsync(url);

        // The browser posts the form in a new tab; the page stays.
        await BrowserConsole.RunAndWaitForMessageAsync(
            () => Page.Locator("#submit-button").ClickAsync(),
            "A form cannot be enhanced when its target is different from the default value \"_self\".");
    }

    [TestMethod]
    public async Task EnhancedFormThatCallsNavigationManagerRefreshDoesNotPushHistoryEntry()
    {
        await Page.GotoAsync("about:blank");
        await Page.GotoAndWaitForBlazorReadyAsync("forms/form-that-calls-navigation-manager-refresh");
        var guid = await Page.Locator("#guid").TextContentAsync();

        await Page.Locator("#submit-button").ClickAsync();

        // The page shows a new GUID for each request, and the method of the request: the refresh is a GET.
        await Expect(Page.Locator("#guid")).Not.ToHaveTextAsync(guid!);
        await Expect(Page.Locator("#method")).ToHaveTextAsync("GET");

        await Page.GoBackAsync();
        await Expect(Page).ToHaveURLAsync("about:blank");
    }

    [TestMethod]
    public async Task EnhancedFormThatCallsNavigationManagerRefreshDoesNotPushHistoryEntry_Streaming()
    {
        await Page.GotoAsync("about:blank");
        await Page.GotoAndWaitForBlazorReadyAsync("forms/form-that-calls-navigation-manager-refresh-streaming");

        await Page.Locator("#some-text").FillAsync("test string");
        await Page.Locator("#submit-button").ClickAsync();

        // The refresh renders the page again, which clears the text box, once the post has finished streaming.
        await Expect(Page.Locator("#some-text")).ToHaveValueAsync("");
        await Expect(Page.Locator("#loading-indicator")).ToHaveTextAsync("False");

        await Page.GoBackAsync();
        await Expect(Page).ToHaveURLAsync("about:blank");
    }

    // The form's handler waits for a server lock, instead of an operation that the Selenium test completed with an HTTP
    // call. Streaming rendering shows the form's progress meanwhile.
    [TestMethod]
    [LockedStreaming]
    public async Task CanPostFormsWithStreamingRenderingAsync()
    {
        await GoToFormAsync("forms/streaming-rendering");
        var end = GetServerLock(LockedStreamingControl.End);

        await Page.Locator("#send").ClickAsync();
        await end.WaitUntilReachedAsync();
        await Expect(Page.Locator("#progress")).ToBeVisibleAsync();

        await end.ReleaseAsync();
        await Expect(Page.Locator("#pass")).ToBeVisibleAsync();
    }

    // The handler sets a cookie before its async work, while the response hasn't started.
    [TestMethod]
    [LockedStreaming]
    public async Task CanModifyTheHttpResponseDuringEventHandling()
    {
        await GoToFormAsync("forms/modify-http-context/ModifyHttpContext");
        var end = GetServerLock(LockedStreamingControl.End);

        await Page.Locator("#send").ClickAsync();
        await end.WaitUntilReachedAsync();
        await Expect(Page.Locator("#progress")).ToBeVisibleAsync();

        await end.ReleaseAsync();
        await Expect(Page.Locator("#pass")).ToBeVisibleAsync();
        var cookies = await Context.CookiesAsync();
        Assert.AreEqual("ModifyHttpContext", cookies.Single(cookie => cookie.Name == "operation").Value);
    }

    // Without streaming rendering, the response waits for the async handler. The Selenium page's handler waited 5 seconds.
    [TestMethod]
    [LockedStreaming]
    public async Task CanHandleFormPostNonStreamingRenderingAsyncHandler()
    {
        await GoToFormAsync("forms/non-streaming-async-form-handler");
        var end = GetServerLock(LockedStreamingControl.End);

        await Page.Locator("#send").ClickAsync();
        await end.WaitUntilReachedAsync();

        await end.ReleaseAsync();
        await Expect(Page.Locator("#pass")).ToBeVisibleAsync();
    }

    // Navigates to a form page and checks that the form posts to the page.
    private async Task<ILocator> GoToFormAsync(string url)
    {
        await Page.GotoAndWaitForBlazorReadyAsync(url);
        await Expect(Page.Locator("#ready")).ToBeAttachedAsync();
        var form = Page.Locator("form").First;
        Assert.AreEqual($"/{url}", await form.GetAttributeAsync("action"));
        return form;
    }

    // Submits the form and checks how Blazor loaded the response: enhanced navigation keeps the document and the form.
    private async Task SubmitAsync(ILocator form, bool suppressEnhancedNavigation)
    {
        var formElement = await form.ElementHandleAsync();
        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator("#send").First.ClickAsync());
        if (suppressEnhancedNavigation)
        {
            Assert.AreEqual(BlazorNavigationKind.FullPageLoad, navigation.Kind);
        }
        else
        {
            Assert.AreEqual(BlazorNavigationKind.Enhanced, navigation.Kind);
            Assert.IsTrue(await formElement.EvaluateAsync<bool>("form => form.isConnected"));
        }
    }

    // Fills the customer form of default-form-bound-complextype-multiple-components.
    private async Task FillCustomerAsync(string shippingAreaCode)
    {
        await Page.Locator("input[name='Model.Name']").FillAsync("John");
        await Page.Locator("input[name='Model.Email']").FillAsync("john@example.com");
        await Page.Locator("input[name='Model.IsPreferred']").ClickAsync();
        await Page.Locator("input[name='Model.BillingAddress.Street']").FillAsync("One Microsoft Way");
        await Page.Locator("input[name='Model.BillingAddress.City']").FillAsync("Redmond");
        await Page.Locator("input[name='Model.BillingAddress.AreaCode']").FillAsync("98052");
        await Page.Locator("input[name='Model.ShippingAddress.Street']").FillAsync("Two Microsoft Way");
        await Page.Locator("input[name='Model.ShippingAddress.City']").FillAsync("Bellevue");
        await Page.Locator("input[name='Model.ShippingAddress.AreaCode']").FillAsync(shippingAreaCode);
    }

    // The exception handler's error page, or, once a streaming response has started, the error that it streams. The
    // browser reports the 500 response, and the server logs the exception.
    private async Task ExpectErrorPageAsync(bool streaming)
    {
        if (streaming)
        {
            await Expect(Page.Locator("html")).ToContainTextAsync("There was an unhandled exception on the current request");
        }
        else
        {
            await Expect(Page.Locator(".text-danger")).ToHaveTextAsync(["Error.", "An error occurred while processing your request."]);
            await BrowserConsole.WaitForErrorAsync("the server responded with a status of 500");
        }

        await ServerLog.WaitForErrorAsync("");
    }

    private async Task DispatchToFormCoreAsync(DispatchToForm dispatch)
    {
        var response = await Page.GotoAsync(dispatch.Url);
        if (!dispatch.DispatchEvent && dispatch.ShouldCauseInternalServerError)
        {
            Assert.AreEqual(500, response?.Status);
            await ExpectInternalServerErrorAsync();
            return;
        }

        await Page.WaitForBlazorReadyAsync();
        await Expect(Page.Locator($"#{dispatch.Ready}")).ToBeAttachedAsync();
        var form = Page.Locator(dispatch.FormCssSelector).First;
        var formElement = await form.ElementHandleAsync();

        if (dispatch.ExpectedHandlerValue is not null)
        {
            Assert.AreEqual(dispatch.ExpectedHandlerValue, await form.Locator("input[type=hidden][name=_handler]").InputValueAsync());
        }

        if (!dispatch.DispatchEvent)
        {
            return;
        }

        if (dispatch.UpdateFormAction is not null)
        {
            await dispatch.UpdateFormAction();
        }
        else if (dispatch.InputFieldValue is not null)
        {
            var field = dispatch.InputFieldCssSelector is not null
                ? Page.Locator(dispatch.InputFieldCssSelector)
                : Page.Locator($"#{dispatch.InputFieldId}");
            await field.First.FillAsync(dispatch.InputFieldValue);
        }

        // Some pages have several submit buttons with the same ID; the Selenium test clicked the first.
        var submit = Page.Locator($"#{dispatch.SubmitButtonId}").First;
        if (dispatch.ShouldCauseInternalServerError)
        {
            await submit.ClickAsync();
            await ExpectInternalServerErrorAsync();
        }
        else if (dispatch.ShouldCauseBadRequest)
        {
            await submit.ClickAsync();

            // The app runs in Development, so the 400 response explains the error; the Selenium suite's app sent no
            // content, which enhanced navigation shows as "Error: 400". Either way, the response replaces the page.
            await BrowserConsole.WaitForErrorAsync("the server responded with a status of 400");
            await Expect(Page.Locator("#ready")).ToHaveCountAsync(0);
        }
        else
        {
            var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => submit.ClickAsync());
            if (dispatch.AssertErrors is not null)
            {
                await dispatch.AssertErrors(Page.Locator(dispatch.ErrorSelector));
            }
            else if (dispatch.UpdateFormAction is null)
            {
                var pass = Page.Locator($"#{dispatch.SubmitPassId}");
                await Expect(pass).ToBeAttachedAsync();
                if (dispatch.InputFieldValue is not null)
                {
                    await Expect(pass).ToHaveTextAsync($"Hello {dispatch.InputFieldValue}!");
                }
            }

            if (!dispatch.FormIsEnhanced || dispatch.SuppressEnhancedNavigation)
            {
                // The browser posted the form and loaded the response as a new document.
                Assert.AreEqual(BlazorNavigationKind.FullPageLoad, navigation.Kind);
            }
            else
            {
                // Enhanced navigation kept the document and the form element.
                Assert.AreEqual(BlazorNavigationKind.Enhanced, navigation.Kind);
                Assert.IsTrue(await formElement!.EvaluateAsync<bool>("form => form.isConnected && form.method === 'post'"));
            }
        }
    }

    // The app's developer exception page (or the streamed error) answers with a 500, and the server logs the exception.
    private async Task ExpectInternalServerErrorAsync()
    {
        await BrowserConsole.WaitForErrorAsync("the server responded with a status of 500");
        await ServerLog.WaitForErrorAsync("");
    }

    private record struct DispatchToForm()
    {
        public string Url = "";
        public string SubmitPassId = "pass";
        public string Ready = "ready";
        public string FormCssSelector = "";
        public string? ExpectedHandlerValue;
        public string? InputFieldValue;
        public bool DispatchEvent { get; internal set; } = true;
        public string SubmitButtonId { get; internal set; } = "send";
        public string InputFieldId { get; internal set; } = "firstName";
        public string? InputFieldCssSelector { get; internal set; }
        public bool ShouldCauseInternalServerError { get; internal set; }
        public bool ShouldCauseBadRequest { get; internal set; }
        public bool SuppressEnhancedNavigation { get; internal set; }

        // Fills the form instead of InputFieldValue; the test then checks the result itself.
        public Func<Task>? UpdateFormAction { get; internal set; }

        // Checks the binding or validation errors that ErrorSelector matches after the post, instead of the success text.
        public Func<ILocator, Task>? AssertErrors { get; internal set; }
        public string ErrorSelector { get; internal set; } = "#errors > li";

        // Default to true because that's the case for almost all test cases
        public bool FormIsEnhanced { get; internal set; } = true;
    }
}