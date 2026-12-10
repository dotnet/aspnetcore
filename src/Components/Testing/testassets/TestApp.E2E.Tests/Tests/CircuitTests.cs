// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

// The circuit of a page that the test disconnects, and the reconnection UI that Blazor shows meanwhile.
[UITest]
public partial class CircuitTests : PageTest<App>
{
    private const string CircuitHostCategory = "Microsoft.AspNetCore.Components.Server.Circuits.CircuitHost";

    [TestMethod]
    public async Task GetReconnectionUI_FindsBlazorsDefaultUI()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/server-counter");
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();

        await using var disconnection = await Page.DisconnectCircuitAsync();
        await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();

        await disconnection.ReconnectAsync();
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
    }

    [TestMethod]
    public async Task GetReconnectionUI_FindsTheAppsOwnUI()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/custom-reconnection");
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();

        await using var disconnection = await Page.DisconnectCircuitAsync();
        await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();
        await Expect(Page.GetReconnectionUI()).ToHaveTextAsync("Reconnecting to the server...");

        await disconnection.ReconnectAsync();
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
    }

    [TestMethod]
    public async Task DisconnectCircuitAsync_FailsWhenThePageHasNoCircuit()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/static-info");

        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Page.DisconnectCircuitAsync(TimeSpan.FromMilliseconds(500)));
        StringAssert.Contains(exception.Message, "The page hasn't started a circuit.");
    }

    // The server keeps no disconnected circuits, so it evicts the circuit when its connection closes: it persists the
    // circuit's state, and disposes the circuit. The server rejects the reconnection then, and Blazor resumes the circuit
    // in a new one.
    [TestMethod]
    [AppConfiguration("CircuitOptions:DisconnectedCircuitMaxRetained", "0")]
    [ServerLogLevel(CircuitHostCategory, LogLevel.Debug)]
    public async Task ReconnectAsync_FailsWhenBlazorResumesTheCircuitInANewOne()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/server-counter");

        CircuitDisconnection disconnection = null;
        await ServerLog.RunAndWaitForEventAsync(async () => disconnection = await Page.DisconnectCircuitAsync(), "DisposeStarted");
        await using (disconnection)
        {
            var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => disconnection.ReconnectAsync());
            StringAssert.Contains(exception.Message, "Blazor resumed the circuit in a new one");
        }
    }

    // The app defers the pause of a page with "hold-pause" until the page calls releasePause(). The pause doesn't start
    // before that, so the method can't return before it.
    [TestMethod]
    [ServerLogLevel(CircuitHostCategory, LogLevel.Debug)]
    public async Task PauseCircuitAsync_WaitsUntilBlazorHasPausedTheCircuit()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/server-counter?hold-pause");

        var pause = Page.PauseCircuitAsync();
        await Page.WaitForFunctionAsync("() => typeof window.releasePause === 'function'");
        Assert.IsFalse(pause.IsCompleted);

        // The server persists the circuit's state after the pause, and disposes the circuit then.
        await ServerLog.RunAndWaitForEventAsync(async () =>
        {
            await Page.EvaluateAsync("() => window.releasePause()");
            Assert.IsTrue(await pause);
        }, "DisposeStarted");
        await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();

        Assert.IsTrue(await Page.ResumeCircuitAsync());
        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
        var events = await Page.RunAndWaitForBlazorEventsAsync(() => Page.GetByRole(AriaRole.Button, new() { Name = "Click me" }).ClickAsync());
        CollectionAssert.AreEqual(new[] { "click" }, events.ToArray());
    }

    [TestMethod]
    public async Task ResumeCircuitAsync_ReturnsFalseWhenTheCircuitIsNotPaused()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/server-counter");

        Assert.IsFalse(await Page.ResumeCircuitAsync());
    }

    [TestMethod]
    [ServerLogLevel(CircuitHostCategory, LogLevel.Debug)]
    public async Task RunAndWaitForCircuitResumeAsync_WaitsUntilTheCircuitHasResumed()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/server-counter");
        var paused = false;
        await ServerLog.RunAndWaitForEventAsync(async () => paused = await Page.PauseCircuitAsync(), "DisposeStarted");
        Assert.IsTrue(paused);

        var resumeButton = Page.GetReconnectionUI().GetByRole(AriaRole.Button, new() { Name = "Resume" });
        await Page.RunAndWaitForCircuitResumeAsync(() => resumeButton.ClickAsync());

        // Resuming takes a round trip to the server, so the reconnection UI still shows right after the click.
        Assert.IsFalse(await Page.GetReconnectionUI().IsVisibleAsync());
        var events = await Page.RunAndWaitForBlazorEventsAsync(() => Page.GetByRole(AriaRole.Button, new() { Name = "Click me" }).ClickAsync());
        CollectionAssert.AreEqual(new[] { "click" }, events.ToArray());
    }

    [TestMethod]
    public async Task RunAndWaitForCircuitResumeAsync_FailsWhenBlazorDoesNotResumeTheCircuit()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/server-counter");

        // Blazor doesn't resume a circuit that isn't paused.
        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => Page.RunAndWaitForCircuitResumeAsync(() => Page.EvaluateAsync("() => { Blazor.resumeCircuit(); }")));
        StringAssert.Contains(exception.Message, "Blazor.resumeCircuit() returned false");
    }

    [TestMethod]
    public async Task RunAndWaitForCircuitResumeAsync_FailsWhenThePageLoadsAgain()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/server-counter");

        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => Page.RunAndWaitForCircuitResumeAsync(() => Page.ReloadAsync()));
        StringAssert.Contains(exception.Message, "The page loaded again");
    }

    [TestMethod]
    public async Task PauseCircuitAsync_FailsWhenThePageHasNoCircuit()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("/static-info");

        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Page.PauseCircuitAsync());
        StringAssert.Contains(exception.Message, "The page hasn't started a circuit");
    }
}