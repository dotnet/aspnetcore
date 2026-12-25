// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Components.TestServer.RazorComponents;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure.ServerFixtures;
using Microsoft.AspNetCore.Components.E2ETests.ServerRenderingTests;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.E2ETesting;
using OpenQA.Selenium;
using TestServer;
using Xunit.Abstractions;

namespace Microsoft.AspNetCore.Components.E2ETests.Tests;

// These tests are for Blazor Web implementation
// For Blazor Server and Webassembly, check SaveStateTest.cs
public class StatePersistenceWebAssemblyStartupTest : StatePersistenceTestBase
{
    public StatePersistenceWebAssemblyStartupTest(
        BrowserFixture browserFixture,
        BasicTestAppServerSiteFixture<RazorComponentEndpointsStartup<App>> serverFixture,
        ITestOutputHelper output)
        : base(browserFixture, serverFixture, output)
    {
    }

    [Fact]
    public void CanRestoreWebAssemblyStateAfterNavigatingDuringInitialRendering()
    {
        Navigate("subdir/persistent-state/wasm-startup?observeBatches=true");
        Browser.Click(By.Id("wasm-startup-confirm"));
        Browser.Exists(By.Id("wasm-startup-release"));

        Browser.Equal("WebAssembly", () => Browser.FindElement(By.Id("render-mode-wasm-startup-outgoing")).Text);

        Browser.Click(By.Id("wasm-startup-navigate"));
        Browser.Exists(By.Id("wasm-startup-destination"));
        Browser.True(() => Browser.GetBrowserLogs(LogLevel.Info)
            .Any(entry => entry.Message.Contains("WebAssembly startup outgoing root disposed", StringComparison.Ordinal)));
        WaitForWebAssemblyDestinationBatches(hasState: true, count: 1);

        Browser.Click(By.Id("wasm-startup-navigate-again"));
        Browser.Exists(By.Id("wasm-startup-final-destination"));
        WaitForWebAssemblyDestinationBatches(hasState: true, count: 2);
        Browser.Click(By.Id("wasm-startup-release"));

        Browser.Equal("Restored initial state", () => Browser.FindElement(By.Id("wasm-startup-initial-state")).Text);
        AssertWebAssemblyDestinationIsInteractive(expectedCountAfterClick: "21");
    }

    [Fact]
    public void CanRestoreWebAssemblyStateAfterNavigatingAfterInitialRendering()
    {
        Navigate("subdir/persistent-state/wasm-startup");
        Browser.Click(By.Id("wasm-startup-confirm"));
        Browser.Click(By.Id("wasm-startup-release"));
        Browser.Equal("Restored initial state", () => Browser.FindElement(By.Id("wasm-startup-initial-state")).Text);

        Browser.Click(By.Id("wasm-startup-navigate"));
        Browser.Exists(By.Id("wasm-startup-destination"));
        AssertWebAssemblyDestinationIsInteractive();
    }

    [Fact]
    public void CanRestoreWebAssemblyStateAfterNavigatingAwayFromPendingInitialRender()
    {
        Navigate("subdir/persistent-state/wasm-startup?removeGate=true");
        Browser.Click(By.Id("wasm-startup-confirm"));
        Browser.Exists(By.Id("wasm-startup-release"));

        Browser.Click(By.Id("wasm-startup-navigate"));
        Browser.Exists(By.Id("wasm-startup-destination"));
        Browser.True(() => Browser.GetBrowserLogs(LogLevel.Info)
            .Any(entry => entry.Message.Contains("WebAssembly startup gate disposed while initialization was pending", StringComparison.Ordinal)));

        AssertWebAssemblyDestinationIsInteractive();
    }

