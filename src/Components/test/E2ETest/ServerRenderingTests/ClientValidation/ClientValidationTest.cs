// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Components.TestServer.RazorComponents;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure.ServerFixtures;
using Microsoft.AspNetCore.E2ETesting;
using OpenQA.Selenium;
using TestServer;
using Xunit.Abstractions;

namespace Microsoft.AspNetCore.Components.E2ETests.ServerRenderingTests.ClientValidation;

public class ClientValidationTest : ClientValidationTestBase
{
    public ClientValidationTest(
        BrowserFixture browserFixture,
        BasicTestAppServerSiteFixture<RazorComponentEndpointsStartup<App>> serverFixture,
        ITestOutputHelper output)
        : base(browserFixture, serverFixture, output)
    {
    }

    [Fact]
    public async Task ValidatorReplacedWithOptOut_AfterInputRegistration_AllowsEmptySubmit()
    {
        var runId = Guid.NewGuid().ToString("N");
        using var client = new HttpClient();
        try
        {
            NavigateToLifecycleValidationPage("opt-out", runId);
            Browser.Equal("0", () => Browser.Exists(By.Id("parent-stage")).Text);
            Browser.DoesNotExist(By.CssSelector("#lifecycle-form input:not([type=hidden])"));
            Browser.DoesNotExist(By.CssSelector("#lifecycle-form blazor-client-validation-data"));

            await ReleaseValidationStageAsync(client, runId, 1);
            Browser.Equal("1", () => Browser.Exists(By.Id("parent-stage")).Text);
            Browser.Exists(By.Id("original"));
            await ReleaseValidationStageAsync(client, runId, 2);
            Browser.Equal("2", () => Browser.Exists(By.Id("parent-stage")).Text);
            WaitForLifecycleResponseCompletion();

            Browser.DoesNotExist(By.CssSelector("#lifecycle-form blazor-client-validation-data"));
            Assert.Equal("", Browser.Exists(By.Id("original")).GetAttribute("value"));
            Browser.Exists(By.Id("submit-lifecycle")).Click();
            Browser.Equal("1", () => LifecycleProbeValue("submits"));
            Assert.Equal("", CustomValidationMessage("original"));
        }
        finally
        {
            await ReleaseValidationStagesAsync(client, runId);
        }
    }

    [Fact]
    public async Task RequiredInputReplacedWithOptional_SameHtmlName_AllowsEmptySubmit()
    {
        var runId = Guid.NewGuid().ToString("N");
        using var client = new HttpClient();
        try
        {
            NavigateToLifecycleValidationPage("replacement", runId);
            Browser.Equal("0", () => Browser.Exists(By.Id("parent-stage")).Text);
            Browser.DoesNotExist(By.Id("replacement"));
            Browser.DoesNotExist(By.CssSelector("#lifecycle-form blazor-client-validation-data"));

            await ReleaseValidationStageAsync(client, runId, 1);
            Browser.Equal("1", () => Browser.Exists(By.Id("parent-stage")).Text);
            Browser.Exists(By.CssSelector("#lifecycle-form[novalidate]"));
            using var document = JsonDocument.Parse(
                Browser.Exists(By.CssSelector("#lifecycle-form blazor-client-validation-data")).GetAttribute("data-rules"));
            var field = Assert.Single(document.RootElement.GetProperty("fields").EnumerateArray());
            Assert.Equal("SharedName", field.GetProperty("name").GetString());
            Assert.Equal("required", Assert.Single(field.GetProperty("rules").EnumerateArray()).GetProperty("name").GetString());
            var requiredInput = Browser.Exists(By.Id("replacement"));
            Assert.Equal("SharedName", requiredInput.GetAttribute("name"));

            await ReleaseValidationStageAsync(client, runId, 2);
            Browser.Equal("2", () => Browser.Exists(By.Id("parent-stage")).Text);
            WaitForLifecycleResponseCompletion();

            // The optional field has no rules at all, so the final payload is absent, not
            // a stale required rule attached to the new input with the same HTML name.
            Browser.DoesNotExist(By.CssSelector("#lifecycle-form blazor-client-validation-data"));
            Assert.Equal("SharedName", Browser.Exists(By.Id("replacement")).GetAttribute("name"));
            Assert.Equal("", Browser.Exists(By.Id("replacement")).GetAttribute("value"));
            Browser.Exists(By.Id("submit-lifecycle")).Click();
            Browser.Equal("1", () => LifecycleProbeValue("submits"));
            Assert.Equal("", CustomValidationMessage("replacement"));
        }
        finally
        {
            await ReleaseValidationStagesAsync(client, runId);
        }
    }

