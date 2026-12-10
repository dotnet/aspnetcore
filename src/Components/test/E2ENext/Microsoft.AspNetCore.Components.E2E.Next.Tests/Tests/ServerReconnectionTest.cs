// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// A circuit keeps working after its connection drops and Blazor reconnects, with Blazor's reconnection UI or the app's.
/// </summary>
[UITest]
[RequiresCircuit]
public partial class ServerReconnectionTest : ScenarioTest
{
    [TestMethod]
    public async Task ReconnectUI()
    {
        await NavigateToScenarioAsync("circuit/reconnection");
        await Page.Locator("#increment").ClickAsync();
        await Expect(Page.Locator("#count")).ToHaveTextAsync("1");

        await using (var disconnection = await Page.DisconnectCircuitAsync())
        {
            await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();
            await disconnection.ReconnectAsync();
        }

        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
        await Page.Locator("#increment").ClickAsync();
        await Expect(Page.Locator("#count")).ToHaveTextAsync("2");
    }

    [TestMethod]
    public async Task RendersContinueAfterReconnect()
    {
        await NavigateToScenarioAsync("circuit/reconnection");
        var ticker = Page.Locator("#ticker");
        await Expect(ticker).Not.ToHaveTextAsync("0");

        await using (var disconnection = await Page.DisconnectCircuitAsync())
        {
            await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();
            await disconnection.ReconnectAsync();
        }

        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();

        // The server's timer renders the component again, without any event from the browser.
        var afterReconnect = await ticker.TextContentAsync();
        await Expect(ticker).Not.ToHaveTextAsync(afterReconnect!);
    }

    [TestMethod]
    // SignalR logs "Connection disconnected." at the Information level.
    [BlazorStartOption("circuit.logLevel", 2)]
    // The component throws while it renders, on purpose.
    [AllowErrors("Exception while rendering")]
    [AllowErrors("There was an unhandled exception on the current circuit")]
    public async Task ErrorsStopTheRenderingProcess()
    {
        await NavigateToScenarioAsync("circuit/reconnection");

        await Page.Locator("#cause-error").ClickAsync();

        await BrowserConsole.WaitForMessageAsync(message =>
            message.Level is BrowserConsoleLevel.Info && message.Text.Contains("Connection disconnected.", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task ReconnectionUI_CustomDialog_IsDisplayed()
    {
        await NavigateToScenarioAsync("circuit/reconnection?custom-reconnect-ui");
        await Page.Locator("#increment").ClickAsync();
        await Expect(Page.Locator("#count")).ToHaveTextAsync("1");
        var reconnectionUI = Page.GetReconnectionUI();

        await using (var disconnection = await Page.DisconnectCircuitAsync())
        {
            await Expect(reconnectionUI).ToBeVisibleAsync();
            await Expect(reconnectionUI).ToHaveAttributeAsync("open", "");
            Assert.AreEqual("DIALOG", await reconnectionUI.EvaluateAsync<string>("element => element.tagName"));
            await disconnection.ReconnectAsync();
        }

        await Expect(reconnectionUI).ToBeHiddenAsync();
        await Expect(reconnectionUI).Not.ToHaveAttributeAsync("open", new Regex(".*"));
        await Page.Locator("#increment").ClickAsync();
        await Expect(Page.Locator("#count")).ToHaveTextAsync("2");
    }

    [TestMethod]
    // The page sets the policy with HeadContent, which needs an interactive HeadOutlet or prerendering.
    [ExcludesPerPageInteractivity]
    public async Task ReconnectionUI_WorksWith_StrictStyleCspPolicy()
    {
        // The page sets "style-src 'self'", which the app's reconnection UI must satisfy: it has no inline styles.
        // A violation is a console error, which fails the test.
        await NavigateToScenarioAsync("circuit/reconnection?custom-reconnect-ui&strict-style-csp=true");
        await Expect(Page.Locator("meta[http-equiv='Content-Security-Policy']")).ToBeAttachedAsync();

        await using (var disconnection = await Page.DisconnectCircuitAsync())
        {
            await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();
            await disconnection.ReconnectAsync();
        }

        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
        var messages = await BrowserConsole.GetMessagesAsync();
        Assert.IsFalse(
            messages.Any(m => m.Text.Contains("Content Security Policy", StringComparison.Ordinal)),
            string.Join(Environment.NewLine, messages));
    }
}
