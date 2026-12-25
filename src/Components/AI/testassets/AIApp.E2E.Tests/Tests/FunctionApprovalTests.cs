// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using AIApp.Components;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AIApp.E2E.Tests.Tests;

[UITest]
public partial class FunctionApprovalTests : PageTest<App>
{
    [TestMethod]
    public async Task ServerTool_ExecutesAfterApproval()
    {
        await OpenScenarioAsync();

        await SendAsync();

        var scenario = Page.Locator(".function-approval-scenario");
        var approval = Page.Locator(".sc-ai-approval");
        await Expect(approval).ToHaveCountAsync(1);
        await Expect(approval.Locator(".sc-ai-approval__tool-name"))
            .ToHaveTextAsync("get_weather");
        await Expect(approval.Locator(".sc-ai-approval__arguments"))
            .ToContainTextAsync("Seattle");
        await Expect(scenario).ToHaveAttributeAsync("data-tool-invocations", "0");
        await Expect(Page.Locator("button.sc-ai-input__send")).ToBeDisabledAsync();

        await approval.GetByRole(
            AriaRole.Button,
            new() { Name = "Approve", Exact = true }).ClickAsync();

        await Expect(approval.Locator(".sc-ai-approval__status"))
            .ToHaveTextAsync("Approved");
        await Expect(scenario).ToHaveAttributeAsync("data-tool-invocations", "1");
        await Expect(Page.Locator(".sc-ai-message--assistant"))
            .ToContainTextAsync("The approved weather lookup returned sunny conditions.");
        await Expect(Page.Locator("button.sc-ai-input__send")).ToBeEnabledAsync();
    }

    [TestMethod]
    public async Task ServerTool_DoesNotExecuteAfterRejection()
    {
        await OpenScenarioAsync();

        await SendAsync();

        var scenario = Page.Locator(".function-approval-scenario");
        var approval = Page.Locator(".sc-ai-approval");
        await Expect(approval).ToHaveCountAsync(1);
        await Expect(scenario).ToHaveAttributeAsync("data-tool-invocations", "0");

        await approval.GetByRole(
            AriaRole.Button,
            new() { Name = "Reject", Exact = true }).ClickAsync();

        await Expect(approval.Locator(".sc-ai-approval__status"))
            .ToHaveTextAsync("Rejected");
        await Expect(scenario).ToHaveAttributeAsync("data-tool-invocations", "0");
        await Expect(Page.Locator(".sc-ai-message--assistant"))
            .ToContainTextAsync("The weather lookup was rejected and was not executed.");
        await Expect(Page.Locator("button.sc-ai-input__send")).ToBeEnabledAsync();
    }

    private async Task OpenScenarioAsync()
    {
        await Page.GotoAsync("/function-approval");
        await Page.WaitForInteractiveAsync("textarea.sc-ai-input__textarea");
    }

    private async Task SendAsync()
    {
        await Page.FillAsync("textarea.sc-ai-input__textarea", "Show the weather");
        await Page.ClickAsync("button.sc-ai-input__send");
    }
}