    [Fact]
    public async Task StreamingLateInput_PreservesExistingError_AndBlocksLateInvalidSubmit()
    {
        var runId = Guid.NewGuid().ToString("N");
        using var client = new HttpClient();
        try
        {
            NavigateToLifecycleValidationPage("streaming", runId, expectTrackedForm: true);
            Browser.Equal("0", () => Browser.Exists(By.Id("parent-stage")).Text);
            Browser.Equal("0", () => Browser.Exists(By.Id("child-stage")).Text);
            Browser.DoesNotExist(By.Id("late"));
            var original = Browser.Exists(By.Id("original"));
            var originalName = original.GetAttribute("name");

            Browser.Exists(By.Id("submit-lifecycle")).Click();
            Browser.Equal("1", () => LifecycleProbeValue("validations"));
            Browser.Equal("valid:false;errors:1", () => LifecycleProbeValue("result"));
            Browser.Equal("Original name is required.", () => FieldMessage(originalName));
            Browser.Equal("Original name is required.", () => CustomValidationMessage("original"));
            Assert.Equal("0", LifecycleProbeValue("submits"));

            await ReleaseValidationStageAsync(client, runId, 1);
            Browser.Equal("1", () => Browser.Exists(By.Id("child-stage")).Text);
            Browser.Exists(By.Id("late"));
            Browser.True(() =>
            {
                using var document = JsonDocument.Parse(
                    Browser.Exists(By.CssSelector("#lifecycle-form blazor-client-validation-data")).GetAttribute("data-rules"));
                return document.RootElement.GetProperty("fields").GetArrayLength() == 2;
            });
            Browser.Equal("Original name is required.", () => FieldMessage(originalName));
            Browser.Equal("Original name is required.", () => CustomValidationMessage("original"));

            await ReleaseValidationStageAsync(client, runId, 2);
            Browser.Equal("2", () => Browser.Exists(By.Id("child-stage")).Text);
            WaitForLifecycleResponseCompletion();
            Assert.Equal("0", Browser.Exists(By.Id("parent-stage")).Text);
            Assert.Equal(original, Browser.Exists(By.Id("original")));
            Browser.Equal("Original name is required.", () => FieldMessage(originalName));
            Browser.Equal("Original name is required.", () => CustomValidationMessage("original"));

            original.SendKeys("Alice");
            Browser.Equal("", () => FieldMessage(originalName));
            Browser.Equal("", () => CustomValidationMessage("original"));
            Browser.Exists(By.Id("submit-lifecycle")).Click();
            Browser.Equal("2", () => LifecycleProbeValue("validations"));
            Browser.Equal("valid:false;errors:1", () => LifecycleProbeValue("result"));
            var lateName = Browser.Exists(By.Id("late")).GetAttribute("name");
            Browser.Equal("Late name is required.", () => FieldMessage(lateName));
            Browser.Equal("Late name is required.", () => CustomValidationMessage("late"));
            Assert.Equal("0", LifecycleProbeValue("submits"));

            Browser.Exists(By.Id("late")).SendKeys("Bob");
            Browser.Exists(By.Id("submit-lifecycle")).Click();
            Browser.Equal("3", () => LifecycleProbeValue("validations"));
            Browser.Equal("valid:true;errors:0", () => LifecycleProbeValue("result"));
            Browser.Equal("1", () => LifecycleProbeValue("submits"));
        }
        finally
        {
            await ReleaseValidationStagesAsync(client, runId);
        }
    }

    [Fact]
    public async Task StreamingDeepLateInput_BlocksInvalidSubmit()
    {
        var runId = Guid.NewGuid().ToString("N");
        using var client = new HttpClient();
        try
        {
            NavigateToLifecycleValidationPage("deep-streaming", runId, expectTrackedForm: true);
            Browser.Equal("0", () => Browser.Exists(By.Id("child-stage")).Text);
            Browser.DoesNotExist(By.Id("late"));
            Browser.Exists(By.Id("original")).SendKeys("Alice");

            await ReleaseValidationStageAsync(client, runId, 1);
            Browser.Equal("1", () => Browser.Exists(By.Id("child-stage")).Text);
            var lateName = Browser.Exists(By.Id("late")).GetAttribute("name");
            Browser.True(() =>
            {
                using var document = JsonDocument.Parse(
                    Browser.Exists(By.CssSelector("#lifecycle-form blazor-client-validation-data")).GetAttribute("data-rules"));
                return document.RootElement.GetProperty("fields").EnumerateArray()
                    .Any(field => field.GetProperty("name").GetString() == lateName);
            });

            Browser.Exists(By.Id("submit-lifecycle")).Click();
            Browser.Equal("1", () => LifecycleProbeValue("validations"));
            Browser.Equal("valid:false;errors:1", () => LifecycleProbeValue("result"));
            Browser.Equal("Late name is required.", () => FieldMessage(lateName));
            Browser.Equal("Late name is required.", () => CustomValidationMessage("late"));
            Assert.Equal("0", LifecycleProbeValue("submits"));
        }
        finally
        {
            await ReleaseValidationStagesAsync(client, runId);
        }
    }

