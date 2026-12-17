// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright.TestAdapter;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace TestApp.E2E.Tests.Tests;

public partial class BrowserConfigurationTests : BrowserTest
{
    [TestMethod]
    public async Task ConfigurationIsProvidedByPlaywrightTestAdapter()
    {
        Assert.AreEqual(PlaywrightSettingsProvider.BrowserName, BrowserName);

        var originalBrowser = Environment.GetEnvironmentVariable("BROWSER");
        try
        {
            Environment.SetEnvironmentVariable(
                "BROWSER",
                BrowserName is "firefox" ? "chromium" : "firefox");
            var secondTestInstance = new BrowserTestProbe();

            await secondTestInstance.InitializeAsync();

            Assert.AreEqual(BrowserName, secondTestInstance.BrowserName);
        }
        finally
        {
            Environment.SetEnvironmentVariable("BROWSER", originalBrowser);
        }
    }

    // A browser that disconnects, for example because its process crashed, doesn't fail the tests after it.
    [TestMethod]
    public async Task DisconnectedBrowser_IsReplacedForTheNextTest()
    {
        var disconnected = Browser;
        await disconnected.CloseAsync();

        var nextTest = new BrowserTestProbe();
        await nextTest.InitializeAsync();

        Assert.AreNotSame(disconnected, nextTest.Browser);
        Assert.IsTrue(nextTest.Browser.IsConnected);
    }

    private sealed class BrowserTestProbe : BrowserTest
    {
        public Task InitializeAsync() => InitializeCoreAsync();
    }
}
