// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.WebApp;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// The circuit's SignalR connection with the transports that the server accepts (<see cref="ServerEndpointScenarios.TransportsKey"/>)
/// and that the client allows (the scenarios' "scenarios.signalRTransport" start option): it connects, falls back to long
/// polling, or fails and shows the error UI (the Selenium suite's ServerTransportsTest). The circuit logs at the Debug level.
/// </summary>
[TestClass]
[RequiresCircuit]
[BlazorStartOption("circuit.logLevel", DebugLogLevel)]
public partial class ServerTransportsTest : ScenarioTest
{
    private const int DebugLogLevel = 1;
    private const string SignalRTransport = "scenarios.signalRTransport";
    private const string StartingUp = "Starting up Blazor server-side application.";
    private const string Started = "Blazor server-side application started.";
    private const string FailedToStartCircuit = "Failed to start the circuit.";
    private const string FellBackToLongPolling = "Failed to connect via WebSockets, using the Long Polling fallback transport. This may be due to a VPN or proxy blocking the connection. To troubleshoot this, visit";
    private const string FailedToStartConnection = "Failed to start the connection";
    private const string WebSocketsRejected = "Don't allow Websockets.";
    private const string NoTransport = "Unable to connect to the server with any of the available transports";

    [TestMethod]
    [BlazorStartOption(SignalRTransport, "Default")]
    public async Task DefaultTransportsWorks_WithWebSockets()
    {
        await Page.GotoAsync("rendering/counter");

        await AssertConsoleHasAsync(
            Started,
            StartingUp,
            "WebSocket connected to ws://",
            "Received render batch with",
            "The HttpConnection connected successfully.");
        await Expect(ErrorUI).ToBeHiddenAsync();
    }

    [TestMethod]
    [AppConfiguration(ServerEndpointScenarios.TransportsKey, "WebSockets")]
    [BlazorStartOption(SignalRTransport, "LongPolling")]
    [AllowErrors(NoTransport)]
    [AllowErrors(FailedToStartConnection)]
    [AllowErrors(FailedToStartCircuit)]
    public async Task ErrorIfClientAttemptsLongPolling_WithServerOnWebSockets()
    {
        await Page.GotoAsync("rendering/counter");

        await AssertConsoleHasAsync(
            FailedToStartCircuit,
            StartingUp,
            "Skipping transport 'WebSockets' because it was disabled by the client",
            "Failed to start the connection: Error: Unable to connect to the server with any of the available transports.");
        await Expect(ErrorUI).ToBeVisibleAsync();
    }

    [TestMethod]
    [BlazorStartOption(SignalRTransport, "RejectWebSockets")]
    [AllowErrors(WebSocketsRejected)]
    public async Task WebSocketsConnectionIsRejected_FallbackToLongPolling()
    {
        await Page.GotoAsync("rendering/counter");

        await AssertConsoleHasAsync(
            Started,
            StartingUp,
            "Selecting transport 'LongPolling'",
            FellBackToLongPolling);
        await Expect(ErrorUI).ToBeHiddenAsync();
    }

    [TestMethod]
    [AppConfiguration(ServerEndpointScenarios.TransportsKey, "WebSockets")]
    [BlazorStartOption(SignalRTransport, "RejectWebSockets")]
    [AllowErrors(WebSocketsRejected)]
    [AllowErrors("Unable to connect, please ensure WebSockets are available.")]
    [AllowErrors(FailedToStartConnection)]
    [AllowErrors(FailedToStartCircuit)]
    public async Task ErrorIfWebSocketsConnectionIsRejected_WithServerOnWebSockets()
    {
        await Page.GotoAsync("rendering/counter");

        await AssertConsoleHasAsync(
            FailedToStartCircuit,
            StartingUp,
            "Selecting transport 'WebSockets'.",
            "Error: Failed to start the transport 'WebSockets': Error: Don't allow Websockets.",
            "Error: Failed to start the connection: Error: Unable to connect to the server with any of the available transports. Error: WebSockets failed: Error: Don't allow Websockets.");
        await Expect(ErrorUI).ToBeVisibleAsync();
    }

    [TestMethod]
    [AppConfiguration(ServerEndpointScenarios.TransportsKey, "LongPolling")]
    [BlazorStartOption(SignalRTransport, "Default")]
    public async Task ServerOnlySupportsLongPolling_FallbackToLongPolling()
    {
        await Page.GotoAsync("rendering/counter");

        await AssertConsoleHasAsync(
            Started,
            StartingUp,
            "Selecting transport 'LongPolling'.",
            FellBackToLongPolling);
        await Expect(ErrorUI).ToBeHiddenAsync();
    }

    [TestMethod]
    [AppConfiguration(ServerEndpointScenarios.TransportsKey, "LongPolling")]
    [BlazorStartOption(SignalRTransport, "WebSockets")]
    [AllowErrors(NoTransport)]
    [AllowErrors(FailedToStartConnection)]
    [AllowErrors("Unable to initiate a SignalR connection to the server")]
    [AllowErrors(FailedToStartCircuit)]
    public async Task ErrorIfClientDisablesLongPolling_WithServerOnLongPolling()
    {
        await Page.GotoAsync("rendering/counter");

        await AssertConsoleHasAsync(
            FailedToStartCircuit,
            StartingUp,
            "Unable to connect to the server with any of the available transports. LongPolling failed: Error: 'LongPolling' is disabled by the client.",
            "Unable to initiate a SignalR connection to the server. This might be because the server is not configured to support WebSockets. For additional details, visit");
        await Expect(ErrorUI).ToBeVisibleAsync();
    }

    private ILocator ErrorUI => Page.Locator("#blazor-error-ui");

    // Waits for the first message, which the circuit logs once it has started or failed, and then for the others, which
    // the console has by then, or gets soon (render batches can arrive after the circuit has started).
    private async Task AssertConsoleHasAsync(string last, params string[] others)
    {
        await BrowserConsole.WaitForMessageAsync(last);
        foreach (var message in others)
        {
            await BrowserConsole.WaitForMessageAsync(message);
        }
    }
}
