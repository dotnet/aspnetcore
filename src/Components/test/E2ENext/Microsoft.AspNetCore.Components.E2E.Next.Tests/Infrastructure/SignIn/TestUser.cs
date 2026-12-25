// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security.Claims;
using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// A user that a test signs a browser context in as with
/// <see cref="TestSignInExtensions.SignInAsync(Microsoft.Playwright.IBrowserContext, TestUser)"/>, for apps that read the
/// user from its claims rather than from a user store.
/// </summary>
/// <remarks>
/// The app authenticates the context's requests with a principal that has the user's name (as the
/// <see cref="ClaimTypes.Name"/> claim, and as the <see cref="ClaimTypes.NameIdentifier"/> claim unless
/// <see cref="Claims"/> has one), its <see cref="Roles"/> (as <see cref="ClaimTypes.Role"/> claims), and its
/// <see cref="Claims"/>.
/// </remarks>
public sealed class TestUser
{
    /// <summary>Creates a user named <paramref name="name"/>.</summary>
    /// <param name="name">The user's name.</param>
    public TestUser(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        Name = name;
    }

    /// <summary>Gets the user's name.</summary>
    public string Name { get; }

    /// <summary>Gets the user's roles.</summary>
    public IList<string> Roles { get; } = [];

    /// <summary>Gets the user's other claims.</summary>
    public IList<Claim> Claims { get; } = [];
}