    [Fact]
    public void CanRestoreWebAssemblyStartupStateAfterNavigatingWithoutPersistedState()
    {
        Navigate("subdir/persistent-state/wasm-startup?withoutState=true&observeBatches=true");
        Browser.Click(By.Id("wasm-startup-confirm"));
        Browser.Exists(By.Id("wasm-startup-release"));
        Browser.Equal("WebAssembly", () => Browser.FindElement(By.Id("render-mode-wasm-startup-outgoing")).Text);

        Browser.Click(By.Id("wasm-startup-navigate"));
        Browser.Exists(By.Id("wasm-startup-destination"));
        Browser.True(() => Browser.GetBrowserLogs(LogLevel.Info)
            .Any(entry => entry.Message.Contains("WebAssembly startup outgoing root disposed", StringComparison.Ordinal)));
        WaitForWebAssemblyDestinationBatches(hasState: false, count: 1);
        Browser.Click(By.Id("wasm-startup-release"));

        Browser.Equal("No initial state", () => Browser.FindElement(By.Id("wasm-startup-destination-state")).Text);
        Browser.Equal("Restored initial state", () => Browser.FindElement(By.Id("wasm-startup-initial-state")).Text);
    }

    [Fact]
    public void CanActivateWebAssemblyDestinationAfterRemovalOnlyBatchAndStartupStateIsRead()
    {
        Navigate("subdir/persistent-state/wasm-startup?keepStartupPending=true&observeBatches=true");
        Browser.Click(By.Id("wasm-startup-confirm"));
        Browser.Exists(By.CssSelector("#wasm-startup-retained #wasm-startup-release"));
        Browser.Equal("WebAssembly", () => Browser.FindElement(By.Id("render-mode-wasm-startup-outgoing")).Text);

        Browser.Click(By.Id("wasm-startup-navigate"));
        Browser.Exists(By.Id("wasm-startup-navigate-to-destination"));
        Browser.True(() => (bool)((IJavaScriptExecutor)Browser).ExecuteScript(
            "return window.wasmStartupRemovalOnlyBatchAcknowledged === true;"));
        Browser.Click(By.Id("wasm-startup-release"));
        Browser.Equal("Restored initial state", () => Browser.FindElement(By.Id("wasm-startup-initial-state")).Text);
        Browser.Exists(By.Id("wasm-startup-finish"));

        Browser.Click(By.Id("wasm-startup-navigate-to-destination"));
        WaitForWebAssemblyDestinationBatches(hasState: false, count: 1);
        Browser.Equal("No initial state", () => Browser.FindElement(By.Id("wasm-startup-destination-state")).Text);
        Browser.Click(By.Id("wasm-startup-finish"));
    }

    private void WaitForWebAssemblyDestinationBatches(bool hasState, int count)
        => Browser.True(() => (bool)((IJavaScriptExecutor)Browser).ExecuteScript(
            "return window.wasmStartupDestinationBatches.filter(hasState => hasState === arguments[0]).length === arguments[1];",
            hasState, count));

    private void AssertWebAssemblyDestinationIsInteractive(string expectedCountAfterClick = "11")
    {
        Browser.Equal("WebAssembly", () => Browser.FindElement(By.Id("render-mode-wasm-startup-browser-only")).Text);
        Browser.Click(By.Id("wasm-startup-increment"));
        Browser.Equal(expectedCountAfterClick, () => Browser.FindElement(By.Id("wasm-startup-count")).Text);
    }

}

// Keep the large theories in separate classes so their browser fixtures release sessions independently.
public class StatePersistenceRenderTest : StatePersistenceTestBase
{
    public StatePersistenceRenderTest(
        BrowserFixture browserFixture,
        BasicTestAppServerSiteFixture<RazorComponentEndpointsStartup<App>> serverFixture,
        ITestOutputHelper output)
        : base(browserFixture, serverFixture, output)
    {
    }

