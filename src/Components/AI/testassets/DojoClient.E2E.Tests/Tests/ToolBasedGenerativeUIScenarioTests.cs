// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using DojoClient.E2E.Tests.Infrastructure;
using DojoClient.E2E.Tests.ServiceOverrides;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DojoClient.E2E.Tests.Tests;

// The browser reaches AGUIDojoApi through DojoClient's real AGUIChatClient. Only the API model
// is recorded, so tool declaration, streamed SSE events, invocation, and continuation stay real.
[TestClass]
public partial class ToolBasedGenerativeUIScenarioTests : DojoScenarioTest
{
    private const string HaikuPrompt = "Write me a haiku about nature";

    protected override void ConfigureApi(AppStartOptions options)
        => options.ConfigureTestServices(DojoModelOverrides.ToolBasedGenerativeUI);

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        await OpenScenarioAsync("/tool_based_generative_ui");
    }

    [TestMethod]
    public async Task GenerateHaiku_RendersWhileStreamingAndNavigatesCarousel()
    {
        Assert.AreEqual(
            "linear-gradient(135deg, #667eea, #764ba2)",
            global::DojoClient.Components.Scenarios.ToolBasedGenerativeUI
                .HaikuData.NormalizeGradient(
                    "linear-gradient(135deg, #134e5e, #71b280); background: url(https://example.com)"));

        var carousel = Page.Locator(".tool-generative-ui__display .haiku-carousel");

        await AssertPlaceholderHaikuAsync(carousel.Locator(".haiku-card"));
        await Expect(carousel.Locator(".haiku-carousel__nav")).ToHaveCountAsync(0);

        await SendAsync(HaikuPrompt);

        await AssertNatureHaikuAsync(carousel.Locator(".haiku-card"));
        await Expect(carousel.Locator(".haiku-carousel__nav")).ToHaveCountAsync(0);
        await Expect(carousel).Not.ToContainTextAsync("A placeholder verse");
        await Expect(Page.Locator(".haiku-action-status")).ToHaveTextAsync("Haiku ready");
        var transcriptCards = Page.Locator(".tool-generative-ui__chat .haiku-card");
        await Expect(transcriptCards).ToHaveCountAsync(1);
        await AssertNatureHaikuAsync(transcriptCards.First);

        var assistant = Page.Locator(
            ".sc-ai-message--assistant .sc-ai-message__content");
        await Expect(assistant).ToHaveTextAsync("Your nature haiku is ready");
        await Expect(assistant).ToHaveClassAsync(
            "sc-ai-message__content sc-ai-message__content--streaming");
        await Expect(Page.Locator("button.sc-ai-input__send")).ToBeDisabledAsync();

        await ReleaseCheckpointAsync(HaikuPrompt, "haiku-summary-start");

        await Expect(assistant).ToHaveTextAsync(
            "Your nature haiku is ready\u2014a quiet pond awakened by a frog.");
        await Expect(assistant).ToHaveClassAsync("sc-ai-message__content");
        await Expect(Page.Locator("button.sc-ai-input__send")).ToBeEnabledAsync();
        await Expect(Page.Locator(".sc-ai-typing")).ToHaveCountAsync(0);
    }

    private static async Task AssertPlaceholderHaikuAsync(ILocator card)
    {
        await Expect(card).ToHaveAttributeAsync(
            "style",
            "background: linear-gradient(135deg, #667eea, #764ba2);");
        await Expect(card.Locator(".haiku-card__japanese"))
            .ToHaveTextAsync(["\u3053\u3053\u306b\u4e00\u53e5", "\u4eee\u306e\u3046\u305f\u7f6e\u304f", "\u6625\u3092\u5f85\u3064"]);
        await Expect(card.Locator(".haiku-card__english"))
            .ToHaveTextAsync(["A placeholder verse\u2014", "Resting here for now,", "Awaiting your words."]);
    }

    private static async Task AssertNatureHaikuAsync(ILocator card)
    {
        await Expect(card).ToHaveAttributeAsync(
            "style",
            "background: linear-gradient(135deg, #134e5e, #71b280);");
        await Expect(card.Locator(".haiku-card__japanese"))
            .ToHaveTextAsync(["\u53e4\u6c60\u3084", "\u86d9\u98db\u3073\u3053\u3080", "\u6c34\u306e\u97f3"]);
        await Expect(card.Locator(".haiku-card__english"))
            .ToHaveTextAsync(["An ancient pond\u2014", "A frog leaps in,", "The sound of water."]);
        await Expect(card.Locator(".haiku-card__image"))
            .ToHaveAttributeAsync("src", "/images/ancient-pond.svg");
    }

}
