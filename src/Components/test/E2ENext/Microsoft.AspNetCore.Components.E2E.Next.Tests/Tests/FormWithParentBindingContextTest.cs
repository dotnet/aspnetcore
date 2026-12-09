// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Forms of statically rendered pages, which post to the server. The pages come from the Selenium suite's test app and live
// in the Web App (Components/Pages/Forms), because they use server-only services. The test methods were converted from
// the Selenium test by a script (see the G10 log); the legacy suppression of enhanced navigation is the
// 'ssr.disableDomPreservation' start option, which also stops Blazor from enhancing form posts.
[UITest]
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
        var document = await GetDocumentAsync();

        if (dispatch.ExpectedHandlerValue is not null)
        {
            Assert.AreEqual(dispatch.ExpectedHandlerValue, await form.Locator("input[type=hidden][name=_handler]").InputValueAsync());
        }

        if (!dispatch.DispatchEvent)
        {
            return;
        }

        if (dispatch.InputFieldValue is not null)
        {
            var field = dispatch.InputFieldCssSelector is not null
                ? Page.Locator(dispatch.InputFieldCssSelector)
                : Page.Locator($"#{dispatch.InputFieldId}");
            await field.First.FillAsync(dispatch.InputFieldValue);
        }

        // Some pages have several submit buttons with the same ID; the Selenium test clicked the first.
        await Page.Locator($"#{dispatch.SubmitButtonId}").First.ClickAsync();

        if (dispatch.ShouldCauseInternalServerError)
        {
            await ExpectInternalServerErrorAsync();
        }
        else if (dispatch.ShouldCauseBadRequest)
        {
            // The app runs in Development, so the 400 response explains the error; the Selenium suite's app sent no
            // content, which enhanced navigation shows as "Error: 400". Either way, the response replaces the page.
            await BrowserConsole.WaitForErrorAsync("the server responded with a status of 400");
            await Expect(Page.Locator("#ready")).ToHaveCountAsync(0);
        }
        else
        {
            var pass = Page.Locator($"#{dispatch.SubmitPassId}");
            await Expect(pass).ToBeAttachedAsync();
            if (dispatch.InputFieldValue is not null)
            {
                await Expect(pass).ToHaveTextAsync($"Hello {dispatch.InputFieldValue}!");
            }

            var isSameDocument = await GetDocumentAsync() == document;
            if (!dispatch.FormIsEnhanced || dispatch.SuppressEnhancedNavigation)
            {
                // The browser posted the form and loaded the response as a new document.
                Assert.IsFalse(isSameDocument, "The form post loaded a new document.");
            }
            else
            {
                // Enhanced navigation kept the document and the form element.
                Assert.IsTrue(isSameDocument, "The form post kept the document.");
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

    private Task<double> GetDocumentAsync() => Page.EvaluateAsync<double>("() => performance.timeOrigin");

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

        // Default to true because that's the case for almost all test cases
        public bool FormIsEnhanced { get; internal set; } = true;
    }
}