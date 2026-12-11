// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using DojoClient.E2E.Tests.Infrastructure;
using DojoClient.E2E.Tests.ServiceOverrides;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DojoClient.E2E.Tests.Tests;

// Covers the canonical AG-UI "Agentic Chat" scenario across both dojo applications: the
// browser drives DojoClient, DojoClient posts to AGUIDojoApi over AG-UI, and the response is
// streamed back as Server-Sent Events. Only the model inside the API is recorded.
[TestClass]
public partial class AgenticChatScenarioTests : DojoScenarioTest
{
    private const string FirstPrompt = "Tell me about Blazor";
    private const string SecondPrompt = "And what about streaming";
    private const string BackgroundPrompt = "Change the background to something new";
    private const string Background =
        "linear-gradient(135deg, #ff9a9e, #fad0c4)";

    protected override void ConfigureApi(AppStartOptions options)
        => options.ConfigureTestServices(TestCase.Method.IsDefined(typeof(ClientToolRecordingAttribute), inherit: false)
            ? DojoModelOverrides.AgenticChatClientTool
            : DojoModelOverrides.AgenticChat);

    [TestMethod]
    public async Task AgenticChat_StreamsAssistantTextIncrementally()
    {
        await OpenScenarioAsync("/agentic_chat");

        await SendAsync(FirstPrompt);

        await Expect(UserMessage).ToContainTextAsync(FirstPrompt);
        await Expect(AssistantMessage).ToContainTextAsync("Blazor renders");
        await Expect(AssistantMessage).Not.ToContainTextAsync("with C#.");
        await Expect(TypingIndicator).ToBeVisibleAsync();
        await Expect(Page.Locator(".sc-ai-message__content--streaming")).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task AgenticChat_CompletesTheResponse()
    {
        await OpenScenarioAsync("/agentic_chat");

        await SendAsync(FirstPrompt);
        await Expect(AssistantMessage).ToContainTextAsync("Blazor renders");
        await ReleaseCheckpointAsync(FirstPrompt, "partial");

        await Expect(AssistantMessage)
            .ToContainTextAsync("Blazor renders interactive web UI with C#.");
        await Expect(TypingIndicator).Not.ToBeVisibleAsync();
        await Expect(Page.Locator(".sc-ai-message__content--streaming")).Not.ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task AgenticChat_KeepsBothTurnsAfterASecondMessage()
    {
        await OpenScenarioAsync("/agentic_chat");

        await SendAsync(FirstPrompt);
        await Expect(AssistantMessage).ToContainTextAsync("Blazor renders");
        await ReleaseCheckpointAsync(FirstPrompt, "partial");
        await Expect(AssistantMessage).ToContainTextAsync("with C#.");

        await SendAsync(SecondPrompt);

        await Expect(Page.Locator(".sc-ai-turn")).ToHaveCountAsync(2);
        await Expect(UserMessage).ToHaveCountAsync(2);
        await Expect(AssistantMessage.Nth(1))
            .ToContainTextAsync("Streaming updates arrive token by token.");
        await Expect(AssistantMessage.Nth(0)).ToContainTextAsync("Blazor renders");
    }

    [TestMethod]
    [ClientToolRecording]
    public async Task AgenticChat_ClientToolExecutesAndContinuesWithOneResult()
    {
        await OpenScenarioAsync("/agentic_chat");

        await SendAsync(BackgroundPrompt);

        var scenario = Page.Locator(".agentic-chat");
        await Expect(scenario).ToHaveAttributeAsync("data-background", Background);
        await Expect(Page.Locator(".agentic-chat__action-status"))
            .ToContainTextAsync("Background updated");
        await Expect(AssistantMessage)
            .ToContainTextAsync("Background changed to a sunset gradient.");
    }

    [TestMethod]
    [ClientToolRecording]
    public async Task AgenticChat_ClientToolStateIsIsolatedPerCircuit()
    {
        await OpenScenarioAsync("/agentic_chat");

        var secondContext = await NewAppContextAsync();
        var secondPage = await secondContext.NewPageAsync();
        await secondPage.GotoAsync("/agentic_chat");
        await secondPage.Locator(ChatInput).First.WaitForInteractiveAsync();

        await SendAsync(BackgroundPrompt);

        await Expect(Page.Locator(".agentic-chat"))
            .ToHaveAttributeAsync("data-background", Background);
        Assert.IsNull(await secondPage.Locator(".agentic-chat")
            .GetAttributeAsync("data-background"));
    }

    private ILocator UserMessage => Page.Locator(".sc-ai-message--user .sc-ai-message__content");

    private ILocator AssistantMessage => Page.Locator(".sc-ai-message--assistant .sc-ai-message__content");

    private ILocator TypingIndicator => Page.Locator(".sc-ai-typing");

    // Marks the tests that replay the recording in which the model calls the client tool.
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class ClientToolRecordingAttribute : Attribute;
}