    [Fact]
    public async Task StreamingLastInputRemoval_ClearsClientValidationSummary()
    {
        var runId = Guid.NewGuid().ToString("N");
        using var client = new HttpClient();
        try
        {
            NavigateToLifecycleValidationPage("removal", runId, expectTrackedForm: true);
            var summary = Browser.Exists(By.CssSelector("#lifecycle-form [data-valmsg-summary]"));
            Browser.Exists(By.Id("late"));
            Browser.Exists(By.Id("submit-lifecycle")).Click();
            Browser.Equal("valid:false;errors:1", () => LifecycleProbeValue("result"));
            Browser.Equal("Late name is required.", () => summary.Text);
            Assert.Equal("0", LifecycleProbeValue("submits"));

            await ReleaseValidationStageAsync(client, runId, 1);
            Browser.Equal("1", () => Browser.Exists(By.Id("child-stage")).Text);
            Browser.DoesNotExist(By.Id("late"));
            Browser.DoesNotExist(By.CssSelector("#lifecycle-form blazor-client-validation-data"));
            Assert.Equal(summary, Browser.Exists(By.CssSelector("#lifecycle-form [data-valmsg-summary]")));
            Browser.Equal(0, () => summary.FindElements(By.TagName("li")).Count);
            Browser.True(() => !summary.Displayed);
            Assert.Contains("validation-summary-valid", summary.GetAttribute("class"));
            Browser.Exists(By.Id("submit-lifecycle")).Click();
            Browser.Equal("1", () => LifecycleProbeValue("submits"));
        }
        finally
        {
            await ReleaseValidationStagesAsync(client, runId);
        }
    }

    [Fact]
    public async Task StreamingLastInputRemoval_PreservesServerValidationSummary()
    {
        var runId = Guid.NewGuid().ToString("N");
        using var client = new HttpClient();
        try
        {
            NavigateToLifecycleValidationPage("server-summary-removal", runId, expectTrackedForm: true);
            var summary = Browser.Exists(By.CssSelector("#lifecycle-form [data-valmsg-summary]"));
            Browser.Equal("Server validation failed.", () => summary.Text);
            Assert.True(summary.Displayed);

            await ReleaseValidationStageAsync(client, runId, 1);
            Browser.Equal("1", () => Browser.Exists(By.Id("child-stage")).Text);
            Browser.DoesNotExist(By.Id("late"));
            Browser.DoesNotExist(By.CssSelector("#lifecycle-form blazor-client-validation-data"));
            Assert.Equal(summary, Browser.Exists(By.CssSelector("#lifecycle-form [data-valmsg-summary]")));
            Browser.Equal("Server validation failed.", () => summary.Text);
            Assert.True(summary.Displayed);
        }
        finally
        {
            await ReleaseValidationStagesAsync(client, runId);
        }
    }

    [Fact]
    public async Task StreamingLastInputRemoval_PreservesServerMessageInReusedClientSummaryEntry()
    {
        var runId = Guid.NewGuid().ToString("N");
        using var client = new HttpClient();
        try
        {
            NavigateToLifecycleValidationPage("reused-summary-removal", runId, expectTrackedForm: true);
            var summary = Browser.Exists(By.CssSelector("#lifecycle-form [data-valmsg-summary]"));
            Browser.Exists(By.Id("submit-lifecycle")).Click();
            Browser.Equal("valid:false;errors:1", () => LifecycleProbeValue("result"));
            Browser.Equal("Late name is required.", () => summary.Text);
            var clientEntry = summary.FindElement(By.TagName("li"));

            await ReleaseValidationStageAsync(client, runId, 1);
            Browser.Equal("1", () => Browser.Exists(By.Id("child-stage")).Text);
            Assert.Equal(clientEntry, summary.FindElement(By.TagName("li")));
            Browser.Equal("Late name is required.", () => summary.Text);

            await ReleaseValidationStageAsync(client, runId, 2);
            Browser.Equal("2", () => Browser.Exists(By.Id("child-stage")).Text);
            Browser.DoesNotExist(By.Id("late"));
            Browser.DoesNotExist(By.CssSelector("#lifecycle-form blazor-client-validation-data"));
            Browser.Equal("Late name is required.", () => summary.Text);
            Assert.Equal(clientEntry, summary.FindElement(By.TagName("li")));
            Assert.True(summary.Displayed);
        }
        finally
        {
            await ReleaseValidationStagesAsync(client, runId);
        }
    }

    [Fact]
    public async Task NonStreamingForm_StreamingChild_ValidatesLateInput()
    {
        var runId = Guid.NewGuid().ToString("N");
        using var client = new HttpClient();
        try
        {
            InitializeBrowser(BrowserFixture.StreamingContext);
            Navigate($"subdir/forms/client-validation/non-streaming-form-validation/{runId}");
            Browser.Equal(runId, () => Browser.Exists(By.Id("lifecycle-run")).Text);
            Browser.Exists(By.Id("blazor-started"));
            Browser.Equal("0", () => Browser.Exists(By.Id("child-stage")).Text);
            InstallLifecycleSubmitProbe();

            await ReleaseValidationStageAsync(client, runId, 1);
            Browser.Equal("1", () => Browser.Exists(By.Id("child-stage")).Text);
            var name = Browser.Exists(By.Id("late")).GetAttribute("name");
            Browser.Exists(By.Id("submit-lifecycle")).Click();
            Browser.Equal("valid:false;errors:1", () => LifecycleProbeValue("result"));
            Browser.Equal("Late name is required.", () => FieldMessage(name));
            Assert.Equal("0", LifecycleProbeValue("submits"));
        }
        finally
        {
            await ReleaseValidationStagesAsync(client, runId);
        }
    }

