// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// [SupplyParameterFromSession] in static server-side rendering.
/// </summary>
[UITest]
[RequiresStaticRendering]
public partial class SupplyParameterFromSessionAttributeTest : ScenarioTest
{
    [TestMethod]
    public async Task SupplyParameterCanReadFromSession()
    {
        await Page.GotoAsync("supply-parameter-from-session");

        await Page.Locator("#input-email").FillAsync("email");
        await Page.Locator("#set-email").ClickAsync();

        await Expect(Page.Locator("#text-email")).ToHaveTextAsync("email");
    }

    [TestMethod]
    public async Task SupplyParameterNullWhenNoKeyInSession()
    {
        await Page.GotoAsync("supply-parameter-from-session");

        await Page.Locator("#input-email").FillAsync("email");
        await Page.Locator("#set-email").ClickAsync();

        await Expect(Page.Locator("#text-email")).ToHaveTextAsync("email");
        await Expect(Page.Locator("#text-null")).ToHaveTextAsync("");
    }

    [TestMethod]
    public async Task SupplyParameterWorksWithRedirect()
    {
        await Page.GotoAsync("supply-parameter-from-session");

        await Page.Locator("#input-email-redirect").FillAsync("email");
        await Page.Locator("#set-email-redirect").ClickAsync();

        await Expect(Page.Locator("h3")).ToHaveTextAsync("SupplyParameterFromSessionNavigationComponent");
        await Expect(Page.Locator("#text-email")).ToHaveTextAsync("email");
    }

    [TestMethod]
    public async Task SupplyParameterPersistThroughNavigationAndBack()
    {
        await Page.GotoAsync("supply-parameter-from-session");

        await Page.Locator("#input-number").FillAsync("12345");
        await Page.Locator("#set-number").ClickAsync();
        await Page.Locator("#redirect").ClickAsync();

        await Expect(Page.Locator("#text-number")).ToHaveTextAsync("12345");
    }
}

/// <summary>
/// [SupplyParameterFromSession] and [SupplyParameterFromTempData] supply values only while the server renders: an
/// interactive render doesn't get them. The Selenium test checked an empty session; here the session and TempData have
/// values, which prerendering shows, so the interactive render's "(empty)" isn't vacuous.
/// </summary>
[UITest]
[RequiresInteractivity]
[RequiresServerSideRendering]
public partial class SupplyParameterFromInteractiveTest : ScenarioTest
{
    // With WebAssembly, nothing supplies the parameter, so it keeps its initial value, "(empty)". With Server, the
    // server's supplier sets it to null (see the migration log).
    private static Regex NotSupplied() => new("^(\\(empty\\))?$");

    [TestMethod]
    public async Task SupplyParameterFromSessionDoesNotWorkInInteractiveMode()
    {
        await Page.GotoAsync("supply-parameter-from-session");
        await Page.Locator("#input-email").FillAsync("email");
        await Page.Locator("#set-email").ClickAsync();
        await Expect(Page.Locator("#text-email")).ToHaveTextAsync("email");

        await NavigateToScenarioAsync(
            "session/interactive",
            assertServerRenderedOutput: () => Expect(Page.Locator("#session-value")).ToHaveTextAsync("email"));

        await Expect(Page.Locator("#session-value")).ToHaveTextAsync(NotSupplied());
    }

    [TestMethod]
    public async Task SupplyParameterFromTempDataDoesNotWorkInInteractiveMode()
    {
        await Page.GotoAsync("tempdata");
        await Page.Locator("#set-supply-from-tempdata").ClickAsync();
        await Expect(Page.Locator("#supply-parameter-from-tempdata")).ToHaveTextAsync("Supplied from TempData");

        await NavigateToScenarioAsync(
            "session/interactive",
            assertServerRenderedOutput: () => Expect(Page.Locator("#tempdata-value")).ToHaveTextAsync("Supplied from TempData"));

        await Expect(Page.Locator("#tempdata-value")).ToHaveTextAsync(NotSupplied());
    }
}

/// <summary>
/// Session and TempData values that streaming pages write after the response has started. The session middleware commits
/// the session after the response, so the values persist, except on the first request, when the session cookie can no
/// longer be set. The pages wait on the streaming end lock instead of a delay.
/// </summary>
[UITest]
[RequiresStaticRendering]
public partial class StreamingSessionPersistenceTest : ScenarioTest
{
    // The app has one service override, so this one does both.
    protected override Task ConfigureAppAsync(TestOptions options)
    {
        options.App.ConfigureServices(LockedStreamingWithSessionTempData);
        return Task.CompletedTask;
    }

    private static void LockedStreamingWithSessionTempData(IServiceCollection services)
    {
        LockedStreamingControl.Register(services);
        SessionTempDataAttribute.UseSessionStorage(services);
    }

    private async Task StreamAsync(string url, string done)
    {
        await Page.GotoAsync(url, new() { WaitUntil = WaitUntilState.Commit });
        await GetServerLock(LockedStreamingControl.End).WaitUntilReachedAsync();
        await GetServerLock(LockedStreamingControl.End).ReleaseAsync();
        await Expect(Page.Locator(done)).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task StreamingSSR_PersistsSupplyParameterFromSession_AfterAsyncRendering()
    {
        // A new browser context has no session cookie, like the Selenium test, which deleted it.
        await StreamAsync("streaming-session-persistence", "#streaming-complete");

        await Page.GotoAsync("supply-parameter-from-session");
        await Expect(Page.Locator("#text-email")).ToHaveTextAsync("set-during-streaming");
    }

    [TestMethod]
    public async Task StreamingSSR_PersistsSupplyParameterFromTempData_AfterAsyncRendering()
    {
        await StreamAsync("streaming-session-persistence", "#streaming-complete");

        await Page.GotoAsync("tempdata");
        await Expect(Page.Locator("#supply-parameter-from-tempdata")).ToHaveTextAsync("tempdata-set-during-streaming");
    }

    [TestMethod]
    public async Task StreamingSSR_PersistsTempDataCascadingParameter_AfterAsyncRendering()
    {
        await StreamAsync("streaming-session-persistence", "#streaming-complete");

        await Page.GotoAsync("tempdata");
        await Expect(Page.Locator("#message")).ToHaveTextAsync("streaming-tempdata-message");
    }

    [TestMethod]
    public async Task StreamingSSR_DeferredChildSubscription_DoesNotPersistSession_OnFirstRequest()
    {
        // No session yet: the child that writes it renders after the response has started.
        await StreamAsync("streaming-parent-with-deferred-child", "#deferred-child-done");

        await Page.GotoAsync("supply-parameter-from-session");
        await Expect(Page.Locator("h3")).ToHaveTextAsync("SupplyParameterFromSessionComponent");
        await Expect(Page.Locator("#text-email")).ToHaveTextAsync(string.Empty);
    }
}