    // Validates that we can use persisted state across server, webassembly, and auto modes, with and without
    // streaming rendering.
    // For streaming rendering, we validate that the state is captured and restored after streaming completes.
    // For enhanced navigation we validate that the state is captured at the time components are rendered for
    // the first time on the page.
    // For auto mode, we validate that the state is captured and restored for both server and wasm runtimes.
    // In each case, we validate that the state is available until the initial set of components first render reaches quiescence. Similar to how it works for Server and WebAssembly.
    // For server we validate that the state is provided every time a circuit is initialized.
    [Theory]
    [InlineData(true, typeof(InteractiveServerRenderMode), (string)null)]
    [InlineData(true, typeof(InteractiveServerRenderMode), "ServerStreaming")]
    [InlineData(true, typeof(InteractiveWebAssemblyRenderMode), (string)null)]
    [InlineData(true, typeof(InteractiveWebAssemblyRenderMode), "WebAssemblyStreaming")]
    [InlineData(true, typeof(InteractiveAutoRenderMode), (string)null)]
    [InlineData(true, typeof(InteractiveAutoRenderMode), "AutoStreaming")]
    [InlineData(false, typeof(InteractiveServerRenderMode), (string)null)]
    [InlineData(false, typeof(InteractiveServerRenderMode), "ServerStreaming")]
    [InlineData(false, typeof(InteractiveWebAssemblyRenderMode), (string)null)]
    [InlineData(false, typeof(InteractiveWebAssemblyRenderMode), "WebAssemblyStreaming")]
    [InlineData(false, typeof(InteractiveAutoRenderMode), (string)null)]
    [InlineData(false, typeof(InteractiveAutoRenderMode), "AutoStreaming")]
    public void CanRenderComponentWithPersistedState(bool suppressEnhancedNavigation, Type renderMode, string streaming)
    {
        var mode = renderMode switch
        {
            var t when t == typeof(InteractiveServerRenderMode) => "server",
            var t when t == typeof(InteractiveWebAssemblyRenderMode) => "wasm",
            var t when t == typeof(InteractiveAutoRenderMode) => "auto",
            _ => throw new ArgumentException($"Unknown render mode: {renderMode.Name}")
        };

        if (!suppressEnhancedNavigation)
        {
            // Navigate to a page without components first to make sure that we exercise rendering components
            // with enhanced navigation on.
            if (streaming == null)
            {
                Navigate($"subdir/persistent-state/page-no-components?render-mode={mode}&suppress-autostart");
            }
            else
            {
                Navigate($"subdir/persistent-state/page-no-components?render-mode={mode}&streaming-id={streaming}&suppress-autostart");
            }
            if (mode == "auto")
            {
                BlockWebAssemblyResourceLoad();
            }
            Browser.Click(By.Id("call-blazor-start"));
            Browser.Click(By.Id("page-with-components-link"));
        }
        else
        {
            // For auto mode, the WebAssembly resource load is blocked on the destination page right before
            // Blazor starts. The page loaded here auto-starts Blazor, which would consume the one-shot block flag.
            EnhancedNavigationTestUtil.SuppressEnhancedNavigation(this, true);
        }

        if (mode != "auto")
        {
            RenderComponentsWithPersistentStateAndValidate(suppressEnhancedNavigation, mode, renderMode, streaming);
        }
        else
        {
            // For auto mode, validate that the state is persisted for both runtimes and is able
            // to be loaded on server and wasm.
            RenderComponentsWithPersistentStateAndValidate(suppressEnhancedNavigation, mode, renderMode, streaming, interactiveRuntime: "server");

            UnblockWebAssemblyResourceLoad();
            Browser.Navigate().Refresh();

            RenderComponentsWithPersistentStateAndValidate(suppressEnhancedNavigation, mode, renderMode, streaming, interactiveRuntime: "wasm");
        }
    }
}

public class StatePersistenceEnhancedNavigationTest : StatePersistenceTestBase
{
    public StatePersistenceEnhancedNavigationTest(
        BrowserFixture browserFixture,
        BasicTestAppServerSiteFixture<RazorComponentEndpointsStartup<App>> serverFixture,
        ITestOutputHelper output)
        : base(browserFixture, serverFixture, output)
    {
    }

