// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Persisted component state in a Blazor Web App, with Server, WebAssembly, and Auto components, with and without streaming
// rendering. The prerendering persists the state, and the interactive component restores it during its first render
// (until the root component reaches quiescence). With streaming, the state is persisted when the response ends; with
// enhanced navigation, when the page first renders the components. With Auto, the state is restored on Server and, once
// the WebAssembly resources are cached, on WebAssembly. Server provides the state each time it creates a circuit.
// The Selenium test ended each streaming response by opening an end-streaming page; here each response waits for a
// server lock (LockedStatePersistenceStreamingControl), and the test holds the Blazor script instead of starting Blazor
// manually to see the prerendered page.
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
public partial class StatePersistenceTest : ScenarioTest
{
    private readonly Dictionary<string, int> streamedResponses = new(StringComparer.Ordinal);

    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.ConfigureTestServices(LockedStatePersistenceStreamingControl.Register);
        return Task.CompletedTask;
    }

    [TestMethod]
    [DataRow(false, "server", null)]
    [DataRow(false, "server", "ServerStreaming")]
    [DataRow(false, "wasm", null)]
    [DataRow(false, "wasm", "WebAssemblyStreaming")]
    [DataRow(false, "auto", null)]
    [DataRow(false, "auto", "AutoStreaming")]
    [DataRow(true, "server", null)]
    [DataRow(true, "server", "ServerStreaming")]
    [DataRow(true, "wasm", null)]
    [DataRow(true, "wasm", "WebAssemblyStreaming")]
    [DataRow(true, "auto", null)]
    [DataRow(true, "auto", "AutoStreaming")]
    public async Task CanRenderComponentWithPersistedState(bool enhancedNavigation, string mode, string? streamingId)
    {
        if (enhancedNavigation)
        {
            await NavigateToScenarioAsync(PageWithoutComponentsUrl(mode, streamingId));
            await Page.Locator("#page-with-components-link").ClickAsync();
        }

        await RenderComponentsAndExpectStateAsync(enhancedNavigation, mode, streamingId, RuntimeOf(mode));
        if (mode is not "auto")
        {
            return;
        }

        // Once the WebAssembly resources are cached, a new page's Auto components use WebAssembly. A streaming page doesn't
        // load until the test lets its response finish.
        await Page.WaitForAutoRenderModeResourcesCachedAsync();
        if (enhancedNavigation)
        {
            await Page.ReloadAsync(new() { WaitUntil = WaitUntilState.Commit });
        }

        await RenderComponentsAndExpectStateAsync(enhancedNavigation, mode, streamingId, "wasm");
    }

    [TestMethod]
    [DataRow("server", null, "yes")]
    [DataRow("server", "ServerStreaming", "yes")]
    [DataRow("wasm", null, "yes")]
    [DataRow("wasm", "WebAssemblyStreaming", "yes")]
    [DataRow("auto", null, "yes")]
    [DataRow("auto", "AutoStreaming", "yes")]
    [DataRow("server", null, null)]
    [DataRow("server", "ServerStreaming", null)]
    [DataRow("wasm", null, null)]
    [DataRow("wasm", "WebAssemblyStreaming", null)]
    [DataRow("auto", null, null)]
    [DataRow("auto", "AutoStreaming", null)]
    public async Task CanUpdateComponentsWithPersistedStateAndEnhancedNavUpdates(string mode, string? streamingId, string? key)
    {
        await NavigateToScenarioAsync(PageWithoutComponentsUrl(mode, streamingId, key));
        await Page.Locator("#page-with-components-link-and-declarative-state").ClickAsync();
        await ExpectDeclarativeStateUpdatesAsync(mode, streamingId, RuntimeOf(mode));
        if (mode is not "auto")
        {
            return;
        }

        await Page.WaitForAutoRenderModeResourcesCachedAsync();
        await NavigateToScenarioAsync(PageWithoutComponentsUrl(mode, streamingId, key));
        await Page.Locator("#page-with-components-link-and-declarative-state").ClickAsync();
        await ExpectDeclarativeStateUpdatesAsync(mode, streamingId, "wasm");
    }

    // The page closes its circuit when it has no Server components left. The next Server component starts a new circuit,
    // which gets the state that the new page persisted.
    [TestMethod]
    [DataRow(null)]
    [DataRow("ServerStreaming")]
    [ServerLogLevel("Microsoft.AspNetCore.Components.Server", LogLevel.Debug)]
    [BlazorStartOption("ssr.circuitInactivityTimeoutMs", 100)]
    public async Task StateIsProvidedEveryTimeACircuitGetsCreated(string? streamingId)
    {
        await NavigateToScenarioAsync(PageWithoutComponentsUrl("server", streamingId));
        await Page.Locator("#page-with-components-link").ClickAsync();
        await RenderComponentsAndExpectStateAsync(enhancedNavigation: true, "server", streamingId, "server");

        await ServerLog.RunAndWaitForEventAsync(
            () => Page.Locator("#page-no-components-link").ClickAsync(),
            "CircuitTerminatedGracefully");

        await Page.Locator("#page-with-components-link-and-state").ClickAsync();
        await RenderComponentsAndExpectStateAsync(enhancedNavigation: true, "server", streamingId, "server", stateValue: "other");
    }

    // Regression test for https://github.com/dotnet/aspnetcore/issues/63895. The first enhanced navigation to a page with
    // interactive components starts the runtime, which reads the persisted state itself. Later enhanced navigations
    // activate components on the running runtime through a root component update, which used to drop the persisted
    // state. The long inactivity timeout keeps the circuit while the page has no components.
    [TestMethod]
    [DataRow("server")]
    [DataRow("wasm")]
    [BlazorStartOption("ssr.circuitInactivityTimeoutMs", 600_000)]
    public async Task StateIsRestoredOnSubsequentEnhancedNavigationsToPagesWithComponents(string mode)
    {
        await NavigateToScenarioAsync(PageWithoutComponentsUrl(mode, streamingId: null));
        await Page.Locator("#page-with-components-link").ClickAsync();
        await RenderComponentsAndExpectStateAsync(enhancedNavigation: true, mode, streamingId: null, mode);

        await Page.Locator("#page-no-components-link").ClickAsync();
        await Page.Locator("#page-with-components-link-and-state").ClickAsync();
        await RenderComponentsAndExpectStateAsync(enhancedNavigation: true, mode, streamingId: null, mode, stateValue: "other");
    }

    // The same regression with streaming rendering, where the persisted state reaches the document with the streaming
    // update at the end of the response, after Blazor has discovered the interactive components.
    [TestMethod]
    [DataRow("server", "ServerStreaming")]
    [DataRow("wasm", "WebAssemblyStreaming")]
    [BlazorStartOption("ssr.circuitInactivityTimeoutMs", 600_000)]
    public async Task StateIsRestoredOnSubsequentEnhancedNavigationsWithStreamingRendering(string mode, string streamingId)
    {
        await NavigateToScenarioAsync(PageWithoutComponentsUrl(mode, streamingId));
        await Page.Locator("#page-with-components-link-and-declarative-state").ClickAsync();
        await EndStreamingAndExpectStateRestoredAsync();

        await Page.Locator("#page-no-components-link").ClickAsync();
        await Page.Locator("#page-with-components-link-and-declarative-state").ClickAsync();
        await EndStreamingAndExpectStateRestoredAsync();

        async Task EndStreamingAndExpectStateRestoredAsync()
        {
            var end = await WaitForStreamingResponseAsync(streamingId);
            await ExpectPageStateAsync(mode, streamingId, interactive: false, streaming: true, mode, stateValue: null, declarative: true);

            await end.ReleaseAsync();
            await ExpectPageStateAsync(mode, streamingId, interactive: true, streaming: false, mode, "other", declarative: true);
        }
    }

    // Shows the page with components, unless an enhanced navigation already did, and checks the component's state: the
    // prerendered state (from the server's HTML, before the Blazor script runs), the state while the response streams, and
    // the state that the interactive component restored.
    private async Task RenderComponentsAndExpectStateAsync(
        bool enhancedNavigation,
        string mode,
        string? streamingId,
        string runtime,
        string stateValue = "restored")
    {
        ServerLock? end = null;
        if (!enhancedNavigation)
        {
            await using var blazorScript = await GoToWithBlazorScriptHeldAsync(
                $"state-persistence/page-with-components?render-mode={mode}&streaming-id={streamingId}");
            if (streamingId is not null)
            {
                end = await WaitForStreamingResponseAsync(streamingId);
            }

            await ExpectPageStateAsync(mode, streamingId, interactive: false, streaming: end is not null, runtime, stateValue);
        }
        else if (streamingId is not null)
        {
            end = await WaitForStreamingResponseAsync(streamingId);
        }

        await ExpectPageStateAsync(mode, streamingId, interactive: end is null, streaming: end is not null, runtime, stateValue);
        if (end is null)
        {
            return;
        }

        await end.ReleaseAsync();
        await ExpectPageStateAsync(mode, streamingId, interactive: true, streaming: false, runtime, stateValue);
    }

    // Checks the declarative state that an enhanced navigation provided, then navigates to the page again with the server
    // state "updated", which updates the interactive component.
    private async Task ExpectDeclarativeStateUpdatesAsync(string mode, string? streamingId, string runtime)
    {
        if (streamingId is null)
        {
            await ExpectPageStateAsync(mode, streamingId, interactive: true, streaming: false, runtime, "other", declarative: true);

            await Page.Locator("#enhanced-nav-update").ClickAsync();
            await ExpectPageStateAsync(mode, streamingId, interactive: true, streaming: false, runtime, "updated", declarative: true);
            return;
        }

        var end = await WaitForStreamingResponseAsync(streamingId);
        await ExpectPageStateAsync(mode, streamingId, interactive: false, streaming: true, runtime, "other", declarative: true);
        await end.ReleaseAsync();
        await ExpectPageStateAsync(mode, streamingId, interactive: true, streaming: false, runtime, "other", declarative: true);

        await Page.Locator("#enhanced-nav-update").ClickAsync();
        await (await WaitForStreamingResponseAsync(streamingId)).ReleaseAsync();
        await ExpectPageStateAsync(mode, streamingId, interactive: true, streaming: false, runtime, "updated", declarative: true);
    }

    // Waits until the next response that streams as streamingId waits for its lock, and returns the lock.
    private async Task<ServerLock> WaitForStreamingResponseAsync(string streamingId)
    {
        var visit = streamedResponses[streamingId] = streamedResponses.GetValueOrDefault(streamingId) + 1;
        var end = GetServerLock(LockedStatePersistenceStreamingControl.End(streamingId, visit));
        await end.WaitUntilReachedAsync();
        return end;
    }

    private async Task ExpectPageStateAsync(
        string mode,
        string? streamingId,
        bool interactive,
        bool streaming,
        string runtime,
        string? stateValue,
        bool declarative = false)
    {
        await Expect(Page.Locator("#render-mode")).ToHaveTextAsync($"Render mode: {RenderModeTypeName(mode)}");
        await Expect(Page.Locator("#streaming-id")).ToHaveTextAsync($"Streaming id:{streamingId}");
        await Expect(Page.Locator("#interactive")).ToHaveTextAsync($"Interactive: {interactive}");
        if (streaming)
        {
            await Expect(Page.Locator("#streaming")).ToHaveTextAsync("Streaming: True");
            return;
        }

        await Expect(Page.Locator("#interactive-runtime")).ToHaveTextAsync($"Interactive runtime: {(interactive ? runtime : "none")}");
        if (!declarative)
        {
            await Expect(Page.Locator("#state-found")).ToHaveTextAsync("State found:True");
        }

        await Expect(Page.Locator("#state-value")).ToHaveTextAsync($"State value:{stateValue}");
    }

    private static string PageWithoutComponentsUrl(string mode, string? streamingId, string? key = null)
        => $"state-persistence/page-no-components?render-mode={mode}&streaming-id={streamingId}&key={key}";

    // The runtime that Server and WebAssembly components use, and that Auto components use first.
    private static string RuntimeOf(string mode) => mode is "auto" ? "server" : mode;

    private static string RenderModeTypeName(string mode) => mode switch
    {
        "server" => "InteractiveServerRenderMode",
        "wasm" => "InteractiveWebAssemblyRenderMode",
        "auto" => "InteractiveAutoRenderMode",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown render mode."),
    };
}
