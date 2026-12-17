// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios.Rendering;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Rendering of statically rendered pages, and of components with their own render modes on them.
public partial class RenderingTest : ScenarioTest
{
    private const string RenderErrorMessage = "redirection should have stopped renderer";

    // The stopping-renderer page queues its render when the test releases a server lock.
    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.ConfigureTestServices(LockedStreamingControl.Register);
        return Task.CompletedTask;
    }

    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    public async Task CanRenderLargeComponentsWithServerRenderMode()
    {
        await NavigateToScenarioAsync("rendering/large-html");

        var result = new string('*', 50000);
        foreach (var (id, renderer) in new[] { ("webassembly-prerender", "WebAssembly"), ("server-no-prerender", "Server"), ("server-prerender", "Server") })
        {
            await Expect(Page.Locator($"#{id}")).ToHaveTextAsync(result);

            // The interactive renderer rendered it, not only the server's prerendering.
            await Expect(Page.Locator($"#{id}-renderer")).ToHaveTextAsync(renderer);
        }
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task CanUseHttpContextRequestAndResponse()
    {
        await NavigateToScenarioAsync("rendering/httpcontext");
        await Expect(Page.Locator("#request-method")).ToHaveTextAsync("GET");
        await Expect(Page.Locator("#request-path")).ToHaveTextAsync("/rendering/httpcontext");

        var response = await Page.APIRequest.GetAsync("rendering/httpcontext");
        Assert.AreEqual(201, response.Status);
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task RendersEndStateOfComponentsOnSSRPage()
    {
        // The server waits for the asynchronous components before it returns the HTML.
        await NavigateToScenarioAsync(
            "rendering/ssr-page-that-delays-loading",
            () => Expect(Page.Locator("#child")).ToHaveTextAsync("loaded child"));
    }

    [TestMethod]
    [RequiresStaticRendering]
    public async Task PostRequestRendersEndStateOfComponentsOnSSRPage()
    {
        await NavigateToScenarioAsync("rendering/post-form-with-component-that-delays-loading");

        await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator("#submit-button").ClickAsync());

        await Expect(Page.Locator("#child")).ToHaveTextAsync("loaded child");
    }

    // A render that a component queues after the server redirected isn't processed: the renderer stops after the batch
    // that redirected. That's the redirection without NavigationException, as in the Blazor Web App template; with
    // NavigationException, which the Selenium test used, the page's child never runs. The row without a redirection shows
    // the same render failing the response. (The Selenium test's row for a render after the response is gone: the server
    // disposes the renderer with the request, so that render never runs, redirection or not.)
    [TestMethod]
    [RequiresMixedRenderModes]
    [DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
    [AppContextSwitch(FrameworkSwitches.DisableThrowNavigationException, true)]
    [DataRow(false, "ServerPrerendered")]
    [DataRow(true, "ServerPrerendered")]
    [DataRow(true, "ServerNonPrerendered")]
    [DataRow(true, "WebAssemblyPrerendered")]
    [DataRow(true, "WebAssemblyNonPrerendered")]
    public async Task RenderBatchQueuedAfterRedirectionIsNotProcessed(bool redirect, string renderMode)
    {
        var url = $"rendering/stopping-renderer?render-mode={renderMode}";
        if (redirect)
        {
            url += "&destination=redirect";
        }

        var responseTask = Page.APIRequest.GetAsync(url, new() { MaxRedirects = 0 });

        // With prerendering, the server initializes the component, which queues its render when the test releases the
        // lock. The server waits for the component before it responds.
        var isPrerendered = !renderMode.EndsWith("NonPrerendered", StringComparison.Ordinal);
        if (isPrerendered)
        {
            var render = GetServerLock(LockedStreamingControl.End);
            await render.WaitUntilReachedAsync();
            await ServerLog.RunAndWaitForEntryAsync(render.ReleaseAsync, AsyncComponent.RenderRequestedMessage);
        }

        var response = await responseTask;
        if (!redirect)
        {
            Assert.AreEqual(500, response.Status);
            await ServerLog.WaitForErrorAsync(RenderErrorMessage);
            return;
        }

        Assert.AreEqual(302, response.Status);
        StringAssert.EndsWith(response.Headers["location"], "/redirect");

        // The render came before the response, so the server would have processed it. The end of the test fails it if
        // the server logged the render's error. The server logs the end of the request after it sent the response.
        if (isPrerendered)
        {
            await ServerLog.WaitForEntryAsync(entry => entry.Message.StartsWith("Request finished", StringComparison.Ordinal));
            var entries = (await ServerLog.GetEntriesAsync()).Select(entry => entry.Message).ToList();
            var renderRequested = entries.FindIndex(message => message == AsyncComponent.RenderRequestedMessage);
            var requestFinished = entries.FindIndex(message => message.StartsWith("Request finished", StringComparison.Ordinal));
            Assert.IsTrue(renderRequested < requestFinished, "The component requested its render after the response.");
        }
    }
}