    // Validates that we can use persisted state across server, webassembly, and auto modes, with and without
    // streaming rendering.
    // For streaming rendering, we validate that the state is captured and restored after streaming completes.
    // For enhanced navigation we validate that the state is captured at the time components are rendered for
    // the first time on the page.
    // For auto mode, we validate that the state is captured and restored for both server and wasm runtimes.
    // In each case, we validate that the state is available until the initial set of components first render reaches quiescence. Similar to how it works for Server and WebAssembly.
    // For server we validate that the state is provided every time a circuit is initialized.
    [Theory]
    [InlineData(typeof(InteractiveServerRenderMode), (string)null, "yes")]
    [InlineData(typeof(InteractiveServerRenderMode), "ServerStreaming", "yes")]
    [InlineData(typeof(InteractiveWebAssemblyRenderMode), (string)null, "yes")]
    [InlineData(typeof(InteractiveWebAssemblyRenderMode), "WebAssemblyStreaming", "yes")]
    [InlineData(typeof(InteractiveAutoRenderMode), (string)null, "yes")]
    [InlineData(typeof(InteractiveAutoRenderMode), "AutoStreaming", "yes")]
    [InlineData(typeof(InteractiveServerRenderMode), (string)null, null)]
    [InlineData(typeof(InteractiveServerRenderMode), "ServerStreaming", null)]
    [InlineData(typeof(InteractiveWebAssemblyRenderMode), (string)null, null)]
    [InlineData(typeof(InteractiveWebAssemblyRenderMode), "WebAssemblyStreaming", null)]
    [InlineData(typeof(InteractiveAutoRenderMode), (string)null, null)]
    [InlineData(typeof(InteractiveAutoRenderMode), "AutoStreaming", null)]
    public void CanUpdateComponentsWithPersistedStateAndEnhancedNavUpdates(
        Type renderMode,
        string streaming,
        string key)
    {
        var mode = renderMode switch
        {
            var t when t == typeof(InteractiveServerRenderMode) => "server",
            var t when t == typeof(InteractiveWebAssemblyRenderMode) => "wasm",
            var t when t == typeof(InteractiveAutoRenderMode) => "auto",
            _ => throw new ArgumentException($"Unknown render mode: {renderMode.Name}")
        };

        // Navigate to a page without components first to make sure that we exercise rendering components
        // with enhanced navigation on.
        NavigateToInitialPage(streaming, mode, key);
        if (mode == "auto")
        {
            BlockWebAssemblyResourceLoad();
        }
        Browser.Click(By.Id("call-blazor-start"));
        Browser.Click(By.Id("page-with-components-link-and-declarative-state"));

        if (mode != "auto")
        {
            RenderComponentsWithDeclarativePersistentStateAndValidate(mode, renderMode, streaming, stateValue: "other");
        }
        else
        {
            // For auto mode, validate that the state is persisted for both runtimes and is able
            // to be loaded on server and wasm.
            RenderComponentsWithDeclarativePersistentStateAndValidate(mode, renderMode, streaming, interactiveRuntime: "server", stateValue: "other");

            UnblockWebAssemblyResourceLoad();
            Browser.Navigate().Refresh();
            NavigateToInitialPage(streaming, mode, key);
            Browser.Click(By.Id("call-blazor-start"));
            Browser.Click(By.Id("page-with-components-link-and-declarative-state"));

            RenderComponentsWithDeclarativePersistentStateAndValidate(mode, renderMode, streaming, interactiveRuntime: "wasm", stateValue: "other");
        }

        void NavigateToInitialPage(string streaming, string mode, string key)
        {
            if (key == null)
            {
                if (streaming == null)
                {
                    Navigate($"subdir/persistent-state/page-no-components?render-mode={mode}&suppress-autostart");
                }
                else
                {
                    Navigate($"subdir/persistent-state/page-no-components?render-mode={mode}&streaming-id={streaming}&suppress-autostart");
                }
            }
            else
            {
                if (streaming == null)
                {
                    Navigate($"subdir/persistent-state/page-no-components?render-mode={mode}&key={key}&suppress-autostart");
                }
                else
                {
                    Navigate($"subdir/persistent-state/page-no-components?render-mode={mode}&key={key}&streaming-id={streaming}&suppress-autostart");
                }
            }
        }
    }

    private void RenderComponentsWithDeclarativePersistentStateAndValidate(
    string mode,
    Type renderMode,
    string streaming,
    string interactiveRuntime = null,
    string stateValue = "restored")
    {
        AssertDeclarativePageState(
            mode: mode,
            renderMode: renderMode.Name,
            interactive: streaming == null,
            stateValue: stateValue,
            streamingId: streaming,
            streamingCompleted: false,
            interactiveRuntime: interactiveRuntime);

        if (streaming == null)
        {
            Browser.Click(By.Id("enhanced-nav-update"));
            AssertDeclarativePageState(
                mode: mode,
                renderMode: renderMode.Name,
                interactive: streaming == null,
                stateValue: "updated",
                streamingId: streaming,
                streamingCompleted: false,
                interactiveRuntime: interactiveRuntime);
            return;
        }

        Browser.Click(By.Id("end-streaming"));

        AssertDeclarativePageState(
            mode: mode,
            renderMode: renderMode.Name,
            interactive: true,
            stateValue: stateValue,
            streamingId: streaming,
            streamingCompleted: true,
            interactiveRuntime: interactiveRuntime);

        Browser.Click(By.Id("enhanced-nav-update"));
        Browser.Click(By.Id("end-streaming"));
        AssertDeclarativePageState(
            mode: mode,
            renderMode: renderMode.Name,
            interactive: true,
            stateValue: "updated",
            streamingId: streaming,
            streamingCompleted: true,
            interactiveRuntime: interactiveRuntime);

        return;
    }
}

