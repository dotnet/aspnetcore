// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;
using Components.TestServer.RazorComponents;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure.ServerFixtures;
using OpenQA.Selenium;
using OpenQA.Selenium.BiDi;
using OpenQA.Selenium.BiDi.Log;
using OpenQA.Selenium.Firefox;
using OpenQA.Selenium.Support.UI;
using TestServer;

namespace Microsoft.AspNetCore.Components.E2ETests.ServerRenderingTests;

public class InteropImportNavigationTest(BasicTestAppServerSiteFixture<RazorComponentEndpointsStartup<App>> serverFixture)
    : IClassFixture<BasicTestAppServerSiteFixture<RazorComponentEndpointsStartup<App>>>
{
    [RequiresFirefoxFact]
    public async Task LeavingDuringModuleImportDoesNotCauseUnhandledWebSocketRejection()
    {
        const string closedSocketMessage = "WebSocket is not in the OPEN state";
        var options = new FirefoxOptions { PageLoadStrategy = PageLoadStrategy.Eager, UseWebSocketUrl = true };
        options.AddArgument("-headless");
        if (Environment.GetEnvironmentVariable("TEST_FIREFOX_BINARY") is { Length: > 0 } firefoxBinary)
        {
            options.BinaryLocation = firefoxBinary;
        }

        using var firefox = new FirefoxDriver(options);
        await using var bidi = await firefox.AsBiDiAsync();
        var unhandledRejections = new ConcurrentQueue<string>();
        var completionSendObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var subscription = await bidi.Log.EntryAdded.SubscribeAsync(entry =>
        {
            if (entry.Text is not { } text || !text.Contains(closedSocketMessage, StringComparison.Ordinal))
            {
                return;
            }

            if (entry is JavascriptEntryAddedEventArgs)
            {
                unhandledRejections.Enqueue(text);
                completionSendObserved.TrySetResult();
            }
            else if (entry is ConsoleEntryAddedEventArgs &&
                text.Contains("Failed to send the JS interop result:", StringComparison.Ordinal))
            {
                completionSendObserved.TrySetResult();
            }
        });

        using var client = new HttpClient { BaseAddress = serverFixture.RootUri };
        var wait = new WebDriverWait(firefox, TimeSpan.FromSeconds(15));
        var token = Guid.NewGuid().ToString("N");
        firefox.Navigate().GoToUrl(new Uri(serverFixture.RootUri, $"/subdir/interop-import-navigation?token={token}"));
        var importButton = wait.Until(browser => browser.FindElement(By.Id("import-module")));

        importButton.Click();
        wait.Until(_ =>
        {
            using var response = JsonDocument.Parse(client.GetStringAsync(
                $"/subdir/autopause-test/started/{token}").GetAwaiter().GetResult());
            return response.RootElement.GetProperty("started").GetBoolean();
        });
        firefox.Navigate().GoToUrl(new Uri(serverFixture.RootUri, "/subdir/interactive?server=1"));

        wait.Until(browser => browser.FindElement(By.Id("is-interactive-server")).Text == "True");
        firefox.FindElement(By.Id("increment-server")).Click();
        wait.Until(browser => browser.FindElement(By.Id("count-server")).Text == "1");
        await completionSendObserved.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Empty(unhandledRejections);
    }

    private sealed class RequiresFirefoxFactAttribute : FactAttribute
    {
        public RequiresFirefoxFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("RUN_COMPONENTS_FIREFOX_TESTS") != "true")
            {
                Skip = "Set RUN_COMPONENTS_FIREFOX_TESTS=true to run tests that require Firefox.";
            }
        }
    }
}
