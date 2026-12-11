// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using DojoClient.E2E.Tests.Infrastructure;
using DojoClient.E2E.Tests.ServiceOverrides;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DojoClient.E2E.Tests.Tests;

[TestClass]
public partial class AgenticChatRichTextScenarioTests : DojoScenarioTest
{
    private const string PromptText = "Show a formatted Blazor overview";

    protected override void ConfigureApi(AppStartOptions options)
        => options.ConfigureTestServices(DojoModelOverrides.AgenticChatRichText);

    [TestMethod]
    public async Task AgenticChat_RendersFormattedAssistantResponseOverAgui()
    {
        await OpenScenarioAsync("/agentic_chat");

        await SendAsync(PromptText);

        var assistant = Page.Locator(".sc-ai-message--assistant .sc-ai-message__content");
        await Expect(assistant.Locator("h2")).ToHaveTextAsync("Blazor components");
        await Expect(assistant.Locator("strong")).ToHaveTextAsync("interactive UI");
        await Expect(assistant.Locator("code")).ToHaveTextAsync("C#");
        await Expect(assistant.Locator("li")).ToHaveCountAsync(0);

        await ReleaseCheckpointAsync(PromptText, "structure");

        await Expect(assistant.Locator("li")).ToHaveCountAsync(2);
        await Expect(assistant.GetByRole(AriaRole.Link, new() { Name = "Server rendering" }))
            .ToHaveAttributeAsync(
                "href",
                "https://learn.microsoft.com/aspnet/core/blazor/");
        await Expect(Page.Locator(".sc-ai-message__content--streaming")).Not.ToBeVisibleAsync();
    }
}