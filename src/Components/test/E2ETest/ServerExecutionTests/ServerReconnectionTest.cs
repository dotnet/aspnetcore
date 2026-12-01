// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Globalization;
using BasicTestApp;
using BasicTestApp.Reconnection;
using BasicTestApp.RouterTest;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure.ServerFixtures;
using Microsoft.AspNetCore.E2ETesting;
using Microsoft.Extensions.DependencyInjection;
using OpenQA.Selenium;
using TestServer;
using Xunit.Abstractions;

namespace Microsoft.AspNetCore.Components.E2ETest.ServerExecutionTests;

public class ServerReconnectionTest : ServerTestBase<BasicTestAppServerSiteFixture<DelayedWebSocketServerStartup>>
{
    public ServerReconnectionTest(
        BrowserFixture browserFixture,
        BasicTestAppServerSiteFixture<DelayedWebSocketServerStartup> serverFixture,
        ITestOutputHelper output)
        : base(browserFixture, serverFixture, output)
    {
    }

    protected override void InitializeAsyncCore()
    {
        Navigate(ServerPathBase);
        Browser.MountTestComponent<ReconnectionComponent>();
        Browser.Exists(By.Id("count"));
    }

    [Fact]
    public void ReconnectUI()
    {
        Browser.Exists(By.Id("increment")).Click();

        var javascript = (IJavaScriptExecutor)Browser;
        javascript.ExecuteScript("Blazor._internal.forceCloseConnection()");

        // We should see the 'reconnecting' UI appear
        Browser.Equal("block", () => Browser.Exists(By.Id("components-reconnect-modal")).GetCssValue("display"));

        // Then it should disappear
        Browser.Equal("none", () => Browser.Exists(By.Id("components-reconnect-modal")).GetCssValue("display"));

        Browser.Exists(By.Id("increment")).Click();

        // Can dispatch events after reconnect
        Browser.Equal("2", () => Browser.Exists(By.Id("count")).Text);
    }

    [Fact]
    public void UnacknowledgedInteractionStartsReconnectionBeforeServerTimeout()
    {
        var startup = _serverFixture.Host.Services.GetRequiredService<DelayedWebSocketServerStartup>();
        var reconnectModal = By.Id("components-reconnect-modal");

        Browser.MountTestComponent<AsyncEventHandlerComponent>();
        Browser.Exists(By.Id("tick")).Click();
        Browser.Equal("Started", () => Browser.Exists(By.Id("state")).Text);
        var observation = Stopwatch.StartNew();
        Browser.True(() => observation.Elapsed >= TimeSpan.FromSeconds(3));
        Assert.DoesNotContain(Browser.FindElements(reconnectModal), element => element.GetCssValue("display") is not "none");
        Browser.Exists(By.Id("tock")).Click();
        Browser.Equal("Stopped", () => Browser.Exists(By.Id("state")).Text);

        Browser.MountTestComponent<ReconnectionComponent>();
        Browser.Exists(By.Id("increment")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id("count")).Text);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var count = Browser.Exists(By.Id("count")).Text;
            try
            {
                startup.PauseIncomingMessages();
                Browser.Exists(By.Id("increment")).Click();

                Browser.True(
                    () => Browser.FindElements(reconnectModal).Any(element =>
                        element.GetShadowRoot().FindElement(By.CssSelector(".components-reconnect-overlay")).Displayed),
                    TimeSpan.FromSeconds(3),
                    "An unacknowledged interaction should show the reconnect UI before the server timeout.");
                Assert.Equal(count, Browser.Exists(By.Id("count")).Text);
            }
            finally
            {
                startup.ResumeIncomingMessages();
            }