    [Fact]
    public async Task StreamingLastCarrierRemoval_RestoresNativeValidation_AndPreservesExplicitOptOut()
    {
        using var client = new HttpClient();
        foreach (var explicitOptOut in new[] { false, true })
        {
            var runId = Guid.NewGuid().ToString("N");
            try
            {
                NavigateToLifecycleValidationPage(
                    explicitOptOut ? "native-removal-opt-out" : "native-removal", runId, expectTrackedForm: true);
                Browser.Exists(By.Id("late"));
                await ReleaseValidationStageAsync(client, runId, 1);
                Browser.Equal("1", () => Browser.Exists(By.Id("child-stage")).Text);
                Browser.DoesNotExist(By.Id("late"));
                Browser.DoesNotExist(By.CssSelector("#lifecycle-form blazor-client-validation-data"));
                Browser.Equal(explicitOptOut, () => (bool)((IJavaScriptExecutor)Browser).ExecuteScript(
                    "return document.getElementById('lifecycle-form').noValidate;"));
                Browser.Exists(By.Id("submit-lifecycle")).Click();
                Assert.Equal(explicitOptOut ? "1" : "0", LifecycleProbeValue("submits"));
                Assert.Equal("0", LifecycleProbeValue("validations"));
            }
            finally
            {
                await ReleaseValidationStagesAsync(client, runId);
            }
        }
    }

    [Fact]
    public async Task SynchronousForm_EmitsInitialRulesWithoutStreamingResponse()
    {
        using var client = new HttpClient();
        using var response = await client.GetAsync(new Uri(_serverFixture.RootUri,
            "subdir/forms/client-validation/synchronous-form-validation"));
        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("<blazor-client-validation-data", html);
        Assert.DoesNotContain("<blazor-ssr>", html);
        Assert.DoesNotContain("identity", response.Content.Headers.ContentEncoding);
    }

    [Fact]
    public async Task StreamingValueUpdate_RevalidatesReusedInput()
    {
        var runId = Guid.NewGuid().ToString("N");
        using var client = new HttpClient();
        try
        {
            NavigateToLifecycleValidationPage("value-update", runId, expectTrackedForm: true);
            Browser.Equal("0", () => Browser.Exists(By.Id("parent-stage")).Text);
            var original = Browser.Exists(By.Id("original"));
            Browser.Exists(By.Id("submit-lifecycle")).Click();
            Browser.Equal("valid:false;errors:1", () => LifecycleProbeValue("result"));
            Browser.Equal("Original name is required.", () => CustomValidationMessage("original"));

            await ReleaseValidationStageAsync(client, runId, 1);
            Browser.Equal("1", () => Browser.Exists(By.Id("parent-stage")).Text);
            Browser.Equal("Server supplied name", () => Browser.Exists(By.Id("original")).GetAttribute("value"));
            Assert.Equal(original, Browser.Exists(By.Id("original")));
            Browser.Exists(By.Id("late"));
            Browser.True(() =>
            {
                using var document = JsonDocument.Parse(
                    Browser.Exists(By.CssSelector("#lifecycle-form blazor-client-validation-data")).GetAttribute("data-rules"));
                return document.RootElement.GetProperty("fields").GetArrayLength() == 2;
            });
            Browser.Equal("", () => CustomValidationMessage("original"));
            Browser.Equal("", () => FieldMessage(original.GetAttribute("name")));
            Assert.DoesNotContain("Original name is required.",
                Browser.Exists(By.CssSelector("#lifecycle-form [data-valmsg-summary]")).Text);
            Browser.Exists(By.Id("late")).SendKeys("Bob");
            Browser.Exists(By.Id("submit-lifecycle")).Click();
            Browser.Equal("valid:true;errors:0", () => LifecycleProbeValue("result"));
            Browser.Equal("1", () => LifecycleProbeValue("submits"));
        }
        finally
        {
            await ReleaseValidationStagesAsync(client, runId);
        }
    }

    private void NavigateToLifecycleValidationPage(string scenario, string runId, bool expectTrackedForm = false)
    {
        // Keep the normal browser context for the existing tests. These responses deliberately
        // remain open, so only the gated tests need PageLoadStrategy.None.
        InitializeBrowser(BrowserFixture.StreamingContext);
        Navigate($"subdir/forms/client-validation/lifecycle-validation/{scenario}/{runId}");
        // A shared streaming browser can still show the preceding page when Navigate returns.
        Browser.Equal(runId, () => Browser.Exists(By.Id("lifecycle-run")).Text);
        Browser.Exists(By.Id("blazor-started"));
        Browser.Exists(By.Id("page-title"));
        if (expectTrackedForm)
        {
            Browser.Exists(By.CssSelector("#lifecycle-form[novalidate]"));
        }

        InstallLifecycleSubmitProbe();
    }

    private void InstallLifecycleSubmitProbe()
        => ((IJavaScriptExecutor)Browser).ExecuteScript("""
            window.__lifecycleValidation = { submits: 0, validations: 0, result: '' };
            document.addEventListener('validationcomplete', function (e) {
                if (e.target.id === 'lifecycle-form') {
                    window.__lifecycleValidation.validations++;
                    window.__lifecycleValidation.result =
                        'valid:' + e.detail.valid + ';errors:' + e.detail.errors.size;
                }
            });
            // Count events that the engine's capture handler allows to reach bubble phase.
            // This prevents navigation; it does not assert server-side POST handling.
            document.addEventListener('submit', function (e) {
                if (e.target.id === 'lifecycle-form') {
                    e.preventDefault();
                    window.__lifecycleValidation.submits++;
                }
            }, false);
            """);

