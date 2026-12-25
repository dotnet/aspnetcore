// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using AGUIDojoApi;
using DojoClient.E2E.Tests.ServiceOverrides;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace DojoClient.E2E.Tests.Infrastructure;

// Tests of a dojo scenario: the browser drives DojoClient, which calls AGUIDojoApi server to server over AG-UI and
// streams its responses as Server-Sent Events. Each test starts the API with the model that its class chooses
// (ConfigureApi), then DojoClient with that API. DojoClient's calls carry the test, so the test holds the recorded
// responses at their checkpoints, and fails if the API logs an error for it.
public abstract class DojoScenarioTest : PageTest<global::DojoClient.Components.App>
{
    protected const string ChatInput = "textarea.sc-ai-input__textarea";

    private AppInstance? _api;

    // The API that DojoClient calls.
    protected AppInstance Api => _api ?? throw new InvalidOperationException("The API starts before the test.");

    protected override async Task ConfigureAppAsync(TestOptions options)
    {
        await base.ConfigureAppAsync(options);
        _api = await StartAppAsync<AGUIDojoApiAssembly>(ConfigureApi);
        options.App.Configuration["AGUI_DOJO_API_URL"] = _api.DirectUrl;
    }

    // Sets the options of the API, such as its recorded model (see DojoModelOverrides).
    protected abstract void ConfigureApi(AppStartOptions options);

    // The lock that holds the recorded response to the message at the checkpoint, for example to wait until the response
    // has reached it.
    protected ServerLock GetCheckpoint(string message, string checkpoint)
        => GetServerLock(Api, RecordedChatClient.GetLockName(message, checkpoint));

    // Lets the recorded response to the message continue past the checkpoint.
    protected Task ReleaseCheckpointAsync(string message, string checkpoint)
        => GetCheckpoint(message, checkpoint).ReleaseAsync();

    // Opens the scenario's page, and waits until the element handles events.
    protected async Task OpenScenarioAsync(string path, string interactiveSelector = ChatInput)
    {
        await Page.GotoAsync(path);
        await Page.Locator(interactiveSelector).First.WaitForInteractiveAsync();
    }

    protected async Task SendAsync(string message)
    {
        await Page.FillAsync(ChatInput, message);
        await Page.ClickAsync("button.sc-ai-input__send");
    }
}
