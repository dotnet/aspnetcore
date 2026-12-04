// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Globalization;
using System.Threading.Tasks;
using Components.TestServer.RazorComponents;
using Microsoft.AspNetCore.Components.E2ETest;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure.ServerFixtures;
using Microsoft.AspNetCore.E2ETesting;
using Microsoft.AspNetCore.InternalTesting;
using OpenQA.Selenium;
using OpenQA.Selenium.BiDi;
using OpenQA.Selenium.DevTools;
using OpenQA.Selenium.Support.Extensions;
using TestServer;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Microsoft.AspNetCore.Components.E2ETests.ServerRenderingTests;

[CollectionDefinition(nameof(EnhancedNavigationTest), DisableParallelization = true)]
public class EnhancedNavigationTest : ServerTestBase<BasicTestAppServerSiteFixture<RazorComponentEndpointsStartup<App>>>
{
    public EnhancedNavigationTest(
        BrowserFixture browserFixture,
        BasicTestAppServerSiteFixture<RazorComponentEndpointsStartup<App>> serverFixture,
        ITestOutputHelper output)
        : base(browserFixture, serverFixture, output)
    {
    }

    // One of the tests here makes use of the streaming rendering page, which uses global state
    // so we can't run at the same time as other such tests
    public override Task InitializeAsync()
        => InitializeAsync(BrowserFixture.StreamingContext);

    [Fact]
    public void CanNavigateToAnotherPageWhilePreservingCommonDOMElements()
    {
        Navigate($"{ServerPathBase}/nav");

        var h1Elem = Browser.Exists(By.TagName("h1"));
        Browser.Equal("Hello", () => h1Elem.Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("Streaming")).Click();

        // Important: we're checking the *same* <h1> element as earlier, showing that we got to the
        // destination, and it's done so without a page load, and it preserved the element
        Browser.Equal("Streaming Rendering", () => h1Elem.Text);

        // We have to make the response finish otherwise the test will fail when it tries to dispose the server
        Browser.FindElement(By.Id("end-response-link")).Click();
    }