public class StatePersistenceTest : StatePersistenceTestBase
{
    public StatePersistenceTest(
        BrowserFixture browserFixture,
        BasicTestAppServerSiteFixture<RazorComponentEndpointsStartup<App>> serverFixture,
        ITestOutputHelper output)
        : base(browserFixture, serverFixture, output)
    {
    }

    [Theory]
    [InlineData((string)null)]
    [InlineData("ServerStreaming")]
    public async Task StateIsProvidedEveryTimeACircuitGetsCreated(string streaming)
    {
        var mode = "server";
        if (streaming == null)
        {
            Navigate($"subdir/persistent-state/page-no-components?render-mode={mode}");
        }
        else
        {
            Navigate($"subdir/persistent-state/page-no-components?render-mode={mode}&streaming-id={streaming}");
        }
        Browser.Click(By.Id("page-with-components-link"));

        RenderComponentsWithPersistentStateAndValidate(suppressEnhancedNavigation: false, mode, typeof(InteractiveServerRenderMode), streaming);
        Browser.Click(By.Id("page-no-components-link"));
        // Ensure that the circuit is gone.
        await Task.Delay(1000);
        Browser.Click(By.Id("page-with-components-link-and-state"));
        RenderComponentsWithPersistentStateAndValidate(suppressEnhancedNavigation: false, mode, typeof(InteractiveServerRenderMode), streaming, stateValue: "other");
    }

    // Regression test for https://github.com/dotnet/aspnetcore/issues/63895
    // The first enhanced navigation to a page with interactive components goes through the initial
    // root component update, which reads the persisted state independently. Subsequent enhanced
    // navigations activate components through 'updateRootComponents' instead, and used to drop the
    // persisted state because the renderer had not been assigned to the component yet at the time
    // we decided which persisted state to look for.
    [Theory]
    [InlineData("server", typeof(InteractiveServerRenderMode))]
    [InlineData("wasm", typeof(InteractiveWebAssemblyRenderMode))]
    public void StateIsRestoredOnSubsequentEnhancedNavigationsToPagesWithComponents(string mode, Type renderMode)
    {
        // The test app tears down idle circuits aggressively. Keep the circuit alive so that the
        // second activation happens on the existing runtime through a root component update,
        // instead of through circuit creation, which reads the persisted state independently.
        Navigate($"subdir/persistent-state/page-no-components?render-mode={mode}");
        ((IJavaScriptExecutor)Browser).ExecuteScript("sessionStorage.setItem('keep-circuit-alive', 'true')");
        Navigate($"subdir/persistent-state/page-no-components?render-mode={mode}");

        // First enhanced navigation to a page with components. This activates the runtime.
        Browser.Click(By.Id("page-with-components-link"));
        RenderComponentsWithPersistentStateAndValidate(suppressEnhancedNavigation: false, mode, renderMode, streaming: null);

        // Navigate away and back. The runtime is already running, so the components get activated
        // through a root component update rather than through the initial update.
        Browser.Click(By.Id("page-no-components-link"));
        Browser.Click(By.Id("page-with-components-link-and-state"));

        RenderComponentsWithPersistentStateAndValidate(
            suppressEnhancedNavigation: false,
            mode,
            renderMode,
            streaming: null,
            stateValue: "other");
    }

