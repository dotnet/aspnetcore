// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BasicTestApp.FormsTest;
using BasicTestApp.Reconnection;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure.ServerFixtures;
using Microsoft.AspNetCore.E2ETesting;
using Microsoft.Extensions.DependencyInjection;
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
    public void InputFileChangeIsDeliveredAfterReconnect()
    {
        Browser.MountTestComponent<InputFileComponent>();
        var filePath = Path.GetTempFileName();
        const string contents = "Selected while disconnected, read after reconnect.";
        File.WriteAllText(filePath, contents);
        var javascript = (IJavaScriptExecutor)Browser;

        try
        {
            Browser.True(() => (bool)javascript.ExecuteScript("""
                const input = document.getElementById('input-file');
                return input?._blazorInputFileNextFileId === 0;
                """));

            javascript.ExecuteScript("""
                const handler = Blazor.defaultReconnectionHandler;
                window.restoreInputFileReconnectionHandler = () => handler.onConnectionDown = onConnectionDown;
                const onConnectionDown = handler.onConnectionDown;
                handler.onConnectionDown = () => {};
                """);

            // WebDriver cannot disconnect only the circuit transport.
            Assert.Equal(true, javascript.ExecuteAsyncScript("""
                const done = arguments[0];
                Blazor._internal.forceCloseConnection().then(() => done(true), error => done(error.message));
                """));

            var input = Browser.Exists(By.Id("input-file"));
            input.SendKeys(filePath);
            Browser.Equal("0", () => Browser.Exists(By.Id("file-change-count")).Text);

            Assert.Equal(true, javascript.ExecuteAsyncScript("""
                const done = arguments[0];
                Blazor.reconnect().then(done, error => done(error.message));
                """));

            var fileContainer = Browser.Exists(By.Id($"file-{Path.GetFileName(filePath)}"));
            Browser.Equal(contents, () => fileContainer.FindElement(By.Id("file-content")).Text);
            Browser.Equal("1", () => Browser.Exists(By.Id("file-change-count")).Text);
            Browser.Equal("1", () => Browser.Exists(By.Id("file-count")).Text);
        }
        finally
        {
            javascript.ExecuteScript("window.restoreInputFileReconnectionHandler?.(); delete window.restoreInputFileReconnectionHandler;");
            File.Delete(filePath);
        }
    }

    [Fact]
    public async Task InputFileChangeIsDiscardedWhenRemovedWhileDisconnected()
    {
        Browser.MountTestComponent<InputFileRemovalComponent>();
        var javascript = (IJavaScriptExecutor)Browser;
        var filePath = Path.GetTempFileName();

        try
        {
            File.WriteAllText(filePath, "The removed input must not deliver this selection.");
            Browser.True(() => (bool)javascript.ExecuteScript("""
                return document.getElementById('removable-input-file')?._blazorInputFileNextFileId === 0;
                """));
            javascript.ExecuteScript("""
                const handler = Blazor.defaultReconnectionHandler;
                const onConnectionDown = handler.onConnectionDown;
                const invokeMethodAsync = DotNet.DotNetObject.prototype.invokeMethodAsync;
                window.offlineInputNotifications = 0;
                window.offlineInputRejections = [];
                const onRejection = event => window.offlineInputRejections.push(String(event.reason));
                window.addEventListener('unhandledrejection', onRejection);
                handler.onConnectionDown = () => {};
                DotNet.DotNetObject.prototype.invokeMethodAsync = function(method, ...args) {
                    if (method === 'NotifyChange') {
                        window.offlineInputNotifications++;
                    }
                    return invokeMethodAsync.call(this, method, ...args);
                };
                window.restoreOfflineInputTest = () => {
                    handler.onConnectionDown = onConnectionDown;
                    DotNet.DotNetObject.prototype.invokeMethodAsync = invokeMethodAsync;
                    window.removeEventListener('unhandledrejection', onRejection);
                };
                """);
            Assert.Equal(true, javascript.ExecuteAsyncScript("""
                const done = arguments[0];
                Blazor._internal.forceCloseConnection().then(() => done(true), error => done(error.message));
                """));
            var input = Browser.Exists(By.Id("removable-input-file"));
            input.SendKeys(filePath);

            var gate = _serverFixture.Host.Services.GetRequiredService<InputFileRemovalGate>();
            await gate.RemoveAsync();

            // The server render is buffered; the original input must still exist in the browser.
            Assert.True((bool)javascript.ExecuteScript("return document.getElementById('removable-input-file').isConnected;"));
            Assert.Equal(true, javascript.ExecuteAsyncScript("""
                const done = arguments[0];
                Blazor.reconnect().then(done, error => done(error.message));
                """));
            Browser.Exists(By.Id("input-file-removed"));
            javascript.ExecuteAsyncScript("""
                const done = arguments[0];
                const channel = new MessageChannel();
                channel.port1.onmessage = () => {
                    channel.port1.close();
                    channel.port2.close();
                    done();
                };
                channel.port2.postMessage(null);
                """);
            Assert.Equal(0L, javascript.ExecuteScript("return window.offlineInputNotifications;"));
            Assert.Equal("", javascript.ExecuteScript("return window.offlineInputRejections.join('\\n');"));
            Browser.Equal("0", () => Browser.Exists(By.Id("removed-file-change-count")).Text);
        }
        finally
        {
            javascript.ExecuteScript("window.restoreOfflineInputTest?.(); delete window.restoreOfflineInputTest;");
            File.Delete(filePath);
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
}
