// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using BlazorE2E.NotFoundApp.Components;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// NavigationManager.NotFound() in statically rendered pages, in an app of its own (BlazorE2E.NotFoundApp) whose shape each
// test declares with [AppConfiguration("NotFound:...")]: re-execution of 404 responses, Blazor's router with or without a
// NotFoundPage, a router of the app's own, the app setting the not-found path, an OnNavigateAsync handler, and
// AuthorizeRouteView. Each shape is an app instance. The Selenium suite's app chose them per request, by query string and
// path prefix. The tests don't depend on the run's configuration, so they run once, with static rendering.
[TestClass]
[RequiresStaticRendering]
[AllowErrors("the server responded with a status of 404")]
public partial class NotFoundTest : PageTest<App>
{
    private const string ReExecution = "NotFound:ReExecution";
    private const string CustomPage = "NotFound:CustomPage";
    private const string CustomRouter = "NotFound:CustomRouter";

    private ILocator TestInfo => Page.Locator("#test-info");

    [TestMethod]
    [DataRow(true, true, false)]
    [DataRow(true, false, false)]
    [DataRow(false, true, false)]
    [DataRow(false, false, false)]
    [DataRow(true, true, true)]
    [DataRow(true, false, true)]
    [DataRow(false, true, true)]
    [DataRow(false, false, true)]
    [AppConfiguration(ReExecution, FromParameter = nameof(hasReExecutionMiddleware))]
    [AppConfiguration(CustomPage, FromParameter = nameof(hasCustomNotFoundPage))]
    public async Task NotFoundSetOnInitialization_ResponseNotStarted_SSR(bool hasReExecutionMiddleware, bool hasCustomNotFoundPage, bool doAsync)
    {
        // The Selenium tests NotFoundSetOnInitialization_ResponseNotStarted_SSR and ..._AfterAsyncOperation_... (doAsync).
        var url = $"set-not-found-ssr?doAsync={doAsync}";
        var response = await GoToAsync(url);

        await AssertNotFoundResponseAsync(response, hasReExecutionMiddleware, hasCustomNotFoundPage);
        AssertUrl(url);
    }