    [Fact]
    public void CanNavigateToAnHtmlPageWithAnErrorStatus()
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("Error page with 404 content")).Click();
        Browser.Equal("404", () => Browser.Exists(By.TagName("h1")).Text);
    }

    [Fact]
    public void DisplaysStatusCodeIfResponseIsErrorWithNoContent()
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("Error page with no content")).Click();
        Browser.Equal("Error: 404 Not Found", () => Browser.Exists(By.TagName("html")).Text);
    }

    [Fact]
    public void CanNavigateToNonHtmlResponse()
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("Non-HTML page")).Click();
        Browser.Equal("Hello, this is plain text", () => Browser.Exists(By.TagName("html")).Text);

        //Check if the fall back because of the non-html response sends a warning
        var logs = Browser.GetBrowserLogs(LogLevel.Warning);
        Assert.Contains(logs, log => log.Message.Contains("Enhanced navigation failed for destination") && log.Message.Contains("Falling back to full page load.") && !log.Message.Contains("Error"));
    }

    [Fact]
    public void RetriesDisposalAcknowledgementAfterLongPollingPostFails()
    {
        Navigate($"{ServerPathBase}/nav/other");
        Browser.ExecuteJavaScript("sessionStorage.setItem('keep-circuit-alive', 'true');");

        try
        {
            Navigate($"{ServerPathBase}/nav/element-reference-disposal?testServerOnly=true");
            Browser.Equal("True", () => Browser.Exists(By.Id("element-reference-disposal-initialized-server")).Text);
            Assert.True((bool)((IJavaScriptExecutor)Browser).ExecuteAsyncScript(
                "const done = arguments[0]; window.elementReferenceDisposalTest.useLongPolling = true;" +
                "Blazor._internal.forceCloseConnection().then(() => Blazor.reconnect()).then(done);"));
            Browser.Click(By.Id("element-reference-disposal-navigation"));
            Browser.Equal("Other", () => Browser.Exists(By.TagName("h1")).Text);
            Browser.True(() => Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.acknowledgedServerRemovals") > 0);
            foreach (var id in new[] { "server", "server-child" })
            {
                Browser.Equal("true", () => Browser.ExecuteJavaScript<string>(
                    $"return sessionStorage.getItem('element-reference-disposal-pending-{id}')"));
            }

            Browser.ExecuteJavaScript(
                "window.elementReferenceDisposalTest.failNextDisposalAcknowledgement = true;" +
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseAllDisposals());");
            Browser.Equal(1L, () => Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.failedDisposalAcknowledgements"));
            Browser.Equal(1L, () => Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.successfulDisposalAcknowledgements"));
            Assert.Equal(2L, Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.serverConnections"));
        }
        finally
        {
            Browser.ExecuteJavaScript(
                "sessionStorage.removeItem('keep-circuit-alive');" +
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseAllDisposals());");
        }
    }

    [Fact]
    public void RetriesDisposalCompletionAfterLongPollingResponseIsLost()
    {
        Navigate($"{ServerPathBase}/nav/other");
        Browser.ExecuteJavaScript("sessionStorage.setItem('keep-circuit-alive', 'true');");

        try
        {
            Navigate($"{ServerPathBase}/nav/element-reference-disposal?testServerOnly=true");
            Browser.Equal("True", () => Browser.Exists(By.Id("element-reference-disposal-initialized-server")).Text);
            Assert.True((bool)((IJavaScriptExecutor)Browser).ExecuteAsyncScript(
                "const done = arguments[0]; window.elementReferenceDisposalTest.useLongPolling = true;" +
                "Blazor._internal.forceCloseConnection().then(() => Blazor.reconnect()).then(done);"));
            var originalDocument = Browser.Exists(By.TagName("html"));

            Browser.Click(By.Id("element-reference-disposal-navigation"));
            Browser.Equal("Other", () => Browser.Exists(By.TagName("h1")).Text);
            foreach (var id in new[] { "server", "server-child" })
            {
                Browser.Equal("true", () => Browser.ExecuteJavaScript<string>(
                    $"return sessionStorage.getItem('element-reference-disposal-pending-{id}')"));
            }
            Assert.False(Browser.ExecuteJavaScript<bool>("return window.elementReferenceDisposalTest.referencesReleased()"));

            Browser.ExecuteJavaScript(
                "window.elementReferenceDisposalTest.disposalPollResponsesToDrop = 2;" +
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseAllDisposals());");
            Browser.True(() => Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.droppedDisposalPollResponses") > 0);
            Browser.True(() => Browser.ExecuteJavaScript<bool>("return window.elementReferenceDisposalTest.referencesReleased()"));
            Assert.Equal(2L, Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.droppedDisposalPollResponses"));
            Assert.Equal(2L, Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.serverConnections"));
            Assert.Equal(0L, Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.circuitDisposals"));
            Assert.Equal(originalDocument, Browser.FindElement(By.TagName("html")));
        }
        finally
        {
            Browser.ExecuteJavaScript(
                "sessionStorage.removeItem('keep-circuit-alive');" +
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseAllDisposals());");
        }
    }

    [Fact]
    public void RetriesRootComponentRemovalAfterLongPollingPostFails()
    {
        Navigate($"{ServerPathBase}/nav/other");
        Browser.ExecuteJavaScript("sessionStorage.setItem('keep-circuit-alive', 'true');");

        try
        {
            Navigate($"{ServerPathBase}/nav/element-reference-disposal?testServerOnly=true");
            Browser.Equal("True", () => Browser.Exists(By.Id("element-reference-disposal-initialized-server")).Text);
            Assert.True((bool)((IJavaScriptExecutor)Browser).ExecuteAsyncScript(
                "const done = arguments[0]; window.elementReferenceDisposalTest.useLongPolling = true;" +
                "Blazor._internal.forceCloseConnection().then(() => Blazor.reconnect()).then(done);"));
            Browser.ExecuteJavaScript(
                "const test = window.elementReferenceDisposalTest;" +
                "test.failNextServerRemovalRequest = true; test.dropNextServerRemovalRetryAcknowledgement = true;");

            Browser.Click(By.Id("element-reference-disposal-navigation"));
            Browser.Equal("Other", () => Browser.Exists(By.TagName("h1")).Text);
            Browser.Equal(1L, () => Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.failedServerRemovalRequests"));
            Browser.Equal(1L, () => Browser.ExecuteJavaScript<long>(
                "return window.elementReferenceDisposalTest.droppedServerRemovalRetryAcknowledgements"));
            Browser.True(() => Browser.ExecuteJavaScript<long>(
                "return window.elementReferenceDisposalTest.acknowledgedServerRemovalRetries") > 0);
            foreach (var id in new[] { "server", "server-child" })
            {
                Browser.Equal("true", () => Browser.ExecuteJavaScript<string>(
                    $"return sessionStorage.getItem('element-reference-disposal-pending-{id}')"));
            }

            Browser.ExecuteJavaScript(
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseAllDisposals());");
            foreach (var id in new[] { "server", "server-child" })
            {
                Browser.Equal("true", () => Browser.ExecuteJavaScript<string>(
                    $"return sessionStorage.getItem('element-reference-disposed-{id}')"));
            }

            Browser.True(() => Browser.ExecuteJavaScript<bool>("return window.elementReferenceDisposalTest.referencesReleased()"));
            Assert.Equal(2L, Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.serverConnections"));
            Assert.Equal(0L, Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.circuitDisposals"));
        }
        finally
        {
            Browser.ExecuteJavaScript(
                "sessionStorage.removeItem('keep-circuit-alive');" +
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseAllDisposals());");
        }
    }

    [Fact]
    public void ReleasesCircuitAfterRemovingServerRootWhoseAddPostFailed()
    {
        Navigate($"{ServerPathBase}/nav/element-reference-disposal?testServerOnly=true");
        Browser.Equal("True", () => Browser.Exists(By.Id("element-reference-disposal-initialized-server")).Text);

        try
        {
            Assert.True((bool)((IJavaScriptExecutor)Browser).ExecuteAsyncScript(
                "const done = arguments[0]; window.elementReferenceDisposalTest.useLongPolling = true;" +
                "Blazor._internal.forceCloseConnection().then(() => Blazor.reconnect()).then(done);"));
            Browser.ExecuteJavaScript("window.elementReferenceDisposalTest.failNextServerAddRequest = true;");
            Browser.Click(By.Id("add-server-root"));
            Browser.Equal(1L, () => Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.failedServerAddRequests"));
            Browser.Click(By.Id("element-reference-disposal-navigation"));
            Browser.Equal("Other", () => Browser.Exists(By.TagName("h1")).Text);
            Browser.True(() => Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.acknowledgedServerRemovals") > 0);
            Assert.Equal(0L, Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.circuitDisposals"));
            Browser.ExecuteJavaScript(
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseAllDisposals());");
            Browser.Equal("true", () => Browser.ExecuteJavaScript<string>("return sessionStorage.getItem('element-reference-disposed-server')"));
            Browser.Equal("true", () => Browser.ExecuteJavaScript<string>("return sessionStorage.getItem('element-reference-disposed-server-child')"));
            Browser.Equal(1L, () => Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.circuitDisposals"));
        }
        finally
        {
            Browser.ExecuteJavaScript(
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseAllDisposals());");
        }
    }

    [Fact]
    public void ReconnectedCircuitRetriesRemovalLostAfterWebSocketSend()
    {
        Navigate($"{ServerPathBase}/nav/element-reference-disposal?testServerOnly=true");
        Browser.Equal("True", () => Browser.Exists(By.Id("element-reference-disposal-initialized-server")).Text);
        var originalDocument = Browser.Exists(By.TagName("html"));

        try
        {
            Browser.ExecuteJavaScript("window.elementReferenceDisposalTest.dropNextWebSocketRemoval();");
            Browser.Click(By.Id("element-reference-disposal-navigation"));
            Browser.Equal("Other", () => Browser.Exists(By.TagName("h1")).Text);
            Browser.Equal(1L, () => Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.droppedWebSocketRemovals"));
            Assert.False(Browser.ExecuteJavaScript<bool>("return window.elementReferenceDisposalTest.referencesReleased()"));

            Assert.True((bool)((IJavaScriptExecutor)Browser).ExecuteAsyncScript(
                "const done = arguments[0]; Blazor._internal.forceCloseConnection().then(() => Blazor.reconnect()).then(done);"));
            Browser.Equal("true", () => Browser.ExecuteJavaScript<string>(
                "return sessionStorage.getItem('element-reference-disposal-pending-server')"));
            Browser.ExecuteJavaScript(
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseAllDisposals());");
            Browser.True(() => Browser.ExecuteJavaScript<bool>("return window.elementReferenceDisposalTest.referencesReleased()"));
            Assert.Equal(originalDocument, Browser.FindElement(By.TagName("html")));
        }
        finally
        {
            Browser.ExecuteJavaScript(
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseAllDisposals());");
        }
    }

    [Fact]
    public void PausingCircuitReleasesReferencesFromPendingServerRemovals()
    {
        Navigate($"{ServerPathBase}/nav/element-reference-disposal?testServerOnly=true");
        Browser.Equal("True", () => Browser.Exists(By.Id("element-reference-disposal-initialized-server")).Text);

        try
        {
            Browser.Click(By.Id("element-reference-disposal-navigation"));
            Browser.Equal("Other", () => Browser.Exists(By.TagName("h1")).Text);
            Browser.True(() => Browser.ExecuteJavaScript<long>(
                "return window.elementReferenceDisposalTest.appliedServerRootRemovals") > 0);
            Browser.Equal("true", () => Browser.ExecuteJavaScript<string>(
                "return sessionStorage.getItem('element-reference-disposal-pending-server')"));
            Assert.False(Browser.ExecuteJavaScript<bool>("return window.elementReferenceDisposalTest.referencesReleased()"));

            Assert.True((bool)((IJavaScriptExecutor)Browser).ExecuteAsyncScript(
                "const done = arguments[0]; Blazor.pauseCircuit().then(done);"));
            Browser.True(() => Browser.ExecuteJavaScript<bool>("return window.elementReferenceDisposalTest.referencesReleased()"));
            Assert.Equal(1L, Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.serverConnections"));
        }
        finally
        {
            Browser.ExecuteJavaScript(
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseAllDisposals());");
        }
    }

    [Fact]
    public void ReconnectedCircuitReplaysMissedRootDisposalCompletion()
    {
        Navigate($"{ServerPathBase}/nav/other");
        Browser.ExecuteJavaScript("sessionStorage.setItem('keep-circuit-alive', 'true');");

        try
        {
            Navigate($"{ServerPathBase}/nav/element-reference-disposal?testServerOnly=true");
            Browser.Equal("True", () => Browser.Exists(By.Id("element-reference-disposal-initialized-server")).Text);
            var originalDocument = Browser.Exists(By.TagName("html"));

            Browser.Click(By.Id("element-reference-disposal-navigation"));
            Browser.Equal("Other", () => Browser.Exists(By.TagName("h1")).Text);
            Browser.True(() => Browser.ExecuteJavaScript<long>(
                "return window.elementReferenceDisposalTest.appliedServerRootRemovals") > 0);
            foreach (var id in new[] { "server", "server-child" })
            {
                Browser.Equal("true", () => Browser.ExecuteJavaScript<string>(
                    $"return sessionStorage.getItem('element-reference-disposal-pending-{id}')"));
            }

            Browser.ExecuteJavaScript(
                "window.elementReferenceDisposalTest.dropDisposalCompletionsOnConnection = 1;" +
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseAllDisposals());");
            Browser.True(() => Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.droppedDisposalCompletions") > 0);
            Assert.False(ReferenceIsMissing("server"));
            Assert.False(ReferenceIsMissing("server-child"));
            Assert.Equal(1L, Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.serverConnections"));

            Assert.True((bool)((IJavaScriptExecutor)Browser).ExecuteAsyncScript(
                "const done = arguments[0]; Blazor._internal.forceCloseConnection().then(() => done(true));"));

            Browser.True(() => ReferenceIsMissing("server"));
            Browser.True(() => ReferenceIsMissing("server-child"));
            Assert.Equal(2L, Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.serverConnections"));
            Assert.Equal(0L, Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.circuitDisposals"));
            Assert.Equal(originalDocument, Browser.FindElement(By.TagName("html")));
        }
        finally
        {
            Browser.ExecuteJavaScript(
                "sessionStorage.removeItem('keep-circuit-alive');" +
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseAllDisposals());");
        }

        bool ReferenceIsMissing(string id) => Browser.ExecuteJavaScript<bool>(
            $"return window.elementReferenceDisposalTest.referenceIsMissing(window.elementReferenceDisposalTest.captures.get('{id}'))");
    }

    [Fact]
    public void AutoRenderModeIgnoresRemovedServerRootWhileItDisposes()
    {
        Navigate($"{ServerPathBase}/nav/element-reference-disposal?testAutoRenderMode=true");
        Browser.Equal("True", () => Browser.Exists(By.Id("element-reference-disposal-initialized-server")).Text);
        Browser.Equal("True", () => Browser.Exists(By.Id("element-reference-disposal-initialized-webassembly")).Text);
        var originalDocument = Browser.Exists(By.TagName("html"));

        try
        {
            Browser.Click(By.Id("element-reference-disposal-navigation"));
            Browser.True(() => Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.acknowledgedServerRemovals") > 0);
            Browser.Equal("true", () => Browser.ExecuteJavaScript<string>(
                "return sessionStorage.getItem('element-reference-disposal-pending-server')"));
            foreach (var id in new[] { "webassembly", "webassembly-child" })
            {
                Browser.Equal("true", () => Browser.ExecuteJavaScript<string>(
                    $"return sessionStorage.getItem('element-reference-disposal-pending-{id}')"));
            }

            Browser.ExecuteJavaScript(
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => {" +
                "module.releaseDisposal('webassembly'); module.releaseDisposal('webassembly-child'); });");
            Browser.True(() => Browser.ExecuteJavaScript<bool>(
                "const test = window.elementReferenceDisposalTest; return test.referenceIsMissing(test.captures.get('webassembly'));"));

            var serverStateUpdates = Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.serverPersistedStateUpdates");
            Browser.Click(By.Id("show-auto-component"));
            Browser.Equal("WebAssembly", () => Browser.Exists(By.Id("render-mode-auto-disposal-state")).Text);
            Assert.Equal(originalDocument, Browser.FindElement(By.TagName("html")));
            Assert.Equal("restored", Browser.Exists(By.Id("auto-disposal-state")).Text);
            Assert.Equal(serverStateUpdates, Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.serverPersistedStateUpdates"));
            Assert.False(Browser.ExecuteJavaScript<bool>(
                "const test = window.elementReferenceDisposalTest; return test.referenceIsMissing(test.captures.get('server'));"));
        }
        finally
        {
            Browser.ExecuteJavaScript(
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseAllDisposals());");
        }

        Browser.True(() => Browser.ExecuteJavaScript<bool>(
            "const test = window.elementReferenceDisposalTest; return test.referenceIsMissing(test.captures.get('server'));"));
    }

    [Fact]
    public void EnhancedNavigationRetainsElementReferenceFromInFlightServerRenderBatch()
    {
        Navigate($"{ServerPathBase}/nav/element-reference-disposal?captureLateReference=true");

        Browser.Equal("True", () => Browser.Exists(By.Id("element-reference-disposal-initialized-server")).Text);
        Browser.Equal("True", () => Browser.Exists(By.Id("element-reference-disposal-initialized-server-child")).Text);
        Browser.Equal("True", () => Browser.Exists(By.Id("element-reference-disposal-initialized-webassembly")).Text);
        Browser.Equal("True", () => Browser.Exists(By.Id("element-reference-disposal-initialized-webassembly-child")).Text);

        try
        {
            Browser.ExecuteJavaScript("window.elementReferenceDisposalTest.holdRenderBatches()");
            Browser.Click(By.Id("element-reference-disposal-capture-late"));
            Browser.Equal(1L, () => Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.heldRenderBatches"));

            var originalDocument = Browser.Exists(By.TagName("html"));
            Browser.Click(By.Id("element-reference-disposal-navigation"));
            Browser.Equal("Other", () => Browser.Exists(By.TagName("h1")).Text);
            Assert.Equal(originalDocument, Browser.FindElement(By.TagName("html")));
            Browser.True(() => Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.acknowledgedRemovals") > 0);
            Browser.True(() => Browser.ExecuteJavaScript<long>("return window.elementReferenceDisposalTest.heldRenderBatches") >= 2);
            Browser.Equal("true", () => Browser.ExecuteJavaScript<string>(
                "return sessionStorage.getItem('element-reference-disposal-pending-server')"));

            Browser.ExecuteJavaScript("window.elementReferenceDisposalTest.releaseRenderBatches()");
            Browser.True(() => Browser.ExecuteJavaScript<bool>(
                "const test = window.elementReferenceDisposalTest; return test.completedHeldRenderBatches === test.heldRenderBatches;"));
            Browser.ExecuteJavaScript(
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseDisposal('server'));");
            Browser.True(() => Browser.ExecuteJavaScript<string>("return sessionStorage.getItem('element-reference-disposed-server-late')") is not null);
            Assert.Equal("true", Browser.ExecuteJavaScript<string>("return sessionStorage.getItem('element-reference-disposed-server-late')"));
        }
        finally
        {
            Browser.ExecuteJavaScript(
                "window.elementReferenceDisposalTest.releaseRenderBatches();" +
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseAllDisposals());");
        }

        Browser.True(() => Browser.ExecuteJavaScript<bool>(
            "return window.elementReferenceDisposalTest.referencesReleased()"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EnhancedNavigationRetainsElementReferencesUntilAsynchronousDisposalCompletes(bool prerender)
    {
        Navigate($"{ServerPathBase}/nav/element-reference-disposal?prerender={prerender}");

        var ids = new[] { "server", "server-child", "webassembly", "webassembly-child" };
        foreach (var id in ids)
        {
            Browser.Equal("True", () => Browser.Exists(By.Id($"element-reference-disposal-initialized-{id}")).Text);
        }
        Assert.Equal(4, Browser.ExecuteJavaScript<long>(
            "return window.elementReferenceDisposalTest.captures.size"));

        Browser.Click(By.Id("element-reference-disposal-click-server"));
        Browser.Equal("Clicks: 1", () => Browser.Exists(By.Id("element-reference-disposal-click-server")).Text);
        Browser.Click(By.Id("element-reference-disposal-click-webassembly"));
        Browser.Equal("Clicks: 1", () => Browser.Exists(By.Id("element-reference-disposal-click-webassembly")).Text);
        Assert.True(Browser.ExecuteJavaScript<bool>(
            "return window.elementReferenceDisposalTest.referenceIsMissing('missing-capture-id')"));
        var originalDocument = Browser.Exists(By.TagName("html"));

        try
        {
            Browser.Click(By.Id("element-reference-disposal-navigation"));

            Browser.Equal("Other", () => Browser.Exists(By.TagName("h1")).Text);
            Assert.Equal(originalDocument, Browser.FindElement(By.TagName("html")));
            Browser.True(() => Browser.ExecuteJavaScript<long>(
                "return window.elementReferenceDisposalTest.acknowledgedRemovals") > 0);
            foreach (var id in ids)
            {
                Browser.Equal("true", () => Browser.ExecuteJavaScript<string>(
                    $"return sessionStorage.getItem('element-reference-disposal-pending-{id}')"));
                Assert.Null(Browser.ExecuteJavaScript<string>(
                    $"return sessionStorage.getItem('element-reference-disposed-{id}')"));
            }

            Browser.ExecuteJavaScript(
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => {" +
                "module.releaseDisposal('server'); module.releaseDisposal('webassembly'); });");
            foreach (var id in new[] { "server", "webassembly" })
            {
                Browser.Equal("true", () => Browser.ExecuteJavaScript<string>(
                    $"return sessionStorage.getItem('element-reference-disposed-{id}')"));
                Assert.Null(Browser.ExecuteJavaScript<string>(
                    $"return sessionStorage.getItem('element-reference-disposed-{id}-child')"));
            }

            Browser.ExecuteJavaScript(
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => {" +
                "module.releaseDisposal('webassembly-child'); });");
            Browser.Equal("true", () => Browser.ExecuteJavaScript<string>(
                "return sessionStorage.getItem('element-reference-disposed-webassembly-child')"));
            Browser.True(() => Browser.ExecuteJavaScript<bool>(
                "return window.elementReferenceDisposalTest.referenceIsMissing(" +
                "window.elementReferenceDisposalTest.captures.get('webassembly-child'))"));
            Assert.False(Browser.ExecuteJavaScript<bool>(
                "return window.elementReferenceDisposalTest.referenceIsMissing(" +
                "window.elementReferenceDisposalTest.captures.get('server-child'))"));
        }
        finally
        {
            Browser.ExecuteJavaScript(
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => {" +
                "module.releaseAllDisposals(); });");
        }

        foreach (var id in ids)
        {
            Browser.Equal("true", () => Browser.ExecuteJavaScript<string>(
                $"return sessionStorage.getItem('element-reference-disposed-{id}')"));
        }
        Browser.True(() => Browser.ExecuteJavaScript<bool>(
            "return window.elementReferenceDisposalTest.referencesReleased()"));
        Assert.DoesNotContain(Browser.GetBrowserLogs(LogLevel.Warning), entry => entry.Level == LogLevel.Severe);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FatalDisposalErrorReleasesServerElementReferencesWithoutAffectingWebAssembly(bool prerender)
    {
        Navigate($"{ServerPathBase}/nav/element-reference-disposal?failServerDisposal=true&prerender={prerender}");

        var removedIds = new[] { "server", "server-child", "webassembly", "webassembly-child" };
        foreach (var id in removedIds)
        {
            Browser.Equal("True", () => Browser.Exists(By.Id($"element-reference-disposal-initialized-{id}")).Text);
        }
        Browser.Equal("True", () => Browser.Exists(By.Id("element-reference-disposal-initialized-webassembly-survivor")).Text);
        Browser.Click(By.Id("element-reference-disposal-click-server"));
        Browser.Equal("Clicks: 1", () => Browser.Exists(By.Id("element-reference-disposal-click-server")).Text);
        Browser.Click(By.Id("element-reference-disposal-click-webassembly-survivor"));
        Browser.Equal("Clicks: 1", () => Browser.Exists(By.Id("element-reference-disposal-click-webassembly-survivor")).Text);
        var originalDocument = Browser.Exists(By.TagName("html"));

        try
        {
            Browser.Click(By.Id("element-reference-disposal-navigation"));
            Browser.DoesNotExist(By.Id("element-reference-disposal-target-server"));
            Assert.Equal(originalDocument, Browser.FindElement(By.TagName("html")));
            Browser.True(() => Browser.ExecuteJavaScript<long>(
                "return window.elementReferenceDisposalTest.acknowledgedRemovals") > 0);
            foreach (var id in removedIds)
            {
                Browser.Equal("true", () => Browser.ExecuteJavaScript<string>(
                    $"return sessionStorage.getItem('element-reference-disposal-pending-{id}')"));
                Assert.False(Browser.ExecuteJavaScript<bool>(
                    $"return window.elementReferenceDisposalTest.referenceIsMissing(window.elementReferenceDisposalTest.captures.get('{id}'))"));
            }

            Assert.True((bool)((IJavaScriptExecutor)Browser).ExecuteAsyncScript(
                "const done = arguments[0]; Blazor._internal.forceCloseConnection().then(() => done(true));"));
            foreach (var id in removedIds)
            {
                Assert.False(Browser.ExecuteJavaScript<bool>(
                    $"return window.elementReferenceDisposalTest.referenceIsMissing(window.elementReferenceDisposalTest.captures.get('{id}'))"));
            }
            Assert.Equal(0, Browser.ExecuteJavaScript<long>(
                "return window.elementReferenceDisposalTest.circuitDisposals"));
            Assert.True((bool)((IJavaScriptExecutor)Browser).ExecuteAsyncScript(
                "const done = arguments[0]; Blazor.reconnect().then(done);"));

            Browser.ExecuteJavaScript(
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseDisposal('server'));");

            foreach (var id in new[] { "server", "server-child" })
            {
                Browser.True(() => Browser.ExecuteJavaScript<bool>(
                    $"return window.elementReferenceDisposalTest.referenceIsMissing(window.elementReferenceDisposalTest.captures.get('{id}'))"));
            }
            Assert.Equal("true", Browser.ExecuteJavaScript<string>(
                "return sessionStorage.getItem('element-reference-disposal-pending-server-child')"));
            foreach (var id in new[] { "webassembly", "webassembly-child" })
            {
                Assert.False(Browser.ExecuteJavaScript<bool>(
                    $"return window.elementReferenceDisposalTest.referenceIsMissing(window.elementReferenceDisposalTest.captures.get('{id}'))"));
            }
            Browser.True(() => Browser.ExecuteJavaScript<long>(
                "return window.elementReferenceDisposalTest.circuitDisposals") > 0);
            Browser.Click(By.Id("element-reference-disposal-click-webassembly-survivor"));
            Browser.Equal("Clicks: 2", () => Browser.Exists(By.Id("element-reference-disposal-click-webassembly-survivor")).Text);
        }
        finally
        {
            Browser.ExecuteJavaScript(
                "import('./_content/TestContentPackage/ElementReferenceDisposal.razor.js').then(module => module.releaseAllDisposals());");
        }

        foreach (var id in new[] { "webassembly", "webassembly-child" })
        {
            Browser.Equal("true", () => Browser.ExecuteJavaScript<string>(
                $"return sessionStorage.getItem('element-reference-disposed-{id}')"));
            Browser.True(() => Browser.ExecuteJavaScript<bool>(
                $"return window.elementReferenceDisposalTest.referenceIsMissing(window.elementReferenceDisposalTest.captures.get('{id}'))"));
        }
        Assert.Contains(Browser.GetBrowserLogs(LogLevel.Severe),
            entry => entry.Message.Contains("There was an unhandled exception on the current circuit"));
    }

    [Fact]
    public void EnhancedNavRequestsIncludeExpectedHeaders()
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("List headers")).Click();

        var ul = Browser.Exists(By.Id("all-headers"));
        var allHeaders = ul.FindElements(By.TagName("li")).Select(x => x.Text.ToLowerInvariant()).ToList();

        // Specifying text/html is to make the enhanced nav outcomes more similar to non-enhanced nav.
        // For example, the default error middleware will only serve the error page if this content type is requested.
        // The blazor-enhanced-nav parameter can be used to trigger arbitrary server-side behaviors.
        Assert.Contains("accept: text/html; blazor-enhanced-nav=on", allHeaders);
    }

    [Fact]
    public void EnhancedNavCanBeDisabledHierarchically()
    {
        Navigate($"{ServerPathBase}/nav");

        var originalH1Elem = Browser.Exists(By.TagName("h1"));
        Browser.Equal("Hello", () => originalH1Elem.Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.Id("not-enhanced-nav-link")).Click();

        // Check we got there, but we did *not* retain the <h1> element
        Browser.Equal("Other", () => Browser.Exists(By.TagName("h1")).Text);
        Assert.Throws<StaleElementReferenceException>(() => originalH1Elem.Text);
    }

    [Fact]
    public void EnhancedNavCanBeReenabledHierarchically()
    {
        Navigate($"{ServerPathBase}/nav");

        var originalH1Elem = Browser.Exists(By.TagName("h1"));
        Browser.Equal("Hello", () => originalH1Elem.Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("Other (re-enabled enhanced nav)")).Click();

        // Check we got there, and it did retain the <h1> element
        Browser.Equal("Other", () => Browser.Exists(By.TagName("h1")).Text);
        Assert.Equal("Other", originalH1Elem.Text);
    }

    [Fact]
    public void EnhancedNavWorksInsideSVGElement()
    {
        Navigate($"{ServerPathBase}/nav");

        var originalH1Elem = Browser.Exists(By.TagName("h1"));
        Browser.Equal("Hello", () => originalH1Elem.Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.Id("svg-nav-link")).Click();

        // Check we got there, and it did retain the <h1> element
        Browser.Equal("Other", () => Browser.Exists(By.TagName("h1")).Text);
        Assert.Equal("Other", originalH1Elem.Text);
    }

    [Fact]
    public void EnhancedNavCanBeDisabledInSVGElementContainingAnchor()
    {
        Navigate($"{ServerPathBase}/nav");

        var originalH1Elem = Browser.Exists(By.TagName("h1"));
        Browser.Equal("Hello", () => originalH1Elem.Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.Id("svg-not-enhanced-nav-link")).Click();

        // Check we got there, but we did *not* retain the <h1> element
        Browser.Equal("Other", () => Browser.Exists(By.TagName("h1")).Text);
        Assert.Throws<StaleElementReferenceException>(() => originalH1Elem.Text);
    }

    [Fact]
    public void EnhancedNavCanBeDisabledInSVGElementInsideAnchor()
    {
        Navigate($"{ServerPathBase}/nav");

        var originalH1Elem = Browser.Exists(By.TagName("h1"));
        Browser.Equal("Hello", () => originalH1Elem.Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.Id("svg-in-anchor-not-enhanced-nav-link")).Click();

        // Check we got there, but we did *not* retain the <h1> element
        Browser.Equal("Other", () => Browser.Exists(By.TagName("h1")).Text);
        Assert.Throws<StaleElementReferenceException>(() => originalH1Elem.Text);
    }

    [Fact]
    public void ScrollsToHashWithContentAddedAsynchronously()
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("Scroll to hash")).Click();
        Assert.Equal(0, Browser.GetScrollY());

        var asyncContentHeader = Browser.Exists(By.Id("some-content"));
        Browser.Equal("Some content", () => asyncContentHeader.Text);
        Browser.True(() => Browser.GetScrollY() > 500);
    }

    [Fact]
    public void CanScrollToHashWithoutPerformingFullNavigation()
    {
        Navigate($"{ServerPathBase}/nav/scroll-to-hash");
        Browser.Equal("Scroll to hash", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.Id("scroll-anchor")).Click();
        Browser.True(() => Browser.GetScrollY() > 500);
        Browser.True(() => Browser
            .Exists(By.Id("uri-on-page-load"))
            .GetDomAttribute("data-value")
            .EndsWith("scroll-to-hash", StringComparison.Ordinal));
    }

    [Fact]
    public void NonEnhancedNavCanScrollToHashWithoutFetchingPageAnchor()
    {
        Navigate($"{ServerPathBase}/nav/scroll-to-hash");
        var originalTextElem = Browser.Exists(By.CssSelector("#anchor #text"));
        Browser.Equal("Text", () => originalTextElem.Text);

        Browser.Exists(By.CssSelector("#anchor #scroll-anchor")).Click();
        Browser.True(() => Browser.GetScrollY() > 500);
        Browser.True(() => Browser
            .Exists(By.CssSelector("#anchor #uri-on-page-load"))
            .GetDomAttribute("data-value")
            .EndsWith("scroll-to-hash", StringComparison.Ordinal));

        Browser.Equal("Text", () => originalTextElem.Text);
    }

    [Fact]
    public void NonEnhancedNavCanScrollToHashWithoutFetchingPageNavLink()
    {
        Navigate($"{ServerPathBase}/nav/scroll-to-hash");
        var originalTextElem = Browser.Exists(By.CssSelector("#navlink #text"));
        Browser.Equal("Text", () => originalTextElem.Text);

        Browser.Exists(By.CssSelector("#navlink #scroll-anchor")).Click();
        Browser.True(() => Browser.GetScrollY() > 500);
        Browser.True(() => Browser
            .Exists(By.CssSelector("#navlink #uri-on-page-load"))
            .GetDomAttribute("data-value")
            .EndsWith("scroll-to-hash", StringComparison.Ordinal));

        Browser.Equal("Text", () => originalTextElem.Text);
    }

    [Theory]
    [InlineData("server")]
    [InlineData("webassembly")]
    public void CanPerformProgrammaticEnhancedNavigation(string renderMode)
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        // Normally, you shouldn't store references to elements because they could become stale references
        // after the page re-renders. However, we want to explicitly test that the element persists across
        // renders to ensure that enhanced navigation occurs instead of a full page reload.
        // Here, we pick an element that we know will persist across navigations so we can check
        // for its staleness.
        var elementForStalenessCheck = Browser.Exists(By.TagName("html"));

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText($"Interactive component navigation ({renderMode})")).Click();
        Browser.Equal("Page with interactive components that navigate", () => Browser.Exists(By.TagName("h1")).Text);
        Browser.False(() => elementForStalenessCheck.IsStale());

        Browser.Exists(By.Id("navigate-to-another-page")).Click();
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);
        Assert.EndsWith("/nav", Browser.Url);
        Browser.False(() => elementForStalenessCheck.IsStale());

        // Ensure that the history stack was correctly updated
        Browser.Navigate().Back();
        Browser.Equal("Page with interactive components that navigate", () => Browser.Exists(By.TagName("h1")).Text);
        Browser.False(() => elementForStalenessCheck.IsStale());

        Browser.Navigate().Back();
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);
        Assert.EndsWith("/nav", Browser.Url);
        Browser.False(() => elementForStalenessCheck.IsStale());
    }

    [Theory]
    [InlineData("server", "refresh-with-navigate-to")]
    [InlineData("webassembly", "refresh-with-navigate-to")]
    [InlineData("server", "refresh-with-refresh")]
    [InlineData("webassembly", "refresh-with-refresh")]
    public void CanPerformProgrammaticEnhancedRefresh(string renderMode, string refreshButtonId)
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText($"Interactive component navigation ({renderMode})")).Click();
        Browser.Equal("Page with interactive components that navigate", () => Browser.Exists(By.TagName("h1")).Text);

        // Normally, you shouldn't store references to elements because they could become stale references
        // after the page re-renders. However, we want to explicitly test that the element persists across
        // renders to ensure that enhanced navigation occurs instead of a full page reload.
        var renderIdElement = Browser.Exists(By.Id("render-id"));
        var initialRenderId = -1;
        Browser.True(() => int.TryParse(renderIdElement.Text, out initialRenderId));
        Assert.NotEqual(-1, initialRenderId);

        Browser.Exists(By.Id(refreshButtonId)).Click();
        Browser.True(() =>
        {
            if (renderIdElement.IsStale() || !int.TryParse(renderIdElement.Text, out var newRenderId))
            {
                return false;
            }

            return newRenderId > initialRenderId;
        });

        // Ensure that the history stack was correctly updated
        Browser.Navigate().Back();
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);
        Assert.EndsWith("/nav", Browser.Url);
    }

    [Theory]
    [InlineData("server")]
    [InlineData("webassembly")]
    public void NavigateToCanFallBackOnFullPageReload(string renderMode)
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText($"Interactive component navigation ({renderMode})")).Click();
        Browser.Equal("Page with interactive components that navigate", () => Browser.Exists(By.TagName("h1")).Text);

        // Normally, you shouldn't store references to elements because they could become stale references
        // after the page re-renders. However, we want to explicitly test that the element becomes stale
        // across renders to ensure that a full page reload occurs.
        var initialRenderIdElement = Browser.Exists(By.Id("render-id"));
        var initialRenderId = -1;
        Browser.True(() => int.TryParse(initialRenderIdElement.Text, out initialRenderId));
        Assert.NotEqual(-1, initialRenderId);

        Browser.Exists(By.Id("reload-with-navigate-to")).Click();
        Browser.True(() => initialRenderIdElement.IsStale());

        var finalRenderIdElement = Browser.Exists(By.Id("render-id"));
        var finalRenderId = -1;
        Browser.True(() => int.TryParse(finalRenderIdElement.Text, out finalRenderId));
        Assert.NotEqual(-1, initialRenderId);
        Assert.True(finalRenderId > initialRenderId);

        // Ensure that the history stack was correctly updated
        Browser.Navigate().Back();
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);
        Assert.EndsWith("/nav", Browser.Url);
    }

    [Theory]
    [InlineData("server")]
    [InlineData("webassembly")]
    public void RefreshCanFallBackOnFullPageReload(string renderMode)
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText($"Interactive component navigation ({renderMode})")).Click();
        Browser.Equal("Page with interactive components that navigate", () => Browser.Exists(By.TagName("h1")).Text);

        EnhancedNavigationTestUtil.SuppressEnhancedNavigation(this, true, skipNavigation: true);
        Browser.Navigate().Refresh();
        Browser.Equal("Page with interactive components that navigate", () => Browser.Exists(By.TagName("h1")).Text);

        // if we don't clean up the suppression, all subsequent navigations will be suppressed by default
        EnhancedNavigationTestUtil.CleanEnhancedNavigationSuppression(this, skipNavigation: true);

        // Normally, you shouldn't store references to elements because they could become stale references
        // after the page re-renders. However, we want to explicitly test that the element becomes stale
        // across renders to ensure that a full page reload occurs.
        var initialRenderIdElement = Browser.Exists(By.Id("render-id"));
        var initialRenderId = -1;
        Browser.True(() => int.TryParse(initialRenderIdElement.Text, out initialRenderId));
        Assert.NotEqual(-1, initialRenderId);

    Browser.Exists(By.Id("refresh-with-refresh")).Click();
    Browser.True(() => initialRenderIdElement.IsStale());

        var finalRenderIdElement = Browser.Exists(By.Id("render-id"));
        var finalRenderId = -1;
        Browser.True(() => int.TryParse(finalRenderIdElement.Text, out finalRenderId));
        Assert.NotEqual(-1, initialRenderId);
        Assert.True(finalRenderId > initialRenderId);

        // Ensure that the history stack was correctly updated
        Browser.Navigate().Back();
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);
        Assert.EndsWith("/nav", Browser.Url);
    }

    [Theory]
    [InlineData("server")]
    [InlineData("webassembly")]
    public void RefreshWithForceReloadDoesFullPageReload(string renderMode)
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText($"Interactive component navigation ({renderMode})")).Click();
        Browser.Equal("Page with interactive components that navigate", () => Browser.Exists(By.TagName("h1")).Text);

        // Normally, you shouldn't store references to elements because they could become stale references
        // after the page re-renders. However, we want to explicitly test that the element becomes stale
        // across renders to ensure that a full page reload occurs.
        var initialRenderIdElement = Browser.Exists(By.Id("render-id"));
        var initialRenderId = -1;
        Browser.True(() => int.TryParse(initialRenderIdElement.Text, out initialRenderId));
        Assert.NotEqual(-1, initialRenderId);

    Browser.Exists(By.Id("reload-with-refresh")).Click();
    Browser.True(() => initialRenderIdElement.IsStale());

        var finalRenderIdElement = Browser.Exists(By.Id("render-id"));
        var finalRenderId = -1;
        Browser.True(() => int.TryParse(finalRenderIdElement.Text, out finalRenderId));
        Assert.NotEqual(-1, initialRenderId);
        Assert.True(finalRenderId > initialRenderId);

        // Ensure that the history stack was correctly updated
        Browser.Navigate().Back();
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);
        Assert.EndsWith("/nav", Browser.Url);
    }

    [Fact]
    public void CanRegisterAndRemoveEnhancedPageUpdateCallback()
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("Preserve content")).Click();
        Browser.Equal("Page that preserves content", () => Browser.Exists(By.TagName("h1")).Text);

        // Required until https://github.com/dotnet/aspnetcore/issues/50424 is fixed
        Browser.Navigate().Refresh();

        Browser.Exists(By.Id("refresh-with-refresh"));

        Browser.Click(By.Id("start-listening"));

        Browser.Click(By.Id("refresh-with-refresh"));
        AssertEnhancedUpdateCountEquals(1);

        Browser.Click(By.Id("refresh-with-refresh"));
        AssertEnhancedUpdateCountEquals(2);

        Browser.Click(By.Id("stop-listening"));

        Browser.Click(By.Id("refresh-with-refresh"));
        AssertEnhancedUpdateCountEquals(2);

        Browser.Click(By.Id("refresh-with-refresh"));
        AssertEnhancedUpdateCountEquals(2);

        void AssertEnhancedUpdateCountEquals(long count)
            => Browser.Equal(count, () => ((IJavaScriptExecutor)Browser).ExecuteScript("return window.enhancedPageUpdateCount;"));
    }

    [Fact]
    public void ElementsWithDataPermanentAttribute_HavePreservedContent()
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("Preserve content")).Click();
        Browser.Equal("Page that preserves content", () => Browser.Exists(By.TagName("h1")).Text);

        // Required until https://github.com/dotnet/aspnetcore/issues/50424 is fixed
        Browser.Navigate().Refresh();

        Browser.Exists(By.Id("refresh-with-refresh"));

        Browser.Click(By.Id("start-listening"));

        Browser.Click(By.Id("refresh-with-refresh"));
        AssertEnhancedUpdateCountEquals(1);

        Browser.Equal("Preserved content", () => Browser.Exists(By.Id("preserved-content")).Text);

        Browser.Click(By.Id("refresh-with-refresh"));
        AssertEnhancedUpdateCountEquals(2);

        Browser.Equal("Preserved content", () => Browser.Exists(By.Id("preserved-content")).Text);
    }

    [Fact]
    public void ElementsWithoutDataPermanentAttribute_DoNotHavePreservedContent()
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("Preserve content")).Click();
        Browser.Equal("Page that preserves content", () => Browser.Exists(By.TagName("h1")).Text);

        // Required until https://github.com/dotnet/aspnetcore/issues/50424 is fixed
        Browser.Navigate().Refresh();

        Browser.Exists(By.Id("refresh-with-refresh"));

        Browser.Click(By.Id("start-listening"));

        Browser.Equal("Non preserved content", () => Browser.Exists(By.Id("non-preserved-content")).Text);

        Browser.Click(By.Id("refresh-with-refresh"));
        AssertEnhancedUpdateCountEquals(1);

        Browser.Equal("", () => Browser.Exists(By.Id("non-preserved-content")).Text);
    }

    [Fact]
    public void ElementsWithDataPermanentAttribute_HavePreservedAttributes()
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("Preserve content")).Click();
        Browser.Equal("Page that preserves content", () => Browser.Exists(By.TagName("h1")).Text);

        // Required until https://github.com/dotnet/aspnetcore/issues/50424 is fixed
        Browser.Navigate().Refresh();

        Browser.Exists(By.Id("refresh-with-refresh"));

        Browser.Click(By.Id("start-listening"));

        // Verify the dynamically added class exists before enhanced nav
        var preservedAttributesElement = Browser.Exists(By.Id("preserved-attributes"));
        Browser.True(() => preservedAttributesElement.GetAttribute("class")?.Contains("dynamically-added-class") == true);

        Browser.Click(By.Id("refresh-with-refresh"));
        AssertEnhancedUpdateCountEquals(1);

        // Verify the dynamically added class is preserved after enhanced nav
        Browser.True(() => preservedAttributesElement.GetAttribute("class")?.Contains("dynamically-added-class") == true);

        Browser.Click(By.Id("refresh-with-refresh"));
        AssertEnhancedUpdateCountEquals(2);

        // Verify the dynamically added class is still preserved after another enhanced nav
        Browser.True(() => preservedAttributesElement.GetAttribute("class")?.Contains("dynamically-added-class") == true);
    }

    [Fact]
    public void EnhancedNavNotUsedForNonBlazorDestinations()
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);
        Assert.Equal("object", Browser.ExecuteJavaScript<string>("return typeof Blazor")); // Blazor JS is loaded

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("Non-Blazor HTML page")).Click();
        Browser.Equal("This is a non-Blazor endpoint", () => Browser.Exists(By.TagName("h1")).Text);
        Assert.Equal("undefined", Browser.ExecuteJavaScript<string>("return typeof Blazor")); // Blazor JS is NOT loaded

        //Check if the fall back because of the non-blazor endpoint navigation sends a warning
        var logs = Browser.GetBrowserLogs(LogLevel.Warning);
        Assert.Contains(logs, log => log.Message.Contains("Enhanced navigation failed for destination") && log.Message.Contains("Falling back to full page load.") && !log.Message.Contains("Error"));

    }

    [Theory]
    [InlineData("server")]
    [InlineData("wasm")]
    public void LocationChangedEventGetsInvokedOnEnhancedNavigation_OnlyServerOrWebAssembly(string renderMode)
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText($"LocationChanged/LocationChanging event ({renderMode})")).Click();
        Browser.Equal("Page with location changed components", () => Browser.Exists(By.TagName("h1")).Text);
        Browser.Equal("0", () => Browser.Exists(By.Id($"location-changed-count-{renderMode}")).Text);

        Browser.Exists(By.Id($"update-query-string-{renderMode}")).Click();

        Browser.Equal("1", () => Browser.Exists(By.Id($"location-changed-count-{renderMode}")).Text);
    }

    [Theory]
    [InlineData("server")]
    [InlineData("wasm")]
    public void LocationChangedEventGetsInvokedOnEnhancedNavigation_BothServerAndWebAssembly(string runtimeThatInvokedNavigation)
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("LocationChanged/LocationChanging event (server-and-wasm)")).Click();
        Browser.Equal("Page with location changed components", () => Browser.Exists(By.TagName("h1")).Text);
        Browser.Equal("0", () => Browser.Exists(By.Id("location-changed-count-server")).Text);
        Browser.Equal("0", () => Browser.Exists(By.Id("location-changed-count-wasm")).Text);

        Browser.Exists(By.Id($"update-query-string-{runtimeThatInvokedNavigation}")).Click();

        // LocationChanged event gets invoked for both interactive runtimes
        Browser.Equal("1", () => Browser.Exists(By.Id("location-changed-count-server")).Text);
        Browser.Equal("1", () => Browser.Exists(By.Id("location-changed-count-wasm")).Text);
    }

    [Theory]
    [InlineData("server")]
    [InlineData("wasm")]
    public void NavigationManagerUriGetsUpdatedOnEnhancedNavigation_OnlyServerOrWebAssembly(string renderMode)
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText($"LocationChanged/LocationChanging event ({renderMode})")).Click();
        Browser.Equal("Page with location changed components", () => Browser.Exists(By.TagName("h1")).Text);
        Browser.Contains($"/nav/location-changed/{renderMode}", () => Browser.Exists(By.Id($"nav-uri-{renderMode}")).Text);

        Browser.Exists(By.Id($"update-query-string-{renderMode}")).Click();

        Browser.Contains($"/nav/location-changed/{renderMode}?query=1", () => Browser.Exists(By.Id($"nav-uri-{renderMode}")).Text);
    }

    [Theory]
    [InlineData("server")]
    [InlineData("wasm")]
    public void NavigationManagerUriGetsUpdatedOnEnhancedNavigation_BothServerAndWebAssembly(string runtimeThatInvokedNavigation)
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("LocationChanged/LocationChanging event (server-and-wasm)")).Click();
        Browser.Equal("Page with location changed components", () => Browser.Exists(By.TagName("h1")).Text);
        Browser.Contains("/nav/location-changed/server-and-wasm", () => Browser.Exists(By.Id("nav-uri-server")).Text);
        Browser.Contains("/nav/location-changed/server-and-wasm", () => Browser.Exists(By.Id("nav-uri-wasm")).Text);

        Browser.Exists(By.Id($"update-query-string-{runtimeThatInvokedNavigation}")).Click();

        Browser.Contains("/nav/location-changed/server-and-wasm?query=1", () => Browser.Exists(By.Id("nav-uri-server")).Text);
        Browser.Contains("/nav/location-changed/server-and-wasm?query=1", () => Browser.Exists(By.Id("nav-uri-wasm")).Text);
    }

    [Theory]
    [InlineData("server")]
    [InlineData("wasm")]
    public void SupplyParameterFromQueryGetsUpdatedOnEnhancedNavigation_OnlyServerOrWebAssembly(string renderMode)
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText($"LocationChanged/LocationChanging event ({renderMode})")).Click();
        Browser.Equal("Page with location changed components", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.Id($"update-query-string-{renderMode}")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id($"query-{renderMode}")).Text);

        Browser.Exists(By.Id($"update-query-string-{renderMode}")).Click();
        Browser.Equal("2", () => Browser.Exists(By.Id($"query-{renderMode}")).Text);
    }

    [Theory]
    [InlineData("server")]
    [InlineData("wasm")]
    public void SupplyParameterFromQueryGetsUpdatedOnEnhancedNavigation_BothServerAndWebAssembly(string runtimeThatInvokedNavigation)
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("LocationChanged/LocationChanging event (server-and-wasm)")).Click();
        Browser.Equal("Page with location changed components", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.Id($"update-query-string-{runtimeThatInvokedNavigation}")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id("query-server")).Text);
        Browser.Equal("1", () => Browser.Exists(By.Id("query-wasm")).Text);

        Browser.Exists(By.Id($"update-query-string-{runtimeThatInvokedNavigation}")).Click();
        Browser.Equal("2", () => Browser.Exists(By.Id("query-server")).Text);
        Browser.Equal("2", () => Browser.Exists(By.Id("query-wasm")).Text);
    }

    [Theory]
    [InlineData("server")]
    [InlineData("wasm")]
    public void LocationChangingEventGetsInvokedOnEnhancedNavigation_OnlyServerOrWebAssembly(string renderMode)
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText($"LocationChanged/LocationChanging event ({renderMode})")).Click();
        Browser.Equal("Page with location changed components", () => Browser.Exists(By.TagName("h1")).Text);
        Browser.Equal("0", () => Browser.Exists(By.Id($"location-changing-count-{renderMode}")).Text);

        Browser.Exists(By.Id($"update-query-string-{renderMode}")).Click();

        Browser.Equal("1", () => Browser.Exists(By.Id($"location-changing-count-{renderMode}")).Text);
    }

    [Theory]
    [InlineData("server")]
    [InlineData("wasm")]
    public void LocationChangingEventGetsInvokedOnEnhancedNavigationOnlyForRuntimeThatInvokedNavigation(string runtimeThatInvokedNavigation)
    {
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("LocationChanged/LocationChanging event (server-and-wasm)")).Click();
        Browser.Equal("Page with location changed components", () => Browser.Exists(By.TagName("h1")).Text);
        Browser.Equal("0", () => Browser.Exists(By.Id("location-changing-count-server")).Text);
        Browser.Equal("0", () => Browser.Exists(By.Id("location-changing-count-wasm")).Text);

        Browser.Exists(By.Id($"update-query-string-{runtimeThatInvokedNavigation}")).Click();

        // LocationChanging event gets invoked only for the interactive runtime that invoked navigation
        var anotherRuntime = runtimeThatInvokedNavigation == "server" ? "wasm" : "server";
        Browser.Equal("1", () => Browser.Exists(By.Id($"location-changing-count-{runtimeThatInvokedNavigation}")).Text);
        Browser.Equal("0", () => Browser.Exists(By.Id($"location-changing-count-{anotherRuntime}")).Text);
    }

    [Theory]
    [InlineData("server")]
    [InlineData("wasm")]
    public void CanReceiveNullParameterValueOnEnhancedNavigation(string renderMode)
    {
        // See: https://github.com/dotnet/aspnetcore/issues/52434
        Navigate($"{ServerPathBase}/nav");
        Browser.Equal("Hello", () => Browser.Exists(By.TagName("h1")).Text);

        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText($"Null component parameter ({renderMode})")).Click();
        Browser.Equal("Page rendering component with null parameter", () => Browser.Exists(By.TagName("h1")).Text);
        Browser.Equal("0", () => Browser.Exists(By.Id("current-count")).Text);

        Browser.Exists(By.Id("button-increment")).Click();
        Browser.Equal("0", () => Browser.Exists(By.Id("location-changed-count")).Text);
        Browser.Equal("1", () => Browser.Exists(By.Id("current-count")).Text);

        // This refresh causes the interactive component to receive a 'null' parameter value
        Browser.Exists(By.Id("button-refresh")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id("location-changed-count")).Text);
        Browser.Equal("1", () => Browser.Exists(By.Id("current-count")).Text);

        // Increment the count again to ensure that interactivity still works
        Browser.Exists(By.Id("button-increment")).Click();
        Browser.Equal("2", () => Browser.Exists(By.Id("current-count")).Text);

        // Even if the interactive runtime continues to function (as the WebAssembly runtime might),
        // fail the test if any errors were logged to the browser console
        var logs = Browser.GetBrowserLogs(LogLevel.Warning);
        Assert.DoesNotContain(logs, log => log.Message.Contains("Error"));
    }

    [Fact]
    public void CanUpdateHrefOnLinkTagWithIntegrity()
    {
        // Represents issue https://github.com/dotnet/aspnetcore/issues/54250
        // Previously, if the "integrity" attribute appeared after "href", then we'd be unable
        // to update "href" because the new content wouldn't match the existing "integrity".
        // This is fixed by ensuring we update "integrity" first in all cases.

        Navigate($"{ServerPathBase}/nav/page-with-link-tag/1");

        var originalH1Elem = Browser.Exists(By.TagName("h1"));
        Browser.Equal("PageWithLinkTag 1", () => originalH1Elem.Text);
        Browser.Equal("rgba(255, 0, 0, 1)", () => originalH1Elem.GetCssValue("color"));

        Browser.Exists(By.LinkText("Go to page with link tag 2")).Click();
        Browser.Equal("PageWithLinkTag 2", () => originalH1Elem.Text);
        Browser.Equal("rgba(0, 0, 255, 1)", () => originalH1Elem.GetCssValue("color"));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    // [InlineData(false, false, true)] programmatic navigation doesn't work without enhanced navigation
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    // [InlineData(true, false, true)] programmatic navigation doesn't work without enhanced navigation
    public void EnhancedNavigationScrollBehavesSameAsBrowserOnNavigation(bool enableStreaming, bool useEnhancedNavigation, bool programmaticNavigation)
    {
        // This test checks if the navigation to another path moves the scroll to the top of the page,
        // or to the beginning of a fragment, regardless of the previous scroll position
        string landingPageSuffix = enableStreaming ? "" : "-no-streaming";
        string buttonKeyword = programmaticNavigation ? "-programmatic" : "";
        EnhancedNavigationTestUtil.SuppressEnhancedNavigation(this, shouldSuppress: !useEnhancedNavigation);
        Navigate($"{ServerPathBase}/nav/scroll-test{landingPageSuffix}");

        // "landing" page: scroll maximally down and go to "next" page - we should land at the top of that page
        AssertWeAreOnLandingPage();

        var scrollOverride = new ScrollOverrideScope(Browser, useEnhancedNavigation);

        try
        {
            // Staleness check is used to assert enhanced navigation is enabled/disabled, as requested
            var elementForStalenessCheckOnNextPage = Browser.Exists(By.TagName("html"));

            var button1Id = $"do{buttonKeyword}-navigation";
            var button1Pos = Browser.GetElementPositionWithRetry(button1Id);
            Browser.SetScrollY(button1Pos);
            scrollOverride.ClearLog();
            var firstNavigationObservation = BeginEnhancedNavigationObservationIfEnhancedNavigation(
                useEnhancedNavigation,
                elementForStalenessCheckOnNextPage,
                ElementWithTextAppears(By.Id("test-info-2"), "Scroll tests next page"));
            Browser.Exists(By.Id(button1Id)).Click();

            // "next" page: check if we landed at 0, then navigate to "landing"
            AssertWeAreOnNextPage();
            WaitStreamingRendersFullPage(enableStreaming);
            const string fragmentId = "some-content";
            Browser.WaitForElementToBeVisible(By.Id(fragmentId));
            AssertEnhancedNavigation(useEnhancedNavigation, elementForStalenessCheckOnNextPage);
            AssertNoPrematureScrollBeforeDomSwapIfEnhancedNavigation(firstNavigationObservation, "landing -> next navigation");
            scrollOverride.AssertNoPrematureScroll("next", "landing -> next navigation");
            Assert.Equal(0, Browser.GetScrollY());
            var elementForStalenessCheckOnLandingPage = Browser.Exists(By.TagName("html"));
            var fragmentScrollPosition = Browser.GetElementPositionWithRetry(fragmentId);
            var secondNavigationObservation = BeginEnhancedNavigationObservationIfEnhancedNavigation(
                useEnhancedNavigation,
                elementForStalenessCheckOnLandingPage,
                ElementWithTextAppears(By.Id("test-info-1"), "Scroll tests landing page"));
            scrollOverride.ClearLog();
            Browser.Exists(By.Id(button1Id)).Click();

            // "landing" page: navigate to a fragment on another page - we should land at the beginning of the fragment
            AssertWeAreOnLandingPage();
            WaitStreamingRendersFullPage(enableStreaming);
            AssertEnhancedNavigation(useEnhancedNavigation, elementForStalenessCheckOnLandingPage);
            AssertNoPrematureScrollBeforeDomSwapIfEnhancedNavigation(secondNavigationObservation, "next -> landing navigation");
            scrollOverride.AssertNoPrematureScroll("landing", "next -> landing navigation");

            var button2Id = $"do{buttonKeyword}-navigation-with-fragment";
            var thirdNavigationObservation = BeginEnhancedNavigationObservationIfEnhancedNavigation(
                useEnhancedNavigation,
                elementForStalenessCheckOnNextPage,
                ElementWithTextAppears(By.Id("test-info-2"), "Scroll tests next page"));
            scrollOverride.ClearLog();
            Browser.Exists(By.Id(button2Id)).Click();
            AssertWeAreOnNextPage();
            WaitStreamingRendersFullPage(enableStreaming);
            AssertEnhancedNavigation(useEnhancedNavigation, elementForStalenessCheckOnNextPage);
            AssertNoPrematureScrollBeforeDomSwapIfEnhancedNavigation(thirdNavigationObservation, "landing -> next (fragment) navigation");
            scrollOverride.AssertNoPrematureScroll("next", "landing -> next (fragment) navigation");
            var expectedFragmentScrollPosition = fragmentScrollPosition;
            Assert.Equal(expectedFragmentScrollPosition, Browser.GetScrollY());
        }
        finally
        {
            scrollOverride.Dispose();
        }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    // [InlineData(false, false, true)] programmatic navigation doesn't work without enhanced navigation
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    // [InlineData(true, false, true)] programmatic navigation doesn't work without enhanced navigation
    public void EnhancedNavigationScrollBehavesSameAsBrowserOnBackwardsForwardsAction(bool enableStreaming, bool useEnhancedNavigation, bool programmaticNavigation)
    {
        // This test checks if the scroll position is preserved after backwards/forwards action
        string landingPageSuffix = enableStreaming ? "" : "-no-streaming";
        string buttonKeyword = programmaticNavigation ? "-programmatic" : "";
        EnhancedNavigationTestUtil.SuppressEnhancedNavigation(this, shouldSuppress: !useEnhancedNavigation);
        Navigate($"{ServerPathBase}/nav/scroll-test{landingPageSuffix}");

        // "landing" page: scroll to pos1, navigate away
        AssertWeAreOnLandingPage();
        WaitStreamingRendersFullPage(enableStreaming);

        // staleness check is used to assert enhanced navigation is enabled/disabled, as requested
        var elementForStalenessCheckOnNextPage = Browser.Exists(By.TagName("html"));

        var buttonId = $"do{buttonKeyword}-navigation";
        Browser.WaitForElementToBeVisible(By.Id(buttonId));
        var landingPagePos1 = Browser.GetElementPositionWithRetry(buttonId) - 100;
        Browser.SetScrollY(landingPagePos1);
        Browser.Exists(By.Id(buttonId)).Click();

        // "next" page: scroll to pos1, navigate away
        AssertWeAreOnNextPage();
        WaitStreamingRendersFullPage(enableStreaming);
        Browser.WaitForElementToBeVisible(By.Id(buttonId));
        AssertEnhancedNavigation(useEnhancedNavigation, elementForStalenessCheckOnNextPage);
        var elementForStalenessCheckOnLandingPage = Browser.Exists(By.TagName("html"));
        var nextPagePos1 = Browser.GetElementPositionWithRetry(buttonId) - 100;
        // make sure we are expecting different scroll positions on the 1st and the 2nd page
        Assert.NotEqual(landingPagePos1, nextPagePos1);
        Browser.SetScrollY(nextPagePos1);
        Browser.Exists(By.Id(buttonId)).Click();

        // "landing" page: scroll to pos2, go backwards
        AssertWeAreOnLandingPage();
        WaitStreamingRendersFullPage(enableStreaming);
        AssertEnhancedNavigation(useEnhancedNavigation, elementForStalenessCheckOnLandingPage);
        var landingPagePos2 = 500;
        Browser.SetScrollY(landingPagePos2);
        Browser.Navigate().Back();

        // "next" page: check if we landed on pos1, move the scroll to pos2, go backwards
        AssertWeAreOnNextPage();
        WaitStreamingRendersFullPage(enableStreaming);
        AssertEnhancedNavigation(useEnhancedNavigation, elementForStalenessCheckOnNextPage);
        AssertScrollPositionCorrect(useEnhancedNavigation, nextPagePos1);

        var nextPagePos2 = 600;
        Browser.SetScrollY(nextPagePos2);
        Browser.Navigate().Back();

        // "landing" page: check if we landed on pos1, move the scroll to pos3, go forwards
        AssertWeAreOnLandingPage();
        WaitStreamingRendersFullPage(enableStreaming);
        AssertEnhancedNavigation(useEnhancedNavigation, elementForStalenessCheckOnLandingPage);
        AssertScrollPositionCorrect(useEnhancedNavigation, landingPagePos1);
        var landingPagePos3 = 700;
        Browser.SetScrollY(landingPagePos3);
        Browser.Navigate().Forward();

        // "next" page: check if we landed on pos1, go forwards
        AssertWeAreOnNextPage();
        WaitStreamingRendersFullPage(enableStreaming);
        AssertEnhancedNavigation(useEnhancedNavigation, elementForStalenessCheckOnNextPage);
        AssertScrollPositionCorrect(useEnhancedNavigation, nextPagePos2);
        Browser.Navigate().Forward();

        // "scroll" page: check if we landed on pos2
        AssertWeAreOnLandingPage();
        WaitStreamingRendersFullPage(enableStreaming);
        AssertEnhancedNavigation(useEnhancedNavigation, elementForStalenessCheckOnLandingPage);
        AssertScrollPositionCorrect(useEnhancedNavigation, landingPagePos2);
    }

    [Fact]
    public void CanNavigateBetweenPagesWhenLayoutContainsInteractiveComponent()
    {
        // Regression test for https://github.com/dotnet/aspnetcore/issues/64722
        // When an interactive component (InteractiveAuto) is placed in the layout,
        // navigating between pages should not cause a JS error from orphaned
        // metadata comments in the logical children array.
        Navigate($"{ServerPathBase}/nav/interactive-in-layout");

        var h1Elem = Browser.Exists(By.Id("interactive-layout-home"));
        Browser.Equal("Hello from interactive layout", () => h1Elem.Text);

        // Use the <html> element for staleness checks. We cannot use elements inside the
        // InteractiveAuto component (e.g., layout-counter) because the SSR-to-interactive
        // transition clears and re-renders the component's DOM, making SSR element references
        // stale regardless of whether enhanced navigation was used.
        var elementForStalenessCheck = Browser.Exists(By.TagName("html"));

        // Navigate to the other page and verify enhanced navigation was used (DOM preserved)
        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("Other (interactive layout)")).Click();
        Browser.Equal("Other page with interactive layout", () => Browser.Exists(By.Id("interactive-layout-other")).Text);
        Assert.False(elementForStalenessCheck.IsStale(), "Enhanced navigation should have been used for first navigation");

        // Wait for interactivity to be established (InteractiveAuto may start as SSR/Server
        // and become interactive only after the circuit or WebAssembly runtime has connected).
        Browser.Equal("True", () => Browser.Exists(By.Id("layout-counter-interactive")).Text);

        // Now that the component is interactive, grab a reference inside it. Enhanced navigation
        // should preserve interactive component DOM, so this element must survive the next navigation.
        var layoutCounter = Browser.Exists(By.Id("layout-counter"));

        // Navigate back to home - this is the step that triggered the crash
        Browser.Exists(By.TagName("nav")).FindElement(By.LinkText("Home (interactive layout)")).Click();
        Browser.Equal("Hello from interactive layout", () => Browser.Exists(By.Id("interactive-layout-home")).Text);
        Assert.False(elementForStalenessCheck.IsStale(), "Enhanced navigation should have been used for second navigation");
        Assert.False(layoutCounter.IsStale(), "Interactive component DOM should be preserved during enhanced navigation");
        Browser.Equal("0", () => Browser.Exists(By.Id("layout-counter-value")).Text);
        Browser.Exists(By.Id("layout-counter-button")).Click();
        Browser.Equal("1", () => Browser.Exists(By.Id("layout-counter-value")).Text);

        // Verify no JavaScript errors occurred during enhanced navigation
        var logs = Browser.GetBrowserLogs(LogLevel.Warning);
        Assert.DoesNotContain(logs, log => log.Message.Contains("Error"));
    }

    private void AssertScrollPositionCorrect(bool useEnhancedNavigation, long previousScrollPosition)
    {
        // from some reason, scroll position sometimes differs by 1 pixel between enhanced and browser's navigation
        // browser's navigation is not precisely going backwards/forwards to the previous state
        var currentScrollPosition = Browser.GetScrollY();
        string messagePart = useEnhancedNavigation ? $"{previousScrollPosition}" : $"{previousScrollPosition} or {previousScrollPosition - 1}";
        bool isPreciselyWhereItWasLeft = currentScrollPosition == previousScrollPosition;
        bool isPixelLowerThanItWasLeft = currentScrollPosition == (previousScrollPosition - 1);
        bool success = useEnhancedNavigation
            ? isPreciselyWhereItWasLeft
            : (isPreciselyWhereItWasLeft || isPixelLowerThanItWasLeft);
        Assert.True(success, $"The expected scroll position was {messagePart}, but it was found at {currentScrollPosition}.");
    }

    private void AssertEnhancedNavigation(bool useEnhancedNavigation, IWebElement elementForStalenessCheck, int retryCount = 3, int delayBetweenRetriesMs = 1000)
    {
        bool enhancedNavigationDetected = false;
        string logging = "";
        string isNavigationSuppressed = "";
        for (int i = 0; i < retryCount; i++)
        {
            try
            {
                enhancedNavigationDetected = !elementForStalenessCheck.IsStale();
                Assert.Equal(useEnhancedNavigation, enhancedNavigationDetected);
                return;
            }
            catch (XunitException)
            {
                var logs = Browser.GetBrowserLogs(LogLevel.Warning);
                logging += $"{string.Join(", ", logs.Select(l => l.Message))}\n";
                isNavigationSuppressed = (string)((IJavaScriptExecutor)Browser).ExecuteScript("return sessionStorage.getItem('suppress-enhanced-navigation');");

                logging += $" isNavigationSuppressed: {isNavigationSuppressed}\n";
                // Maybe the check was done too early to change the DOM ref, retry
            }

            Thread.Sleep(delayBetweenRetriesMs);
        }
        string expectedNavigation = useEnhancedNavigation ? "enhanced navigation" : "full page load";
        string isStale = enhancedNavigationDetected ? "is not stale" : "is stale";
        throw new Exception($"Expected to use {expectedNavigation} because 'suppress-enhanced-navigation' is set to {isNavigationSuppressed} but the element from previous path {isStale}. logging={logging}");
    }

    private void AssertWeAreOnLandingPage()
    {
        string infoName = "test-info-1";
        Browser.WaitForElementToBeVisible(By.Id(infoName), timeoutInSeconds: 30);
        Browser.Equal("Scroll tests landing page", () => Browser.Exists(By.Id(infoName)).Text);
    }

    private void AssertWeAreOnNextPage()
    {
        string infoName = "test-info-2";
        Browser.WaitForElementToBeVisible(By.Id(infoName), timeoutInSeconds: 30);
        Browser.Equal("Scroll tests next page", () => Browser.Exists(By.Id(infoName)).Text);
    }

    private void WaitStreamingRendersFullPage(bool enableStreaming)
    {
        if (enableStreaming)
        {
            Browser.WaitForElementToBeVisible(By.Id("some-content"));
        }
    }

    private void AssertEnhancedUpdateCountEquals(long count)
        => Browser.Equal(count, () => ((IJavaScriptExecutor)Browser).ExecuteScript("return window.enhancedPageUpdateCount;"));

    private ScrollObservation? BeginEnhancedNavigationObservationIfEnhancedNavigation(bool useEnhancedNavigation, IWebElement elementForStalenessCheck, Func<IWebDriver, bool> domMutationPredicate) =>
        useEnhancedNavigation ? Browser.BeginScrollObservation(elementForStalenessCheck, domMutationPredicate) : null;

    private void AssertNoPrematureScrollBeforeDomSwapIfEnhancedNavigation(ScrollObservation? observation, string navigationDescription)
    {
        if (observation is not ScrollObservation context)
        {
            return;
        }

        ScrollObservationResult result;
        try
        {
            result = Browser.WaitForStaleDomOrScrollChange(context);
        }
        catch (WebDriverTimeoutException ex)
        {
            throw new XunitException($"Timed out while waiting for the DOM to update or the scroll position to change during {navigationDescription}.", ex);
        }

        if (result.Outcome == ScrollObservationOutcome.ScrollChanged)
        {
            throw new XunitException($"Detected a scroll reset before the DOM update completed during {navigationDescription}. Scroll moved from {result.InitialScrollPosition} to {result.FinalScrollPosition} before the page rendered new content.");
        }
    }

    private static Func<IWebDriver, bool> ElementWithTextAppears(By selector, string expectedText) => driver =>
    {
        var elements = driver.FindElements(selector);
        if (elements.Count == 0)
        {
            return false;
        }

        // Ensure we actually observed the new content, not just the presence of the element.
        return string.Equals(elements[0].Text, expectedText, StringComparison.Ordinal);
    };
}
