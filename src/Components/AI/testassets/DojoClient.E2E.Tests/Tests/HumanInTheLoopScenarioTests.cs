// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using DojoClient.E2E.Tests.Infrastructure;
using DojoClient.E2E.Tests.ServiceOverrides;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DojoClient.E2E.Tests.Tests;

// The browser and DojoClient use the real AG-UI HTTP/SSE transport. Only the model inside
// AGUIDojoApi is replaced so task selection and continuation cross the protocol boundary.
[TestClass]
public partial class HumanInTheLoopScenarioTests : DojoScenarioTest
{
    private const string ApprovalPrompt = "Please plan a trip to mars in 5 steps.";
    private const string RejectionPrompt = "Please create a simple Mars mission plan.";

    protected override void ConfigureApi(AppStartOptions options)
        => options.ConfigureTestServices(DojoModelOverrides.HumanInTheLoop);

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await OpenScenarioAsync("/human_in_the_loop");
    }

    [TestMethod]
    public async Task TaskSteps_SelectsAndApprovesBeforeContinuing()
    {
        await SendAsync(ApprovalPrompt);

        var card = Page.Locator(".task-steps-card");
        var steps = card.Locator(".task-step-item");
        var checkboxes = card.GetByRole(AriaRole.Checkbox);
        await Expect(card.Locator("h2")).ToHaveTextAsync("Select steps");
        await Expect(card.Locator(".task-steps-card__count")).ToHaveTextAsync("5 / 5 selected");
        await Expect(steps).ToHaveCountAsync(5);
        await Expect(Page.Locator("button.sc-ai-input__send")).ToBeDisabledAsync();

        await checkboxes.Nth(1).ClickAsync();
        await checkboxes.Nth(3).ClickAsync();
        await Expect(card.Locator(".task-steps-card__count")).ToHaveTextAsync("3 / 5 selected");

        await card.GetByRole(
            AriaRole.Button,
            new() { Name = "Confirm", Exact = true }).ClickAsync();

        await Expect(card).ToHaveClassAsync("task-steps-card task-steps-card--responded");
        await Expect(card).ToHaveTextAsync("Accepted");
        await Expect(Page.Locator(".sc-ai-message--assistant"))
            .ToContainTextAsync(
                "I'll move forward with the selected tasks: " +
                "Define mission goals and timeline, " +
                "Select and train the astronaut crew, " +
                "Prepare communications and contingency plans.");
        await Expect(Page.Locator(".sc-ai-message--assistant"))
            .Not.ToContainTextAsync("Design and test the spacecraft");
        await Expect(Page.Locator("button.sc-ai-input__send")).ToBeEnabledAsync();
    }

    [TestMethod]
    public async Task TaskSteps_RejectsBeforeContinuing()
    {
        await SendAsync(RejectionPrompt);

        var card = Page.Locator(".task-steps-card");
        await Expect(card.Locator(".task-step-item")).ToHaveCountAsync(5);
        await card.GetByRole(
            AriaRole.Button,
            new() { Name = "Reject", Exact = true }).ClickAsync();

        await Expect(card).ToHaveClassAsync("task-steps-card task-steps-card--responded");
        await Expect(card).ToHaveTextAsync("Rejected");
        await Expect(Page.Locator(".sc-ai-message--assistant"))
            .ToContainTextAsync(
                "No tasks were selected, so I won't move forward with any proposed steps.");
        await Expect(Page.Locator("button.sc-ai-input__send")).ToBeEnabledAsync();
    }
}