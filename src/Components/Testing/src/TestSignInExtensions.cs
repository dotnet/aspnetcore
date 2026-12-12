// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Signs browser contexts in and out of the apps that the test infrastructure starts, without their sign-in pages.
/// </summary>
/// <remarks>
/// <para>
/// In an app that uses authentication, the test infrastructure authenticates the requests of a signed-in context as the
/// user, instead of with the app's own authentication. Everything else stays the app's: an anonymous context gets the
/// app's challenge, such as a redirect to its sign-in page, and a signed-in user without access gets the app's forbid
/// response. Server-side rendering, interactive Server components, and the authentication state that the app passes to
/// WebAssembly components see the user.
/// </para>
/// <para>
/// The sign-in applies to the requests that the context sends after the call, to every app on this machine. A page that
/// is already open keeps its circuit, and with it the user that the circuit started with, until the page loads again,
/// as when a user signs in in another tab.
/// </para>
/// <para>
/// The user replaces the result of the app's default authentication scheme. Endpoints that name their schemes, as with
/// <c>[Authorize(AuthenticationSchemes = "...")]</c>, authenticate with those schemes and don't see the user. The app's
/// own sign-out doesn't end a test sign-in; <see cref="SignOutAsync(IBrowserContext)"/> does.
/// </para>
/// <para>
/// The test infrastructure signs users in to apps that load its hosting startup, which apps that use
/// <c>WebApplication.CreateSlimBuilder</c> and compiled (Native AOT) harnesses don't.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var user = await CreateUserAsync();            // with the app's own services or database
/// await Context.SignInAsync(user.Id);            // the app finds the user and builds the principal
/// await Page.GotoAndWaitForBlazorReadyAsync("/tickets");
///
/// await Context.SignInAsync(new TestUser("bob") { Roles = { "reader" } });   // a user that only has claims
/// await Context.SignOutAsync();
/// </code>
/// </example>
public static class TestSignInExtensions
{
    /// <summary>
    /// Signs <paramref name="context"/> in as <paramref name="user"/>, whose principal the app builds.
    /// </summary>
    /// <remarks>
    /// An app that uses ASP.NET Core Identity finds the user by ID, user name, or email, and builds the principal as a
    /// sign-in does, with the user's claims and roles from its store. Other apps need an <see cref="ITestUserResolver"/>.
    /// The app logs an error, which fails the test, if it doesn't know the user.
    /// </remarks>
    /// <param name="context">The browser context.</param>
    /// <param name="user">The user's ID, user name, or email, or what the app's <see cref="ITestUserResolver"/> accepts.</param>
    public static Task SignInAsync(this IBrowserContext context, string user)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrEmpty(user);

        return AddCookieAsync(context, TestSignIn.Serialize(user));
    }

    /// <summary>
    /// Signs <paramref name="context"/> in as <paramref name="user"/>, with a principal that has the user's claims.
    /// </summary>
    /// <param name="context">The browser context.</param>
    /// <param name="user">The user.</param>
    public static Task SignInAsync(this IBrowserContext context, TestUser user)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(user);

        return AddCookieAsync(context, TestSignIn.Serialize(user));
    }

    /// <summary>
    /// Signs <paramref name="context"/> out of the user that a <c>SignInAsync</c> method signed it in as, so that the
    /// apps authenticate its requests with their own authentication again.
    /// </summary>
    /// <param name="context">The browser context.</param>
    public static Task SignOutAsync(this IBrowserContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.ClearCookiesAsync(new() { Name = TestSignIn.CookieName });
    }

    // Like the cookies that identify the test (see BrowserTest), it reaches every app on this machine.
    private static Task AddCookieAsync(IBrowserContext context, string value)
        => context.AddCookiesAsync([new() { Name = TestSignIn.CookieName, Value = value, Url = "http://localhost", HttpOnly = true }]);
}
