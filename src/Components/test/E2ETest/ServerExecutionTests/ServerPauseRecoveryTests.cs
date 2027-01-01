// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Components.TestServer.RazorComponents;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure.ServerFixtures;
using Microsoft.AspNetCore.E2ETesting;
using OpenQA.Selenium;
using TestServer;
using Xunit.Abstractions;

namespace Microsoft.AspNetCore.Components.E2ETest.ServerExecutionTests;

// Covers a page that freezes while pausing its circuit and loses its connection before the pause completes.
// The reconnection cache stays enabled, so the server can retain a circuit it never paused.
public class ServerPauseRecoveryTests : ServerTestBase<BasicTestAppServerSiteFixture<RazorComponentEndpointsStartup<Root>>>
{
    public ServerPauseRecoveryTests(
        BrowserFixture browserFixture,
        BasicTestAppServerSiteFixture<RazorComponentEndpointsStartup<Root>> serverFixture,
        ITestOutputHelper output)
        : base(browserFixture, serverFixture, output)
    {
    }

    [Fact]
    public void ResumeRestoresPersistedStateWhenPauseResponseIsLostBeforeServerPersistsState()
    {
        var javascript = NavigateAndIncrementCounters("lose-pause-response");
        var previousRender = Browser.Exists(By.Id("persistent-counter-render")).Text;

        StartPause(javascript);

        // The server accepted the pause and is waiting for the frozen page to receive the circuit state.
        Browser.True(() => (bool)javascript.ExecuteScript("return window.simulatedFreezeSocket.droppedPersistedState"));
        Assert.Null(javascript.ExecuteScript("return window.pauseResult"));

        // The page resumes and its connection times out, but the server still waits on the old connection.
        javascript.ExecuteScript("window.simulatedFreezeSocket.timeOut(false)");
        AssertPauseFailed(javascript);

        Assert.Equal(true, Resume(javascript));
        Browser.True(() => Browser.Exists(By.Id("persistent-counter-render")).Text != previousRender);
        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.Equal("0", () => Browser.Exists(By.Id("non-persisted-counter")).Text);

        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("2", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
    }

    [Fact]
    public void ResumeReconnectsToOriginalCircuitWhenPauseRequestIsLost()
    {
        var javascript = NavigateAndIncrementCounters("lose-pause-request");
        var previousRender = Browser.Exists(By.Id("persistent-counter-render")).Text;

        StartPause(javascript);

        // The connection closes before the pause request reaches the server, which retains the original circuit.
        javascript.ExecuteScript("window.simulatedFreezeSocket.timeOut(true)");
        AssertPauseFailed(javascript);

        Assert.Equal(true, Resume(javascript));
        Browser.Equal("6", () => Browser.Exists(By.Id("non-persisted-counter")).Text);
        Assert.Equal(previousRender, Browser.Exists(By.Id("persistent-counter-render")).Text);

        Browser.Exists(By.Id("increment-non-persisted-counter")).Click();
        Browser.Equal("7", () => Browser.Exists(By.Id("non-persisted-counter")).Text);
    }

    [Fact]
    public void ResumeRequestedWhilePauseIsPendingRestoresStateAndInteractivity()
    {
        var javascript = NavigateAndIncrementCounters("lose-pause-response");
        var previousRender = Browser.Exists(By.Id("persistent-counter-render")).Text;

        StartPause(javascript);

        Browser.True(() => (bool)javascript.ExecuteScript("return window.simulatedFreezeSocket.droppedPersistedState"));
        Assert.Null(javascript.ExecuteScript("return window.pauseResult"));

        StartResume(javascript);
        Assert.Null(javascript.ExecuteScript("return window.resumeResult"));

        javascript.ExecuteScript("window.simulatedFreezeSocket.timeOut(false)");
        AssertPauseFailed(javascript);
        var resumeResult = WaitForResume(javascript);

        Assert.Equal(true, resumeResult);
        Browser.True(() => Browser.Exists(By.Id("persistent-counter-render")).Text != previousRender);
        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.Equal("0", () => Browser.Exists(By.Id("non-persisted-counter")).Text);

        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("2", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
    }

    [Fact]
    public void ResumeRetriesFailedConnectCircuitPostWithLongPolling()
    {
        Navigate("/subdir/persistent-state/disconnection?long-polling=true&fail-connect-circuit-post=true");
        Browser.Exists(By.Id("render-mode-interactive"));

        var javascript = (IJavaScriptExecutor)Browser;
        Browser.True(() => (long)javascript.ExecuteScript("return window.activeLongPollingReceivePolls") > 0);
        Browser.Equal("5", () => Browser.Exists(By.Id("non-persisted-counter")).Text);

        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Exists(By.Id("increment-non-persisted-counter")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.Equal("6", () => Browser.Exists(By.Id("non-persisted-counter")).Text);

        StartPause(javascript);
        Browser.True(() => javascript.ExecuteScript("return window.pauseResult") is not null);
        Assert.Null(javascript.ExecuteScript("return window.pauseResult.error"));
        Assert.Equal(true, javascript.ExecuteScript("return window.pauseResult.value"));

        javascript.ExecuteScript("window.failNextConnectCircuitPost = true");
        javascript.ExecuteScript("""
            window.firstReconnectResult = null;
            Blazor.reconnect().then(
                value => window.firstReconnectResult = { value },
                error => window.firstReconnectResult = { error: String(error) });
            """);

        Browser.True(() => javascript.ExecuteScript("return window.firstReconnectResult") is not null);
        var failedConnectCircuitPostCount = (long)javascript.ExecuteScript("return window.failedConnectCircuitPostCount");
        Assert.Equal(1L, failedConnectCircuitPostCount);
        Assert.NotNull(javascript.ExecuteScript("return window.firstReconnectResult.error"));
        Browser.True(() =>
            (bool)javascript.ExecuteScript("return window.longPollingReceivePollObserved") &&
            (long)javascript.ExecuteScript("return window.activeLongPollingReceivePolls") > 0);

        Assert.Equal(true, Resume(javascript));
        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.Equal("0", () => Browser.Exists(By.Id("non-persisted-counter")).Text);

        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("2", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
    }

    private IJavaScriptExecutor NavigateAndIncrementCounters(string freezeMode)
    {
        Navigate($"/subdir/persistent-state/disconnection?simulate-freeze={freezeMode}");
        Browser.Exists(By.Id("render-mode-interactive"));
        Browser.Equal("5", () => Browser.Exists(By.Id("non-persisted-counter")).Text);

        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Exists(By.Id("increment-non-persisted-counter")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.Equal("6", () => Browser.Exists(By.Id("non-persisted-counter")).Text);

        return (IJavaScriptExecutor)Browser;
    }

    private static void StartPause(IJavaScriptExecutor javascript)
    {
        javascript.ExecuteScript("""
            window.pauseResult = null;
            Blazor.pauseCircuit().then(
                value => window.pauseResult = { value },
                error => window.pauseResult = { error: String(error) });
            """);
    }

    private void AssertPauseFailed(IJavaScriptExecutor javascript)
    {
        Browser.True(() => javascript.ExecuteScript("return window.pauseResult") is not null);
        Assert.Contains(
            "WebSocket closed with status code: 1006",
            (string)javascript.ExecuteScript("return window.pauseResult.error"));
    }

    private object Resume(IJavaScriptExecutor javascript)
    {
        StartResume(javascript);
        return WaitForResume(javascript);
    }

    private static void StartResume(IJavaScriptExecutor javascript)
    {
        javascript.ExecuteScript("""
            window.resumeResult = null;
            Blazor.resumeCircuit().then(
                value => window.resumeResult = { value },
                error => window.resumeResult = { error: String(error) });
            """);
    }

    private object WaitForResume(IJavaScriptExecutor javascript)
    {
        Browser.True(() => javascript.ExecuteScript("return window.resumeResult") is not null);
        Assert.Null(javascript.ExecuteScript("return window.resumeResult.error"));
        return javascript.ExecuteScript("return window.resumeResult.value");
    }
}
