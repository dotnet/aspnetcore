// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security.Claims;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.AspNetCore.Http;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Builds the principal of the user that a test signs a browser context in as with
/// <see cref="TestSignInExtensions.SignInAsync(Microsoft.Playwright.IBrowserContext, string)"/>, in the app's process.
/// </summary>
/// <remarks>
/// <para>
/// Apps that use ASP.NET Core Identity don't need one: the test infrastructure finds the user by ID, user name, or email
/// with the app's <c>UserManager</c>, and builds the principal with its <c>SignInManager</c>, as a sign-in does. Register
/// a resolver for an app with another user store, with
/// <see cref="AppStartOptions.ConfigureTestServices(Action{Microsoft.Extensions.DependencyInjection.IServiceCollection})"/>
/// or an attribute that calls it.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// public sealed class AppUsers(AppDbContext db) : ITestUserResolver
/// {
///     public async Task&lt;ClaimsPrincipal?&gt; ResolveUserAsync(string user, HttpContext httpContext)
///         =&gt; await db.Users.FindAsync(user) is { } found ? AppPrincipal.Create(found) : null;
/// }
///
/// // In the app's test services:
/// services.AddScoped&lt;ITestUserResolver, AppUsers&gt;();
/// </code>
/// </example>
public interface ITestUserResolver
{
    /// <summary>
    /// Builds the principal of <paramref name="user"/>, or returns <see langword="null"/> if the app doesn't know the user.
    /// </summary>
    /// <param name="user">The user that the test signed in as, as the test names it.</param>
    /// <param name="httpContext">The request to authenticate, with the request's services.</param>
    /// <returns>The user's principal, or <see langword="null"/>.</returns>
    Task<ClaimsPrincipal?> ResolveUserAsync(string user, HttpContext httpContext);
}