            Browser.Equal("none", () => Browser.Exists(reconnectModal).GetCssValue("display"));
            var reconnectedCount = int.Parse(Browser.Exists(By.Id("count")).Text, CultureInfo.InvariantCulture);
            Browser.Exists(By.Id("increment")).Click();
            Browser.Equal((reconnectedCount + 1).ToString(CultureInfo.InvariantCulture), () => Browser.Exists(By.Id("count")).Text);
        }
    }

    [Fact]
    public async Task LongPollingReconnectsBeforeRetiredRequestsComplete()
    {
        Navigate($"{ServerPathBase}?longPollingReconnection");
        var app = Browser.MountTestComponent<CounterComponent>();
        var count = app.FindElement(By.CssSelector("p"));
        Browser.Equal("Current count: 0", () => count.Text);
        app.FindElement(By.Id("counter")).Click();
        Browser.Equal("Current count: 1", () => count.Text);

        var javascript = (IJavaScriptExecutor)Browser;
        var originalConnectionId = Assert.IsType<string>(javascript.ExecuteScript(
            "return longPollingReconnectionConnections[0].connection.connectionId;"));
        var startup = _serverFixture.Host.Services.GetRequiredService<DelayedWebSocketServerStartup>();
        var delay = startup.PauseLongPollingRequests();
        try
        {
            app.FindElement(By.Id("counter")).Click();
            await delay.PostStarted.WaitAsync(TimeSpan.FromSeconds(10));
            await delay.DeleteStarted.WaitAsync(TimeSpan.FromSeconds(3));

            Browser.True(
                () => Browser.FindElements(By.Id("components-reconnect-modal")).Any(element =>
                    element.GetShadowRoot().FindElement(By.CssSelector(".components-reconnect-overlay")).Displayed),
                TimeSpan.FromSeconds(3),
                "The acknowledgement timeout should show reconnect UI without waiting for the delivery POST or cleanup DELETE.");
            Assert.False(delay.PostCompleted.IsCompleted);
            Assert.False(delay.DeleteCompleted.IsCompleted);
            Browser.Equal("Current count: 1", () => count.Text);

            Browser.Equal("none", () => Browser.Exists(By.Id("components-reconnect-modal")).GetCssValue("display"));
            Browser.True(() => (bool)javascript.ExecuteScript(
                "return longPollingReconnectionConnections.length === 2 && " +
                "longPollingReconnectionConnections[1].connection.state === 'Connected';"));
            Assert.NotEqual(originalConnectionId, Assert.IsType<string>(javascript.ExecuteScript(
                "return longPollingReconnectionConnections[1].connection.connectionId;")));
            Assert.False((bool)javascript.ExecuteScript("return longPollingReconnectionConnections[0].closed;"));
            app.FindElement(By.Id("counter")).Click();
            Browser.Equal("Current count: 2", () => count.Text);
            Assert.False(delay.PostCompleted.IsCompleted);
            Assert.False(delay.DeleteCompleted.IsCompleted);

            startup.ResumeLongPollingRequests();
            await Task.WhenAll(delay.PostCompleted, delay.DeleteCompleted).WaitAsync(TimeSpan.FromSeconds(10));
            Browser.True(() => (bool)javascript.ExecuteScript("return longPollingReconnectionConnections[0].closed;"));
            Browser.Equal("none", () => Browser.Exists(By.Id("components-reconnect-modal")).GetCssValue("display"));

            // Stale delivery and onclose must not affect the replacement's renderer.
            Browser.Equal("Current count: 2", () => count.Text);
            app.FindElement(By.Id("counter")).Click();
            Browser.Equal("Current count: 3", () => count.Text);
            Assert.Equal(2L, javascript.ExecuteScript("return longPollingReconnectionConnections.length;"));
            Assert.Equal("none", Browser.Exists(By.Id("blazor-error-ui")).GetCssValue("display"));
        }
        finally
        {
            startup.ResumeLongPollingRequests();
            if (delay.PostStarted.IsCompleted)
            {
                await delay.PostCompleted.WaitAsync(TimeSpan.FromSeconds(10));
            }
            if (delay.DeleteStarted.IsCompleted)
            {
                await delay.DeleteCompleted.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }
    }

    [Fact]
    public void RendersContinueAfterReconnect()
    {
        var selector = By.Id("ticker");
        var element = Browser.Exists(selector);

        var initialValue = element.Text;

        var javascript = (IJavaScriptExecutor)Browser;
        javascript.ExecuteScript("Blazor._internal.forceCloseConnection()");

        // We should see the 'reconnecting' UI appear
        Browser.Equal("block", () => Browser.Exists(By.Id("components-reconnect-modal")).GetCssValue("display"));

        // Then it should disappear
        Browser.Equal("none", () => Browser.Exists(By.Id("components-reconnect-modal")).GetCssValue("display"));

        // We should receive a render that occurred while disconnected
        var currentValue = Browser.Exists(selector).Text;
        Assert.NotEqual(initialValue, currentValue);

        // Verify it continues to tick
        Thread.Sleep(5);
        Browser.False(() => Browser.Exists(selector).Text == currentValue);
    }

    [Fact]
    public void ErrorsStopTheRenderingProcess()
    {
        Browser.Exists(By.Id("cause-error")).Click();
        Browser.True(() => Browser.Manage().Logs.GetLog(LogType.Browser)
            .Any(l => l.Level == LogLevel.Info && l.Message.Contains("Connection disconnected.")));
    }

    [Fact]
    public void RapidBackFollowedByInternalNavigationPreservesGuardedBackHistory()
    {
        var startup = _serverFixture.Host.Services.GetRequiredService<DelayedWebSocketServerStartup>();
        var app = Browser.MountTestComponent<NavigationManagerComponent>();
        var initialUri = Browser.Url;
        Browser.Equal(initialUri, () => app.FindElement(By.Id("test-info")).Text);

        app.FindElement(By.Id("internal-link-navigation")).Click();
        Browser.Equal("1", () => app.FindElement(By.Id("location-changed-count")).Text);
        var firstInternalUri = Browser.Url;
        var expectedAfterInternalNav = $"{_serverFixture.RootUri}subdir/some-path-1";

        app.FindElement(By.Id("increment-link-navigation-index")).Click();
        Browser.Equal("/some-path-1", () => app.FindElement(By.Id("internal-link-navigation")).Text);

        try
        {
            // Gate server acknowledgements so Back's OnLocationChanged remains unacknowledged when the internal link is clicked.
            startup.PauseIncomingMessages();
            Browser.Navigate().Back();
            Browser.Equal(initialUri, () => Browser.Url);
            Assert.Equal(firstInternalUri, app.FindElement(By.Id("test-info")).Text);

            app.FindElement(By.Id("internal-link-navigation")).Click();
            // Observe the client-side navigation before allowing either OnLocationChanged acknowledgement to complete.
            Browser.Equal(expectedAfterInternalNav, () => Browser.Url);
            Assert.Equal(firstInternalUri, app.FindElement(By.Id("test-info")).Text);
        }
        finally
        {
            startup.ResumeIncomingMessages();
        }

        Browser.Equal(expectedAfterInternalNav, () => app.FindElement(By.Id("test-info")).Text);
        Browser.Equal("3", () => app.FindElement(By.Id("location-changed-count")).Text);
        Browser.Equal(expectedAfterInternalNav, () => Browser.Url);

        app.FindElement(By.Id("add-navigation-lock")).Click();
        Browser.Exists(By.CssSelector("#navigation-lock-0 > input.block-internal-navigation")).Click();
        Browser.Equal("true", () => Browser.FindElement(By.CssSelector("#navigation-lock-0 > input.navigation-lock-ready")).GetDomProperty("value"));

        Browser.Navigate().Back();
        Browser.Exists(By.CssSelector("#navigation-lock-0 > div.blocking-controls"));
        Browser.Equal(expectedAfterInternalNav, () => Browser.Url);

        Browser.FindElement(By.CssSelector("#navigation-lock-0 > div.blocking-controls > button.navigation-continue")).Click();
        Browser.Equal(initialUri, () => app.FindElement(By.Id("test-info")).Text);
        Browser.Equal(initialUri, () => Browser.Url);
    }
}