    private string LifecycleProbeValue(string property)
        => (string)((IJavaScriptExecutor)Browser).ExecuteScript(
            "return String(window.__lifecycleValidation[arguments[0]]);", property);

    private string CustomValidationMessage(string id)
        => (string)((IJavaScriptExecutor)Browser).ExecuteScript(
            """
            const input = document.getElementById(arguments[0]);
            return input.validity.customError ? input.validationMessage : '';
            """, id);

    private void WaitForLifecycleResponseCompletion()
        => Browser.True(() => (bool)((IJavaScriptExecutor)Browser).ExecuteScript(
            "return document.readyState === 'complete';"));

    private async Task ReleaseValidationStageAsync(HttpClient client, string runId, int stage)
    {
        using var response = await client.GetAsync(new Uri(_serverFixture.RootUri,
            $"subdir/forms/client-validation/lifecycle-validation-release/{runId}/{stage}"));
        response.EnsureSuccessStatusCode();
    }

    private async Task ReleaseValidationStagesAsync(HttpClient client, string runId)
    {
        try
        {
            await ReleaseValidationStageAsync(client, runId, 1);
        }
        finally
        {
            await ReleaseValidationStageAsync(client, runId, 2);
        }
    }

    [Fact]
    public void BasicForm_InvalidSubmit_DisplaysErrors_ValidSubmit_Clears()
    {
        NavigateToClientValidationPage("basic-validation");

        // The message placeholders are present in the DOM but hidden (display:none), so no empty
        // message box shows before any validation runs.
        var messageFields = new[] { "Form.Name", "Form.Email", "Form.Password", "Form.ConfirmPassword" };
        Browser.Equal(messageFields.Length, () => Browser.FindElements(By.CssSelector("[data-valmsg-for]")).Count);
        foreach (var field in messageFields)
        {
            AssertMessagePlaceholderHidden(field);
        }

        // The validation summary starts hidden (no server errors) so it takes up no layout space.
        AssertSummaryHidden();

        // Empty submit: the three [Required] fields report errors. [Compare]/[EmailAddress]/
        // [StringLength] do not fire on empty values.
        Browser.Exists(By.Id("submit")).Click();
        Browser.Equal("Name is required.", () => FieldMessage("Form.Name"));
        Browser.Equal("Email is required.", () => FieldMessage("Form.Email"));
        Browser.Equal("Password is required.", () => FieldMessage("Form.Password"));

        // The summary is revealed and lists the same errors as <li> items.
        Browser.Equal("block", () => Browser.Exists(By.CssSelector("ul[data-valmsg-summary]")).GetCssValue("display"));
        Browser.Equal(3, () => Browser.FindElements(By.CssSelector("ul[data-valmsg-summary] > li.validation-message")).Count);
        var summaryMessages = Browser.FindElements(By.CssSelector("ul[data-valmsg-summary] > li.validation-message"))
            .Select(li => li.Text).ToList();
        Assert.Contains("Name is required.", summaryMessages);
        Assert.Contains("Email is required.", summaryMessages);
        Assert.Contains("Password is required.", summaryMessages);

        // While errors are shown the summary carries the error-state class, not the valid one.
        var summaryErrorClasses = Browser.Exists(By.CssSelector("ul[data-valmsg-summary]")).GetAttribute("class");
        Assert.Contains("validation-summary-errors", summaryErrorClasses);
        Assert.DoesNotContain("validation-summary-valid", summaryErrorClasses);

        // Fire one non-required rule to test integration end-to-end.
        Browser.Exists(By.Id("name")).SendKeys("Alice");
        Browser.Exists(By.Id("email")).SendKeys("not-an-email");
        Browser.Exists(By.Id("password")).SendKeys("longenoughpassword");
        Browser.Exists(By.Id("confirmpassword")).SendKeys("longenoughpassword");
        Browser.Exists(By.Id("submit")).Click();

        Browser.Equal("Email is not valid.", () => FieldMessage("Form.Email"));
        Browser.Equal("", () => FieldMessage("Form.Name"));
        Browser.Equal("", () => FieldMessage("Form.Password"));
        Browser.Equal("", () => FieldMessage("Form.ConfirmPassword"));

        // Fix the email and submit: all errors clear and the form reports valid.
        ReplaceText(By.Id("email"), "alice@example.com");
        Browser.Exists(By.Id("submit")).Click();

        Browser.Equal("valid:true;errors:0", () => Browser.Exists(By.Id("event-log")).Text);
        Browser.Equal("", () => FieldMessage("Form.Email"));

        var nameClasses = Browser.Exists(By.Id("name")).GetAttribute("class");
        Assert.Contains("modified", nameClasses);
        Assert.DoesNotContain("invalid", nameClasses);
        Assert.Contains("valid", nameClasses);

        // After clearing, every message placeholder is hidden again (display:none), not just emptied.
        foreach (var field in messageFields)
        {
            AssertMessagePlaceholderHidden(field);
        }

        // The summary is emptied and hidden again once the form is valid.
        AssertSummaryHidden();
        Browser.Equal(0, () => Browser.FindElements(By.CssSelector("ul[data-valmsg-summary] > li")).Count);

        // The summary toggles back to the valid-state class.
        var summaryValidClasses = Browser.Exists(By.CssSelector("ul[data-valmsg-summary]")).GetAttribute("class");
        Assert.Contains("validation-summary-valid", summaryValidClasses);
        Assert.DoesNotContain("validation-summary-errors", summaryValidClasses);
    }

