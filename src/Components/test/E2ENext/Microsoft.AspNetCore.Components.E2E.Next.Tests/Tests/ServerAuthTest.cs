// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.WebApp;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Legacy ServerAuthTest's own tests: a circuit gets the user of the request that connects it, so its user changes when it
// reconnects, and when its connection refreshes its authentication, on demand, automatically before the authentication
// expires, or when a long polling request asks for it. The legacy tests changed the user with the test server's sign-in
// page in another tab; these change the user of the browser context with the test infrastructure.
[TestClass]
[RequiresWebApp]
[RequiresGlobalInteractivity]
[RequiresCircuit]
public partial class ServerAuthTest : ScenarioTest
{
    // The scenarios' start option that exposes the circuit's connection (see BlazorE2E.Scenarios.lib.module.js).
    private const string AuthenticationRefresh = "scenarios.authenticationRefresh";

    [TestMethod]
    [DataRow(null, null)]
    [DataRow(null, "Someone")]
    [DataRow("Someone", null)]
    [DataRow("Someone", "Someone")]
    public async Task UpdatesAuthenticationStateWhenReconnecting(string? usernameBefore, string? usernameAfter)
    {
        await SignInAsAsync(usernameBefore);
        await NavigateToScenarioAsync("auth/authorize-view-cases");
        await AssertStateAsync(usernameBefore is null ? null : $"Welcome, {usernameBefore}!");

        await SignInAsAsync(usernameAfter);
        await using (var disconnection = await Page.DisconnectCircuitAsync())
        {
            await Expect(Page.GetReconnectionUI()).ToBeVisibleAsync();
            await disconnection.ReconnectAsync();
        }

        await Expect(Page.GetReconnectionUI()).ToBeHiddenAsync();
        await AssertStateAsync(usernameAfter is null ? null : $"Welcome, {usernameAfter}!");
    }

    // Legacy PrerenderingTest.CanAccessAuthenticationStateDuringStaticPrerendering: the server prerenders the page for the
    // user of the page's request, and the circuit starts with the user of the request that connects it. The user changes
    // after prerendering, while the page holds the Blazor script.
    [TestMethod]
    [RequiresServerSideRendering]
    [DataRow(null, null)]
    [DataRow(null, "user-a")]
    [DataRow("user-a", null)]
    [DataRow("user-a", "user-b")]
    public async Task UpdatesAuthenticationStateWhenConnectingAfterPrerendering(string? prerenderedUsername, string? interactiveUsername)
    {
        await SignInAsAsync(prerenderedUsername);
        await NavigateToScenarioAsync("auth/authorize-view-cases", async () =>
        {
            await AssertStateAsync(prerenderedUsername is null ? null : $"Welcome, {prerenderedUsername}!");
            await SignInAsAsync(interactiveUsername);
        });

        await AssertStateAsync(interactiveUsername is null ? null : $"Welcome, {interactiveUsername}!");
    }

    [TestMethod]
    [AppConfiguration(ServerEndpointScenarios.AuthenticationExpirationKey, "true")]
    [BlazorStartOption(AuthenticationRefresh, "Capture")]
    public async Task UpdatesAuthenticationStateWhenAuthenticationRefreshed()
    {
        await SignInAsAsync("user-a");
        await NavigateToScenarioAsync("auth/authorize-view-cases");
        await AssertStateAsync("Welcome, user-a!");
        var connectionId = await GetConnectionIdAsync();

        await SignInAsAsync("user-b");
        Assert.IsNull(await RefreshAuthenticationAsync());
        await AssertStateAsync("Welcome, user-b!");
        Assert.AreEqual(connectionId, await GetConnectionIdAsync());

        await SignInAsAsync(null);
        Assert.IsNull(await RefreshAuthenticationAsync());
        await AssertStateAsync(null);
        Assert.AreEqual(connectionId, await GetConnectionIdAsync());
    }

    // The connection refreshes its authentication five minutes before it expires, 35 minutes after it connected. The test
    // runs the connection's timer for that now.
    [TestMethod]
    [AppConfiguration(ServerEndpointScenarios.AuthenticationExpirationKey, "true")]
    [BlazorStartOption(AuthenticationRefresh, "Timer")]
    public async Task UpdatesAuthenticationStateWhenAuthenticationRefreshesAutomatically()
    {
        await SignInAsAsync("user-a");
        await NavigateToScenarioAsync("auth/authorize-view-cases");
        await AssertStateAsync("Welcome, user-a!");
        var connectionId = await GetConnectionIdAsync();
        await Page.WaitForFunctionAsync("() => window.runAuthenticationRefreshTimer !== undefined");

        await SignInAsAsync(null);
        await Page.EvaluateAsync("() => window.runAuthenticationRefreshTimer()");

        await AssertStateAsync(null);
        Assert.AreEqual(connectionId, await GetConnectionIdAsync());
    }

    // The long polling transport authenticates each poll. The server ends a poll after a second without messages, and the
    // next poll has the context's new user. The server answers it with 409 (authentication_refresh_required), and SignalR
    // refreshes the connection's authentication; until then, it rejects the connection's sends with 403, because sends
    // don't refresh the user (HttpConnectionDispatcher). Like the legacy test's hub, the server doesn't cap the
    // authentication's expiration: with a cap, each poll's expiration is later than the last, so every poll refreshes
    // the circuit's user and renders the page again.
    [TestMethod]
    [AppConfiguration(ServerEndpointScenarios.LongPollingPollTimeoutKey, "1000")]
    [BlazorStartOption(AuthenticationRefresh, "LongPolling")]
    [AllowErrors("the server responded with a status of 409 (Conflict)")]
    [AllowErrors("the server responded with a status of 403 (Forbidden)")]
    public async Task UpdatesAuthenticationStateWhenLongPollingRequestsAuthenticationRefresh()
    {
        await SignInAsAsync("user-a");
        await NavigateToScenarioAsync("auth/authorize-view-cases");
        await AssertStateAsync("Welcome, user-a!");
        var connectionId = await GetConnectionIdAsync();

        await SignInAsAsync("user-b");
        await AssertStateAsync("Welcome, user-b!");
        Assert.AreEqual(connectionId, await GetConnectionIdAsync());
        await AssertInteractiveAsync("Interactions: 1");

        await SignInAsAsync(null);
        await AssertStateAsync(null);
        Assert.AreEqual(connectionId, await GetConnectionIdAsync());
        await AssertInteractiveAsync("Interactions: 2");
    }

    // A user with the role that the page's AuthorizeView requires, or no user.
    private Task SignInAsAsync(string? userName)
        => userName is null
            ? Context.SignOutAsync()
            : Context.SignInAsync(new TestUser(userName) { Roles = { "TestRole" }, Claims = { new("test-claim", "Test claim value") } });

    private Task AssertStateAsync(string? welcome)
        => Expect(Page.Locator("#authorize-role .authorized, #authorize-role .not-authorized"))
            .ToHaveTextAsync(welcome ?? "You're not authorized, anonymous");

    private async Task AssertInteractiveAsync(string expected)
    {
        await Page.Locator("#auth-interactivity").ClickAsync();
        await Expect(Page.Locator("#auth-interactivity")).ToHaveTextAsync(expected);
    }

    private Task<string> GetConnectionIdAsync()
        => Page.EvaluateAsync<string>("() => window.authenticationRefreshConnection.connectionId");

    private Task<string?> RefreshAuthenticationAsync()
        => Page.EvaluateAsync<string?>("""
            () => window.authenticationRefreshConnection.refreshAuthentication().then(
                () => null,
                error => String(error))
            """);
}