    // Same regression as above, but with streaming rendering, where the persisted state only reaches
    // the document on a streaming update at the end of the response, after the interactive components
    // have already been discovered.
    [Theory]
    [InlineData("server", typeof(InteractiveServerRenderMode), "ServerStreaming")]
    [InlineData("wasm", typeof(InteractiveWebAssemblyRenderMode), "WebAssemblyStreaming")]
    public void StateIsRestoredOnSubsequentEnhancedNavigationsWithStreamingRendering(string mode, Type renderMode, string streaming)
    {
        Navigate($"subdir/persistent-state/page-no-components?render-mode={mode}");
        ((IJavaScriptExecutor)Browser).ExecuteScript("sessionStorage.setItem('keep-circuit-alive', 'true')");
        Navigate($"subdir/persistent-state/page-no-components?render-mode={mode}&streaming-id={streaming}");

        // First enhanced navigation to a page with components. This activates the runtime.
        Browser.Click(By.Id("page-with-components-link-and-declarative-state"));
        EndStreamingAndAssertStateIsRestored();

        // Navigate away and back. The runtime is already running, so the components get activated
        // through a root component update rather than through the initial update.
        Browser.Click(By.Id("page-no-components-link"));
        Browser.Click(By.Id("page-with-components-link-and-declarative-state"));
        EndStreamingAndAssertStateIsRestored();

        void EndStreamingAndAssertStateIsRestored()
        {
            // Wait for the component to be streaming before releasing it, so that we know the
            // persisted state is emitted after the components have been discovered.
            AssertDeclarativePageState(
                mode: mode,
                renderMode: renderMode.Name,
                interactive: false,
                stateValue: null,
                streamingId: streaming,
                streamingCompleted: false);

            Browser.Click(By.Id("end-streaming"));

            AssertDeclarativePageState(
                mode: mode,
                renderMode: renderMode.Name,
                interactive: true,
                stateValue: "other",
                streamingId: streaming,
                streamingCompleted: true);
        }
    }

    [Theory]
    [InlineData("ServerNonPrerendered")]
    [InlineData("WebAssemblyNonPrerendered")]
    public void PersistentStateIsSupportedInDynamicJSRoots(string renderMode)
    {
        Navigate($"subdir/WasmMinimal/dynamic-js-root.html?renderMode={renderMode}");

        Browser.Equal("Counter", () => Browser.Exists(By.TagName("h1")).Text);
        Browser.Equal("Current count: 0", () => Browser.Exists(By.CssSelector("p[role='status']")).Text);

        Browser.Click(By.CssSelector("button.btn-primary"));
        Browser.Equal("Current count: 1", () => Browser.Exists(By.CssSelector("p[role='status']")).Text);
    }
}

public abstract class StatePersistenceTestBase : ServerTestBase<BasicTestAppServerSiteFixture<RazorComponentEndpointsStartup<App>>>
{
    private static int _nextStreamingIdContext;

    protected StatePersistenceTestBase(
        BrowserFixture browserFixture,
        BasicTestAppServerSiteFixture<RazorComponentEndpointsStartup<App>> serverFixture,
        ITestOutputHelper output)
        : base(browserFixture, serverFixture, output)
    {
    }

    // Separate contexts to ensure that caches and other state don't interfere across tests.
    public override Task InitializeAsync()
        => InitializeAsync(BrowserFixture.StreamingContext + _nextStreamingIdContext++);

    protected void BlockWebAssemblyResourceLoad()
    {
        // Clear local storage so that the resource hash is not found
        ((IJavaScriptExecutor)Browser).ExecuteScript("localStorage.clear()");

        ((IJavaScriptExecutor)Browser).ExecuteScript("sessionStorage.setItem('block-load-boot-resource', 'true')");

        // Clear caches so that we can block the resource load
        ((IJavaScriptExecutor)Browser).ExecuteScript("caches.keys().then(keys => keys.forEach(key => caches.delete(key)))");
    }

    protected void UnblockWebAssemblyResourceLoad()
    {
        ((IJavaScriptExecutor)Browser).ExecuteScript("window.unblockLoadBootResource()");
        Browser.Exists(By.Id("unblocked-wasm"));
    }

