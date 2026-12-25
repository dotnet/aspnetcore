// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Authorization;

namespace Microsoft.AspNetCore.Components.Authorization;

/// <summary>
/// Provides information about an authorization failure, including the user's authentication state and the authorization result.
/// </summary>
public sealed class AuthorizationFailedContext
{
    /// <summary>
    /// Constructs an instance of <see cref="AuthorizationFailedContext"/>.
    /// </summary>
    /// <param name="authenticationState">The <see cref="Authorization.AuthenticationState"/> for the current user.</param>
    /// <param name="authorizationResult">The <see cref="AuthorizationResult"/> produced by authorization evaluation.</param>
    public AuthorizationFailedContext(AuthenticationState authenticationState, AuthorizationResult authorizationResult)
    {
        ArgumentNullException.ThrowIfNull(authenticationState);
        ArgumentNullException.ThrowIfNull(authorizationResult);

        AuthenticationState = authenticationState;
        AuthorizationResult = authorizationResult;
    }

    /// <summary>
    /// Gets the <see cref="Authorization.AuthenticationState"/> for the current user.
    /// </summary>
    public AuthenticationState AuthenticationState { get; }

    /// <summary>
    /// Gets the <see cref="AuthorizationResult"/> produced when authorization failed.
    /// </summary>
    public AuthorizationResult AuthorizationResult { get; }
}
