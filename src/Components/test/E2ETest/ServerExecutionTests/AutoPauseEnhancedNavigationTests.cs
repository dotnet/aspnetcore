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

public class AutoPauseEnhancedNavigationTests : AutoPauseTestBase<App>
{
    public AutoPauseEnhancedNavigationTests(
        BrowserFixture browserFixture,
        BasicTestAppServerSiteFixture<RazorComponentEndpointsStartup<App>> serverFixture,
        ITestOutputHelper output)
        : base(browserFixture, serverFixture, output)
    {
        serverFixture.AdditionalArguments.AddRange("--DisableReconnectionCache", "true");
    }

    [Fact]
    public void AutoPause_DoesNotPauseCircuitDuringEnhancedNavigationToStaticSsr()
    {
        const string staticPath = "/subdir/persistent-state/auto-pause-enhanced-navigation-landing";
        var javascript = (IJavaScriptExecutor)Browser;
        Navigate(staticPath);
        // The default inactivity timeout is shorter than the AutoPause retry delay.
        javascript.ExecuteScript("sessionStorage.setItem('keep-circuit-alive', 'true')");

        try
        {
            Navigate("/subdir/persistent-state/server-pause?auto-pause=true&auto-pause-delay-ms=200");
            var htmlElement = Browser.Exists(By.TagName("html"));
            Browser.True(() => !string.IsNullOrEmpty(Browser.Exists(By.Id("circuit-id")).Text));
            var circuitId = Browser.Exists(By.Id("circuit-id")).Text;
            Browser.Exists(By.Id("increment-non-persisted-counter")).Click();
            Browser.Equal("6", () => Browser.Exists(By.Id("non-persisted-counter")).Text);
            Browser.True(() => (bool)javascript.ExecuteScript("return typeof Blazor.pauseCircuit === 'function'"));

            javascript.ExecuteScript("""
                const path = arguments[0];
                const probe = window.autoPauseProbe = { attempts: [] };
                const fetch = window.fetch;
                window.fetch = async (input, options) => {
                    const pathname = new URL(input, document.baseURI).pathname;
                    if (pathname === path && !probe.releaseNavigation) {
                        const gate = new Promise(resolve => probe.releaseNavigation = resolve);
                        const response = await fetch(input, options);
                        await gate;
                        probe.responseReleased = true;
                        return response;
                    }
                    if (pathname === '/subdir/_blazor/disconnect' && options?.method === 'POST') {
                        probe.disposing = true;
                        const response = await fetch(input, options);
                        probe.disconnected = response.ok;
                        return response;
                    }
                    return await fetch(input, options);
                };
                const pauseCircuit = Blazor.pauseCircuit;
                Blazor.pauseCircuit = async signal => {
                    const attempt = {
                        responseReleased: probe.responseReleased === true,
                        staticPage: document.getElementById('execution-mode')?.textContent.trim() === 'static',
                        disposing: probe.disposing === true,
                    };
                    probe.attempts.push(attempt);
                    try {
                        return attempt.result = await pauseCircuit(signal);
                    } catch (error) {
                        attempt.result = String(error);
                        throw error;
                    }
                };
                probe.restore = () => {
                    probe.releaseNavigation?.();
                    window.fetch = fetch;
                    Blazor.pauseCircuit = pauseCircuit;
                };
                Blazor.navigateTo(path);
                """, staticPath);

            Browser.True(() => (bool)javascript.ExecuteScript("return !!window.autoPauseProbe.releaseNavigation"));
            SetVisibility("hidden");
            Browser.True(() => (bool)javascript.ExecuteScript("return window.autoPauseProbe.attempts[0]?.result !== undefined"));
            Assert.Equal(false, javascript.ExecuteScript("return window.autoPauseProbe.attempts[0].result"));
            Assert.Equal(false, javascript.ExecuteScript("return window.autoPauseProbe.attempts[0].responseReleased"));
            javascript.ExecuteScript("window.autoPauseProbe.releaseNavigation()");

            Browser.Equal("static", () => Browser.Exists(By.Id("execution-mode")).Text);
            Browser.True(() => (bool)javascript.ExecuteScript("""
                return window.autoPauseProbe.attempts.some(attempt =>
                    attempt.staticPage && !attempt.disposing && attempt.result !== undefined);
                """));
            Assert.Equal(false, javascript.ExecuteScript("""
                return window.autoPauseProbe.attempts.find(attempt =>
                    attempt.staticPage && !attempt.disposing && attempt.result !== undefined).result;
                """));
            Browser.True(() => (bool)javascript.ExecuteScript("return window.autoPauseProbe.disconnected !== undefined"), TimeSpan.FromSeconds(30));
            Assert.Equal(true, javascript.ExecuteScript("return window.autoPauseProbe.disconnected"));
            Assert.Equal("hidden", javascript.ExecuteScript("return document.visibilityState"));
            SetVisibility("visible");

            Browser.Exists(By.Id("navigate-to-auto-pause")).Click();
            Browser.False(() => htmlElement.IsStale());
            Browser.True(() =>
            {
                var newCircuitId = Browser.Exists(By.Id("circuit-id")).Text;
                return !string.IsNullOrEmpty(newCircuitId) && newCircuitId != circuitId;
            });
            Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
            Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        }
        finally
        {
            javascript.ExecuteScript("""
                window.autoPauseProbe?.restore();
                delete window.autoPauseProbe;
                sessionStorage.removeItem('keep-circuit-alive');
                """);
            SetVisibility("visible");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AutoPause_StartsWhenInteractiveServerStartsAfterEnhancedNavigation(bool streaming)
    {
        Navigate("/subdir/persistent-state/auto-pause-enhanced-navigation-landing");
        var htmlElement = Browser.Exists(By.TagName("html"));

        var linkId = streaming ? "navigate-to-streaming-auto-pause" : "navigate-to-auto-pause";
        Browser.Exists(By.Id(linkId)).Click();
        Browser.Exists(By.Id("increment-persistent-counter-count"));
        Browser.False(() => htmlElement.IsStale());

        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.Exists(By.Id("increment-non-persisted-counter")).Click();
        Browser.Equal("6", () => Browser.Exists(By.Id("non-persisted-counter")).Text);

        SetVisibility("hidden");
        WaitForPausedUI();

        SetVisibility("visible");
        WaitForResumedUI();

        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
        Browser.Equal("0", () => Browser.Exists(By.Id("non-persisted-counter")).Text);
        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("2", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
    }

}