    [TestMethod]
    [DataRow(true, true)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    [AppConfiguration(CustomRouter, FromParameter = nameof(customRouter))]
    [AppConfiguration("NotFound:AppSetsPath", "true")]
    public async Task NotFoundSetOnInitialization_ApplicationSubscribesToNotFoundEventToSetNotFoundPath_SSR(bool streaming, bool customRouter)
    {
        // Without re-execution, the framework renders the path that the app sets, but not with the app's router when the
        // response hasn't started: only re-execution could render it then.
        var url = streaming ? "set-not-found-ssr-streaming" : "set-not-found-ssr";
        await GoToAsync(url);

        if (!streaming && customRouter)
        {
            await Expect(TestInfo).ToHaveTextAsync("Any content");
        }
        else
        {
            await AssertCustomNotFoundPageAsync();
        }

        AssertUrl(url);
    }

    // The router authorizes its not-found page like its other pages: an anonymous user gets its not-authorized content.
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [AppConfiguration("NotFound:AuthorizedPage", "true")]
    [AppConfiguration("NotFound:AppSetsPath", FromParameter = nameof(appSetsPath))]
    public async Task NotFoundSetOnInitialization_AuthorizedNotFoundPage_AnonymousUser_RendersNotAuthorizedContent(bool appSetsPath)
    {
        // The Selenium tests NotFoundSetOnInitialization_AuthorizedNotFoundPage_AnonymousUser_RendersNotAuthorizedContent and
        // ..._AppSetsEventArgsPathToAuthorizedRoute_AnonymousUser_... (appSetsPath).
        var url = "set-not-found-ssr";
        await GoToAsync(url);

        await Expect(Page.Locator("#not-authorized-content")).ToHaveTextAsync("Not authorized to view this page.");
        await Expect(Page.Locator("#protected-not-found-content")).ToHaveCountAsync(0);
        AssertUrl(url);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [AppConfiguration(ReExecution, FromParameter = nameof(hasReExecutionMiddleware))]
    [AppConfiguration(CustomRouter, "true")]
    public async Task NotFoundSetOnInitialization_ResponseNotStarted_CustomRouter_SSR(bool hasReExecutionMiddleware)
    {
        // The app's router has no NotFoundPage, like most custom routers, so only re-execution renders content.
        var url = "set-not-found-ssr";
        var response = await GoToAsync(url);

        await AssertNotFoundResponseAsync(response, hasReExecutionMiddleware, hasCustomNotFoundPage: false);
        AssertUrl(url);
    }

    [TestMethod]
    [DataRow(true, true)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    [AppConfiguration(ReExecution, FromParameter = nameof(hasReExecutionMiddleware))]
    [AppConfiguration(CustomPage, FromParameter = nameof(hasCustomNotFoundPage))]
    public async Task NotFoundSetOnInitialization_ResponseStarted_SSR(bool hasReExecutionMiddleware, bool hasCustomNotFoundPage)
    {
        var url = "set-not-found-ssr-streaming";
        if (!hasReExecutionMiddleware && !hasCustomNotFoundPage)
        {
            await AssertRequestFailsWithoutNotFoundContentAsync(() => Page.GotoAsync(url, new() { WaitUntil = WaitUntilState.Commit }));
            return;
        }

        await GoToAsync(url);

        await AssertNotFoundContentAsync(hasReExecutionMiddleware, hasCustomNotFoundPage);
        AssertUrl(url);
    }

    [TestMethod]
    [DataRow(true, true)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [AppConfiguration(ReExecution, FromParameter = nameof(hasReExecutionMiddleware))]
    [AppConfiguration(CustomPage, FromParameter = nameof(hasCustomNotFoundPage))]
    [BlazorStartOption("ssr.disableDomPreservation", true)]
    public async Task NotFoundSetOnInitialization_ResponseStarted_EnhancedNavigationDisabled_SSR(bool hasReExecutionMiddleware, bool hasCustomNotFoundPage)
    {
        // Without enhanced navigation, Blazor loads the not-found content's URL in full.
        var url = "set-not-found-ssr-streaming";
        await GoToAsync(url);

        await AssertNotFoundContentAsync(hasReExecutionMiddleware, hasCustomNotFoundPage);
        Assert.IsFalse(Page.Url.Contains(url, StringComparison.Ordinal), $"Expected the URL to change from '{url}', but it's '{Page.Url}'.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [AppConfiguration(ReExecution, FromParameter = nameof(hasReExecutionMiddleware))]
    [AppConfiguration(CustomRouter, "true")]
    public async Task NotFoundSetOnInitialization_ResponseStarted_CustomRouter_SSR(bool hasReExecutionMiddleware)
    {
        var url = "set-not-found-ssr-streaming";
        if (!hasReExecutionMiddleware)
        {
            await AssertRequestFailsWithoutNotFoundContentAsync(() => Page.GotoAsync(url, new() { WaitUntil = WaitUntilState.Commit }));
            return;
        }

        await GoToAsync(url);

        await AssertReExecutedPageAsync();
        AssertUrl(url);
    }

    [TestMethod]
    [DataRow(true, true, false)]
    [DataRow(true, false, false)]
    [DataRow(false, true, false)]
    [DataRow(false, false, false)]
    [DataRow(true, true, true)]
    [DataRow(true, false, true)]
    [DataRow(false, true, true)]
    [DataRow(false, false, true)]
    [AppConfiguration(ReExecution, FromParameter = nameof(hasReExecutionMiddleware))]
    [AppConfiguration(CustomPage, FromParameter = nameof(hasCustomNotFoundPage))]
    public async Task NotFoundSetOnFormSubmit_ResponseNotStarted_SSR(bool hasReExecutionMiddleware, bool hasCustomNotFoundPage, bool doAsync)
    {
        // The Selenium tests NotFoundSetOnFormSubmit_ResponseNotStarted_SSR and ..._AfterAsyncOperation_... (doAsync).
        var url = $"post-not-found-ssr?doAsync={doAsync}";
        await GoToAsync(url);

        var response = await SubmitFormAsync();

        await AssertNotFoundResponseAsync(response, hasReExecutionMiddleware, hasCustomNotFoundPage);
        AssertUrl(url);
    }

    [TestMethod]
    [AppConfiguration(ReExecution, "true")]
    [AppConfiguration(CustomRouter, "true")]
    public async Task NotFoundSetOnFormSubmit_ResponseNotStarted_CustomRouter_SSR()
    {
        var url = "post-not-found-ssr";
        await GoToAsync(url);

        await SubmitFormAsync();

        await AssertReExecutedPageAsync();
        AssertUrl(url);
    }

    [TestMethod]
    [DataRow(true, true)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    [AppConfiguration(ReExecution, FromParameter = nameof(hasReExecutionMiddleware))]
    [AppConfiguration(CustomPage, FromParameter = nameof(hasCustomNotFoundPage))]
    public async Task NotFoundSetOnFormSubmit_ResponseStarted_SSR(bool hasReExecutionMiddleware, bool hasCustomNotFoundPage)
    {
        var url = "post-not-found-ssr-streaming";
        await GoToAsync(url);
        if (!hasReExecutionMiddleware && !hasCustomNotFoundPage)
        {
            await AssertRequestFailsWithoutNotFoundContentAsync(() => Page.Locator("#not-found-form button").ClickAsync());
            return;
        }

        await SubmitFormAsync();

        await AssertNotFoundContentAsync(hasReExecutionMiddleware, hasCustomNotFoundPage);
        AssertUrl(url);
    }

    [TestMethod]
    [AppConfiguration(ReExecution, "true")]
    [AppConfiguration(CustomRouter, "true")]
    public async Task NotFoundSetOnFormSubmit_ResponseStarted_CustomRouter_SSR()
    {
        var url = "post-not-found-ssr-streaming";
        await GoToAsync(url);

        await SubmitFormAsync();

        await AssertReExecutedPageAsync();
        AssertUrl(url);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [AppConfiguration(ReExecution, "true")]
    [AppConfiguration("NotFound:ReExecutionStreams", FromParameter = nameof(streaming))]
    [AppConfiguration("NotFound:OnNavigateAsync", "true")]
    [AppContextSwitch(FrameworkSwitches.DisableThrowNavigationException, true)]
    public async Task BrowserNavigationToNotExistingPath_WithOnNavigateAsync_ReExecutesTo404(bool streaming)
    {
        // The Selenium tests BrowserNavigationToNotExistingPath_WithOnNavigateAsync_ReExecutesTo404 and ..._CanStream.
        var response = await GoToAsync("not-existing-page");

        Assert.AreEqual(404, response?.Status);
        await AssertReExecutedPageAsync();
        if (streaming)
        {
            await Expect(Page.Locator("#reexecute-streaming-status")).ToHaveTextAsync("Streaming completed.");
        }
    }

    // Loads the page, and waits until it's ready: Blazor has started, and finished any enhanced navigation, which is how
    // it renders "not found" content once the response has started.
    private async Task<IResponse?> GoToAsync(string url)
    {
        var response = await Page.GotoAsync(url);
        await Page.WaitForBlazorReadyAsync();
        return response;
    }

    // Posts the form, which the browser does without enhancement, and waits until the response's page is ready.
    private async Task<IResponse> SubmitFormAsync()
    {
        var response = await Page.RunAndWaitForResponseAsync(
            () => Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator("#not-found-form button").ClickAsync()),
            response => response.Request.Method == "POST");
        return response;
    }

    // Before the response has started, the framework renders the not-found content in the response. Without any, the
    // response is an empty 404, which the browser shows as its own page.
    private async Task AssertNotFoundResponseAsync(IResponse? response, bool hasReExecutionMiddleware, bool hasCustomNotFoundPage)
    {
        Assert.AreEqual(404, response?.Status);
        if (hasReExecutionMiddleware || hasCustomNotFoundPage)
        {
            await AssertNotFoundContentAsync(hasReExecutionMiddleware, hasCustomNotFoundPage);
        }
        else
        {
            Assert.AreEqual("", await response!.TextAsync());
            await Expect(TestInfo).ToHaveCountAsync(0);
        }
    }

    // After the response has started, an app that has no not-found content fails the request: the framework throws, and
    // the browser loses the rest of the response. The page usually shows what arrived and the console logs the failure,
    // but when the connection resets before any of the response arrives, the browser shows its error page and the console
    // logs nothing. (The Selenium test asserted nothing in this case.)
    private async Task AssertRequestFailsWithoutNotFoundContentAsync(Func<Task> action)
    {
        var requestFailed = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Page.RequestFailed += (_, request) =>
        {
            if (request.IsNavigationRequest)
            {
                requestFailed.TrySetResult(request.Failure);
            }
        };
        BrowserConsole.AllowErrors("net::ERR_CONNECTION_RESET");

        await ServerLog.RunAndWaitForErrorAsync(
            async () =>
            {
                try
                {
                    await action();
                }
                catch (PlaywrightException ex) when (ex.Message.Contains("net::ERR_CONNECTION_RESET", StringComparison.Ordinal))
                {
                    // The navigation failed before the page committed.
                }
            },
            "The NotFoundPage route must be specified or re-execution middleware has to be set to render not found content.");
        Assert.AreEqual("net::ERR_CONNECTION_RESET", await requestFailed.Task.WaitAsync(TimeSpan.FromSeconds(15)));
    }

    // The router's NotFoundPage takes precedence over re-execution.
    private Task AssertNotFoundContentAsync(bool hasReExecutionMiddleware, bool hasCustomNotFoundPage)
    {
        Assert.IsTrue(hasReExecutionMiddleware || hasCustomNotFoundPage);
        return hasCustomNotFoundPage ? AssertCustomNotFoundPageAsync() : AssertReExecutedPageAsync();
    }

    private async Task AssertCustomNotFoundPageAsync()
    {
        await Expect(TestInfo).ToHaveTextAsync("Welcome On Custom Not Found Page");

        // The page has a layout of its own.
        await Expect(Page.Locator("#about-link")).ToHaveTextAsync("About");
    }

    private Task AssertReExecutedPageAsync()
        => Expect(TestInfo).ToHaveTextAsync("Welcome On Page Re-executed After Not Found Event");

    private void AssertUrl(string url)
        => StringAssert.Matches(Page.Url, new Regex($"/{Regex.Escape(url)}$"), "The URL changed.");
}
