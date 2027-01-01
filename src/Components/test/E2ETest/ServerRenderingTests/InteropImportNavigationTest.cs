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
        const string disposedDispatcherMessage = "The circuit associated with this dispatcher is no longer available";
        var options = new FirefoxOptions { PageLoadStrategy = PageLoadStrategy.Eager, UseWebSocketUrl = true };
        options.AddArgument("-headless");
        if (Environment.GetEnvironmentVariable("TEST_FIREFOX_BINARY") is { Length: > 0 } firefoxBinary)
        {
            options.BinaryLocation = firefoxBinary;
        }

        using var firefox = new FirefoxDriver(options);
        await using var bidi = await firefox.AsBiDiAsync();
        var navigationToken = Guid.NewGuid().ToString("N");
        var importUrl = new Uri(serverFixture.RootUri, $"/subdir/autopause-test/js-gate/{navigationToken}").AbsoluteUri;
        var importCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var networkSubscription = await bidi.Network.FetchError.SubscribeAsync(entry =>
        {
            if (entry.Request.Url == importUrl)
            {
                importCanceled.TrySetResult();
            }
        });

        var unhandledRejections = new ConcurrentQueue<string>();
        var completionSendObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var subscription = await bidi.Log.EntryAdded.SubscribeAsync(entry =>
        {
            if (entry.Text is not { } text)
            {
                return;
            }

            var isClosedSocket = text.Contains(closedSocketMessage, StringComparison.Ordinal);
            if (entry is JavascriptEntryAddedEventArgs &&
                (isClosedSocket || text.Contains(disposedDispatcherMessage, StringComparison.Ordinal)))
            {
                unhandledRejections.Enqueue(text);
                if (isClosedSocket)
                {
                    completionSendObserved.TrySetResult();
                }
            }
            else if (isClosedSocket && entry is ConsoleEntryAddedEventArgs &&
                text.Contains("Failed to send the JS interop result:", StringComparison.Ordinal))
            {
                completionSendObserved.TrySetResult();
            }
        });

        using var client = new HttpClient { BaseAddress = serverFixture.RootUri };
        var timeout = TimeSpan.FromSeconds(15);
        var wait = new WebDriverWait(firefox, timeout);
        var controlToken = Guid.NewGuid().ToString("N");
        firefox.Navigate().GoToUrl(new Uri(serverFixture.RootUri,
            $"/subdir/interop-import-navigation?token={controlToken}&suppress-autostart&closeSocketBeforeCompletion=true"));
        var script = (IJavaScriptExecutor)firefox;
        // Run in the page's realm so SignalR uses this WebSocket constructor.
        script.ExecuteScript("const script = document.createElement('script'); script.textContent = arguments[0]; document.head.append(script);", """
            let circuitSocket;
            window.WebSocket = class extends WebSocket {
                constructor(...args) {
                    super(...args);
                    if (new URL(this.url).pathname.endsWith('/_blazor')) {
                        circuitSocket = this;
                    }
                }
            };
            window.importAndCloseSocket = async path => {
                try {
                    return await import(path);
                } finally {
                    // Force the real socket into CLOSING before Blazor sends the result.
                    circuitSocket.close();
                }
            };
            """);
        wait.Until(browser => browser.FindElement(By.Id("call-blazor-start"))).Click();
        StartImport(controlToken);
        using var releaseResponse = await client.PostAsync($"/subdir/autopause-test/release/{controlToken}", content: null);
        releaseResponse.EnsureSuccessStatusCode();
        await completionSendObserved.Task.WaitAsync(timeout);
        Assert.Empty(unhandledRejections);

        firefox.Navigate().GoToUrl(new Uri(serverFixture.RootUri, $"/subdir/interop-import-navigation?token={navigationToken}"));
        StartImport(navigationToken);
        firefox.Navigate().GoToUrl(new Uri(serverFixture.RootUri, "/subdir/interactive?server=1"));
        await importCanceled.Task.WaitAsync(timeout);

        wait.Until(browser => browser.FindElement(By.Id("is-interactive-server")).Text == "True");
        firefox.FindElement(By.Id("increment-server")).Click();
        wait.Until(browser => browser.FindElement(By.Id("count-server")).Text == "1");
        Assert.Empty(unhandledRejections);

        void StartImport(string importToken)
        {
            wait.Until(browser => browser.FindElement(By.Id("import-module"))).Click();
            wait.Until(_ =>
            {
                using var response = JsonDocument.Parse(client.GetStringAsync(
                    $"/subdir/autopause-test/started/{importToken}").GetAwaiter().GetResult());
                return response.RootElement.GetProperty("started").GetBoolean();
            });
        }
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
