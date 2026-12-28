// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BasicTestApp.Reconnection;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure.ServerFixtures;
using Microsoft.AspNetCore.E2ETesting;
using OpenQA.Selenium;
using TestServer;
using Xunit.Abstractions;

namespace Microsoft.AspNetCore.Components.E2ETest.ServerExecutionTests;

public class ServerReconnectionTest : ServerTestBase<BasicTestAppServerSiteFixture<ServerStartup>>
{
    public ServerReconnectionTest(
        BrowserFixture browserFixture,
        BasicTestAppServerSiteFixture<ServerStartup> serverFixture,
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
    public void FailedPause_RetryReconnectsAndPreservesInteractivity()
    {
        Browser.Exists(By.Id("increment")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id("count")).Text);

        var javascript = (IJavaScriptExecutor)Browser;
        // WebDriver cannot fail one WebSocket send. Fail the actual pause RPC at the transport boundary.
        var error = (string)javascript.ExecuteAsyncScript(@"
            const callback = arguments[arguments.length - 1];
            const send = WebSocket.prototype.send;
            WebSocket.prototype.send = function(data) {
                WebSocket.prototype.send = send;
                throw new Error('Test pause transport failure');
            };
            Blazor.pauseCircuit().then(
                () => callback('Pause unexpectedly succeeded'),
                error => callback(String(error))
            ).finally(() => WebSocket.prototype.send = send);
        ");
        Assert.Contains("Test pause transport failure", error);

        IWebElement RetryButton() => Browser.Exists(By.Id("components-reconnect-modal"))
            .GetShadowRoot().FindElements(By.CssSelector("button")).ElementAt(0);
        IWebElement ResumeButton() => Browser.Exists(By.Id("components-reconnect-modal"))
            .GetShadowRoot().FindElements(By.CssSelector("button")).ElementAt(1);

        Browser.True(() => RetryButton().Displayed && RetryButton().Enabled);
        Browser.False(() => ResumeButton().Displayed);
        javascript.ExecuteScript(@"
            const send = WebSocket.prototype.send;
            WebSocket.prototype.send = function(data) {
                WebSocket.prototype.send = send;
                throw new Error('Test retry transport failure');
            };
        ");
        RetryButton().Click();
        Browser.True(() => Browser.Exists(By.Id("components-reconnect-modal")).GetShadowRoot()
            .FindElement(By.CssSelector("p")).Text.StartsWith("Failed to rejoin.", StringComparison.Ordinal));
        Browser.True(() => RetryButton().Displayed && RetryButton().Enabled);
        Browser.False(() => ResumeButton().Displayed);
        RetryButton().Click();

        Browser.Equal("none", () => Browser.Exists(By.Id("components-reconnect-modal")).GetCssValue("display"));
        Browser.Exists(By.Id("increment")).Click();
        Browser.Equal("2", () => Browser.Exists(By.Id("count")).Text);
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
}