    [Fact]
    public void ChildComponents_EmitRules_BlockInvalidSubmit_AndClearErrorsOnInput()
    {
        NavigateToClientValidationPage(
            "child-components-validation",
            expectTrackedForm: true,
            interceptSubmit: false);

        Assert.Equal(2, Browser.FindElements(By.CssSelector("form blazor-client-validation-data")).Count);

        using var wrappedDocument = JsonDocument.Parse(
            Browser.Exists(By.CssSelector("#wrapped-only blazor-client-validation-data")).GetAttribute("data-rules"));
        var wrappedField = Assert.Single(wrappedDocument.RootElement.GetProperty("fields").EnumerateArray());
        Assert.Equal("Wrapped.Name", wrappedField.GetProperty("name").GetString());
        Assert.Equal("required", Assert.Single(wrappedField.GetProperty("rules").EnumerateArray()).GetProperty("name").GetString());

        using var mixedDocument = JsonDocument.Parse(
            Browser.Exists(By.CssSelector("#mixed blazor-client-validation-data")).GetAttribute("data-rules"));
        var mixedFields = mixedDocument.RootElement.GetProperty("fields").EnumerateArray().ToArray();
        Assert.Equal(
            new[] { "Mixed.DirectName", "Mixed.WrappedName" },
            mixedFields.Select(field => field.GetProperty("name").GetString()).OrderBy(name => name, StringComparer.Ordinal).ToArray());
        Assert.All(mixedFields, field =>
            Assert.Equal("required", Assert.Single(field.GetProperty("rules").EnumerateArray()).GetProperty("name").GetString()));

        Browser.Exists(By.Id("submit-wrapped")).Click();
        Browser.Equal("wrapped-only:valid:false;errors:1", () => Browser.Exists(By.Id("event-log")).Text);
        Browser.Equal("Name is required.", () => FieldMessage("Wrapped.Name"));
        Assert.Equal("No submit.", Browser.Exists(By.Id("server-result")).Text);

        Browser.Exists(By.Id("wrapped-name")).SendKeys("Alice");
        Browser.Equal("", () => FieldMessage("Wrapped.Name"));

        Browser.Exists(By.Id("submit-mixed")).Click();
        Browser.Equal("mixed:valid:false;errors:2", () => Browser.Exists(By.Id("event-log")).Text);
        Browser.Equal("Direct name is required.", () => FieldMessage("Mixed.DirectName"));
        Browser.Equal("Wrapped name is required.", () => FieldMessage("Mixed.WrappedName"));
        Assert.Equal("No submit.", Browser.Exists(By.Id("server-result")).Text);

        Browser.Exists(By.Id("direct-name")).SendKeys("Direct");
        Browser.Exists(By.Id("mixed-wrapped-name")).SendKeys("Alice");
        Browser.Equal("", () => FieldMessage("Mixed.DirectName"));
        Browser.Equal("", () => FieldMessage("Mixed.WrappedName"));

        Browser.Exists(By.Id("submit-mixed")).Click();
        Browser.Equal("Valid submit.", () => Browser.Exists(By.Id("server-result")).Text);
        Assert.Equal("Direct", Browser.Exists(By.Id("direct-name")).GetAttribute("value"));
        Assert.Equal("Alice", Browser.Exists(By.Id("mixed-wrapped-name")).GetAttribute("value"));
    }

