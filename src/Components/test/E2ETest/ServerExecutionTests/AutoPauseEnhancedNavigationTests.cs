// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Components.TestServer.RazorComponents;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure.ServerFixtures;
using Microsoft.AspNetCore.E2ETesting;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;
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

    [Theory]
    [InlineData(1500)]
    [InlineData(4000)]
    public void AutoPause_DoesNotPauseCircuitDuringEnhancedNavigationToStaticSsr(int latencyMilliseconds)
    {
        const string staticPath = "/subdir/persistent-state/auto-pause-enhanced-navigation-landing";
        Navigate("/subdir/persistent-state/server-pause?auto-pause=true&auto-pause-delay-ms=200");
        var htmlElement = Browser.Exists(By.TagName("html"));

        var javascript = (IJavaScriptExecutor)Browser;
        var chromeDriver = (ChromeDriver)Browser;
        SetNetworkLatency(chromeDriver, latencyMilliseconds);

        try
        {
            javascript.ExecuteScript("""
                const path = arguments[0];
                document.addEventListener('visibilitychange', () => {
                    if (document.visibilityState === 'hidden') {
                        window.hiddenAt = performance.now();
                    }
                });
                const fetch = window.fetch;
                window.fetch = (input, options) => {
                    if (new URL(input, document.baseURI).pathname === path) {
                        window.fetch = fetch;
                        window.staticNavigationStarted = true;
                        return fetch(input, options).then(response => {
                            window.navigationResponseAt = performance.now();
                            return response;
                        });
                    }
                    return fetch(input, options);
                };
                const pauseCircuit = Blazor.pauseCircuit;
                Blazor.pauseCircuit = async signal => {
                    try {
                        const paused = await pauseCircuit(signal);
                        window.autoPauseResult = paused;
                        return paused;
                    } catch (error) {
                        window.autoPauseResult = String(error);
                        throw error;
                    }
                };
                Blazor.navigateTo(path);
                """, staticPath);

            Browser.True(() => (bool)javascript.ExecuteScript("return window.staticNavigationStarted === true"));
            SetVisibility("hidden");
            Browser.True(() => (bool)javascript.ExecuteScript("return window.autoPauseResult !== undefined"));
            Assert.Equal(false, javascript.ExecuteScript("return window.autoPauseResult"));
            Browser.True(() => (bool)javascript.ExecuteScript("return window.navigationResponseAt !== undefined"));
            Assert.True((bool)javascript.ExecuteScript(
                "return window.hiddenAt < window.navigationResponseAt"));
            Browser.Equal("static", () => Browser.Exists(By.Id("execution-mode")).Text);
        }
        finally
        {
            SetNetworkLatency(chromeDriver, 0);
            SetVisibility("visible");
        }

        Browser.Exists(By.Id("navigate-to-auto-pause")).Click();
        Browser.False(() => htmlElement.IsStale());
        Browser.Exists(By.Id("increment-persistent-counter-count")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id("persistent-counter-count")).Text);
    }

    private static void SetNetworkLatency(ChromeDriver chromeDriver, int latencyMilliseconds)
    {
        chromeDriver.ExecuteCdpCommand("Network.emulateNetworkConditions", new Dictionary<string, object>
        {
            ["offline"] = false,
            ["latency"] = latencyMilliseconds,
            ["downloadThroughput"] = -1,
            ["uploadThroughput"] = -1,
        });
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