    protected void RenderComponentsWithPersistentStateAndValidate(
        bool suppressEnhancedNavigation,
        string mode,
        Type renderMode,
        string streaming,
        string interactiveRuntime = null,
        string stateValue = "restored")
    {
        // No need to navigate if we are using enhanced navigation, the tests will have already navigated to the page via a link.
        if (suppressEnhancedNavigation)
        {
            // In this case we suppress auto start to check some server side state before we boot Blazor.
            if (streaming == null)
            {
                Navigate($"subdir/persistent-state/page-with-components?render-mode={mode}&suppress-autostart");
            }
            else
            {
                Navigate($"subdir/persistent-state/page-with-components?render-mode={mode}&streaming-id={streaming}&suppress-autostart");
            }

            AssertPageState(
                mode: mode,
                renderMode: renderMode.Name,
                interactive: false,
                stateFound: true,
                stateValue: stateValue,
                streamingId: streaming,
                streamingCompleted: false,
                interactiveRuntime: interactiveRuntime);

            if (mode == "auto" && interactiveRuntime == "server")
            {
                BlockWebAssemblyResourceLoad();
            }

            Browser.Click(By.Id("call-blazor-start"));
        }

        AssertPageState(
            mode: mode,
            renderMode: renderMode.Name,
            interactive: streaming == null,
            stateFound: true,
            stateValue: stateValue,
            streamingId: streaming,
            streamingCompleted: false,
            interactiveRuntime: interactiveRuntime);

        if (streaming == null)
        {
            return;
        }

        Browser.Click(By.Id("end-streaming"));

        AssertPageState(
            mode: mode,
            renderMode: renderMode.Name,
            interactive: true,
            stateFound: true,
            stateValue: stateValue,
            streamingId: streaming,
            streamingCompleted: true,
            interactiveRuntime: interactiveRuntime);
    }

    private void AssertPageState(
        string mode,
        string renderMode,
        bool interactive,
        bool stateFound,
        string stateValue,
        string streamingId = null,
        bool streamingCompleted = false,
        string interactiveRuntime = null)
    {
        Browser.Equal($"Render mode: {renderMode}", () => Browser.FindElement(By.Id("render-mode")).Text);
        Browser.Equal($"Streaming id:{streamingId}", () => Browser.FindElement(By.Id("streaming-id")).Text);
        Browser.Equal($"Interactive: {interactive}", () => Browser.FindElement(By.Id("interactive")).Text);
        if (streamingId == null || streamingCompleted)
        {
            interactiveRuntime = !interactive ? "none" : mode == "server" || mode == "wasm" ? mode : (interactiveRuntime ?? throw new InvalidOperationException("Specify interactiveRuntime for auto mode"));

            Browser.Equal($"Interactive runtime: {interactiveRuntime}", () => Browser.FindElement(By.Id("interactive-runtime")).Text);
            Browser.Equal($"State found:{stateFound}", () => Browser.FindElement(By.Id("state-found")).Text);
            Browser.Equal($"State value:{stateValue}", () => Browser.FindElement(By.Id("state-value")).Text);
        }
        else
        {
            Browser.Equal("Streaming: True", () => Browser.FindElement(By.Id("streaming")).Text);
        }
    }

    protected void AssertDeclarativePageState(
        string mode,
        string renderMode,
        bool interactive,
        string stateValue,
        string streamingId = null,
        bool streamingCompleted = false,
        string interactiveRuntime = null)
    {
        Browser.Equal($"Render mode: {renderMode}", () => Browser.FindElement(By.Id("render-mode")).Text);
        Browser.Equal($"Streaming id:{streamingId}", () => Browser.FindElement(By.Id("streaming-id")).Text);
        Browser.Equal($"Interactive: {interactive}", () => Browser.FindElement(By.Id("interactive")).Text);
        if (streamingId == null || streamingCompleted)
        {
            interactiveRuntime = !interactive ? "none" : mode == "server" || mode == "wasm" ? mode : (interactiveRuntime ?? throw new InvalidOperationException("Specify interactiveRuntime for auto mode"));

            Browser.Equal($"Interactive runtime: {interactiveRuntime}", () => Browser.FindElement(By.Id("interactive-runtime")).Text);
            Browser.Equal($"State value:{stateValue}", () => Browser.FindElement(By.Id("state-value")).Text);
        }
        else
        {
            Browser.Equal("Streaming: True", () => Browser.FindElement(By.Id("streaming")).Text);
        }
    }
}