    [Fact]
    public void CarrierElement_IsRenderedInsideForm_WithExpectedJsonShape()
    {
        NavigateToClientValidationPage("basic-validation");

        // Exactly one carrier, and it is a descendant of the form.
        Assert.Single(Browser.FindElements(By.CssSelector("form blazor-client-validation-data")));

        var json = (string)((IJavaScriptExecutor)Browser).ExecuteScript(
            "return document.querySelector('blazor-client-validation-data').getAttribute('data-rules');");

        using var document = JsonDocument.Parse(json);
        var fields = document.RootElement.GetProperty("fields").EnumerateArray().ToList();

        var fieldNames = fields
            .Select(f => f.GetProperty("name").GetString())
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        // The carrier must emit exactly the four validatable fields on this page,
        // unexpected fields (or a missing one) fail the test.
        Assert.Equal(
            new[] { "Form.ConfirmPassword", "Form.Email", "Form.Name", "Form.Password" },
            fieldNames);

        // The Email field carries exactly a 'required' and an 'email' rule.
        var emailRules = fields
            .Single(f => f.GetProperty("name").GetString() == "Form.Email")
            .GetProperty("rules").EnumerateArray()
            .Select(r => r.GetProperty("name").GetString())
            .OrderBy(r => r, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(new[] { "email", "required" }, emailRules);
    }

    // Tests checking that the JS adapter layer supports enhanced navigation correctly.
    // Enhanced navigation updates the page by DOM morphing, which reuses the carrier element
    // (its connectedCallback does not re-fire) and strips the JS-added novalidate.
    // These tests cover the transitions: form->form->back (form->form is its first leg),
    // form->no-form->form, and no-form->form.

    [Fact]
    public void EnhancedNavigation_FormToFormAndBack_EachValidatesOwnRules()
    {
        NavigateToClientValidationPage("enhanced-nav-a");
        MarkEnhancedNavProbe();

        // A -> B
        Browser.Exists(By.Id("go-to-b")).Click();
        Browser.Equal("Enhanced navigation form B", () => Browser.Exists(By.Id("page-title")).Text);
        Browser.Exists(By.Id("submit")).Click();
        Browser.Equal("Beta is required.", () => FieldMessage("Form.Beta"));

        // B -> A: the reused carrier's payload changes back to A's rules.
        Browser.Exists(By.Id("go-to-a")).Click();
        Browser.Equal("Enhanced navigation form A", () => Browser.Exists(By.Id("page-title")).Text);
        AssertWasEnhancedNavigation();
        Browser.Exists(By.CssSelector("form[novalidate]"));
        Browser.Exists(By.Id("submit")).Click();
        Browser.Equal("Alpha is required.", () => FieldMessage("Form.Alpha"));
    }

    [Fact]
    public void EnhancedNavigation_FormToNoFormAndBack_RevalidatesForm()
    {
        NavigateToClientValidationPage("enhanced-nav-a");
        MarkEnhancedNavProbe();

        // A -> no-form page: the carrier is removed; nothing should remain tracked.
        Browser.Exists(By.Id("go-to-noform")).Click();
        Browser.Equal("Enhanced navigation no-form page", () => Browser.Exists(By.Id("page-title")).Text);
        AssertWasEnhancedNavigation();
        Browser.DoesNotExist(By.CssSelector("blazor-client-validation-data"));

        // no-form -> A: the form must be (re-)registered even though the service already exists.
        Browser.Exists(By.Id("go-to-a")).Click();
        Browser.Equal("Enhanced navigation form A", () => Browser.Exists(By.Id("page-title")).Text);
        Browser.Exists(By.CssSelector("form[novalidate]"));
        Browser.Exists(By.Id("submit")).Click();
        Browser.Equal("Alpha is required.", () => FieldMessage("Form.Alpha"));
    }

    [Fact]
    public void EnhancedNavigation_NoFormToForm_RegistersValidation()
    {
        Navigate("subdir/forms/client-validation/enhanced-nav-noform");
        Browser.Exists(By.Id("blazor-started"));
        Browser.Equal("Enhanced navigation no-form page", () => Browser.Exists(By.Id("page-title")).Text);
        Browser.True(() => (bool)((IJavaScriptExecutor)Browser).ExecuteScript(
            "return typeof window.Blazor?.formValidation?.addValidator === 'function';"));
        MarkEnhancedNavProbe();

        // no-form -> form A: the carrier registers A with the already-existing service.
        Browser.Exists(By.Id("go-to-a")).Click();
        Browser.Equal("Enhanced navigation form A", () => Browser.Exists(By.Id("page-title")).Text);
        AssertWasEnhancedNavigation();
        Browser.Exists(By.CssSelector("form[novalidate]"));

        ((IJavaScriptExecutor)Browser).ExecuteScript(
            "document.addEventListener('submit', function (e) { e.preventDefault(); }, false);");
        Browser.Exists(By.Id("submit")).Click();
        Browser.Equal("Alpha is required.", () => FieldMessage("Form.Alpha"));
    }

    [Fact]
    public void StreamingRendering_FormDeliveredViaStream_RegistersValidation()
    {
        // The form is rendered after a streaming delay, so it arrives via a streamed DOM update
        // (the same merge + 'enhancedload' path as enhanced navigation). The helper waits for
        // form[novalidate], which only appears once the streamed form is registered.
        NavigateToClientValidationPage("streaming-validation");

        Browser.Exists(By.Id("submit")).Click();
        Browser.Equal("Gamma is required.", () => FieldMessage("Form.Gamma"));
    }

    [Fact]
    public void MultipleForms_OnSamePage_ValidateIndependently()
    {
        NavigateToClientValidationPage("multiple-forms");

        // Submitting form A validates only form A; form B stays untouched.
        Browser.Exists(By.Id("submit-a")).Click();
        Browser.Equal("Name A is required.",
            () => Browser.Exists(By.CssSelector("#form-a [data-valmsg-for='FormA.Name']")).Text);
        Browser.Equal("",
            () => Browser.Exists(By.CssSelector("#form-b [data-valmsg-for='FormB.Name']")).Text);

        // Submitting form B now validates only form B.
        Browser.Exists(By.Id("submit-b")).Click();
        Browser.Equal("Name B is required.",
            () => Browser.Exists(By.CssSelector("#form-b [data-valmsg-for='FormB.Name']")).Text);
    }

    [Fact]
    public void CustomValidator_RegisteredViaAddValidator_FiresFromEmittedRule()
    {
        NavigateToClientValidationPage("custom-validator");

        Browser.True(() => (bool)((IJavaScriptExecutor)Browser).ExecuteScript(
            "return typeof window.registerCustomValidator === 'function';"));
        ((IJavaScriptExecutor)Browser).ExecuteScript("registerCustomValidator();");

        Browser.Exists(By.Id("code")).SendKeys("XYZ-123");
        Browser.Exists(By.Id("submit")).Click();
        Browser.Equal("Code must start with 'ABC-'.", () => FieldMessage("Form.Code"));

        // A value satisfying the rule clears the error.
        ReplaceText(By.Id("code"), "ABC-123");
        Browser.Exists(By.Id("submit")).Click();
        Browser.Equal("", () => FieldMessage("Form.Code"));
    }

    [Fact]
    public void LocalizedValidation_RoundTripsAcrossCultureSwitches()
    {
        // French: the carrier payload carries fr-localized display name + message.
        NavigateToClientValidationPage("localized-validation?culture=fr");
        Browser.Exists(By.Id("submit")).Click();
        var frenchMessage = Browser.Exists(By.CssSelector("[data-valmsg-for='Form.Email']")).Text;
        Assert.Equal("Le champ Adresse e-mail est requis (fr)", frenchMessage);

        // German: the per-request localization must not be poisoned by the earlier French request.
        NavigateToClientValidationPage("localized-validation?culture=de");
        Browser.Exists(By.Id("submit")).Click();
        var germanMessage = Browser.Exists(By.CssSelector("[data-valmsg-for='Form.Email']")).Text;
        Assert.Equal("Das Feld E-Mail-Adresse ist erforderlich (de)", germanMessage);

        Assert.NotEqual(frenchMessage, germanMessage);
    }

    [Fact]
    public void DisableClientValidationTrue_EmitsNoCarrier()
    {
        // The page is reachable but emits no carrier: the JS engine never activates.
        NavigateToClientValidationPage(
            "basic-validation?disable-client-validation=true",
            expectTrackedForm: false);

        Browser.DoesNotExist(By.CssSelector("blazor-client-validation-data"));
        Browser.DoesNotExist(By.CssSelector("form[novalidate]"));
    }

    [Fact]
    public void InteractiveRenderMode_EmitsNoCarrier()
    {
        // Inputs rendered in an interactive render mode do not register for client validation
        // (no ClientValidationProvider outside Endpoints), so no carrier is emitted.
        NavigateToClientValidationPage("interactive-validation", expectTrackedForm: false);

        Browser.DoesNotExist(By.CssSelector("blazor-client-validation-data"));
    }

    [Fact]
    public void ServerRenderedSummaryMessage_SurvivesFormRegistration()
    {
        // The submit interceptor stays off: the valid submit must POST so the server renders the
        // model-level message that only it can produce.
        NavigateToClientValidationPage("server-rendered-summary", interceptSubmit: false);
        Browser.Equal("get", () => Browser.Exists(By.Id("post-state")).Text);

        Browser.Exists(By.Id("email")).SendKeys("taken@example.com");
        Browser.Exists(By.Id("submit")).Click();

        // Wait for the posted page, then for the engine to register its form.
        Browser.Equal("posted", () => Browser.Exists(By.Id("post-state")).Text);
        Browser.Exists(By.CssSelector("form[novalidate]"));

        Browser.Collection(
            () => Browser.FindElements(By.CssSelector("ul[data-valmsg-summary] > li.validation-message")).Select(li => li.Text),
            message => Assert.Equal("That email address is already registered.", message));
        Browser.Equal("block", () => Browser.Exists(By.CssSelector("ul[data-valmsg-summary]")).GetCssValue("display"));
    }

    private string FieldMessage(string fieldName)
        => Browser.Exists(By.CssSelector($"[data-valmsg-for='{fieldName}']")).Text;

    private void AssertMessagePlaceholderHidden(string fieldName)
        => Browser.Equal("none", () => Browser.Exists(By.CssSelector($"[data-valmsg-for='{fieldName}']")).GetCssValue("display"));

    private void AssertSummaryHidden()
        => Browser.Equal("none", () => Browser.Exists(By.CssSelector("ul[data-valmsg-summary]")).GetCssValue("display"));

    private void ReplaceText(By selector, string text)
    {
        var element = Browser.Exists(selector);
        element.Clear();
        element.SendKeys(text);
    }

    // Sets a window-scoped flag. Enhanced navigation preserves the JS context, so the flag
    // survives; a full page reload would clear it. Used to assert a transition was an enhanced
    // navigation (i.e. went through the DOM-merge path this fix targets), not a full reload.
    private void MarkEnhancedNavProbe()
        => ((IJavaScriptExecutor)Browser).ExecuteScript("window.__enhancedNavProbe = true;");

    private void AssertWasEnhancedNavigation()
        => Browser.True(() => (bool?)((IJavaScriptExecutor)Browser).ExecuteScript(
            "return window.__enhancedNavProbe === true;") == true);
}
