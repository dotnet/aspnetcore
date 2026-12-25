// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security.Claims;

namespace Microsoft.AspNetCore.Http.Connections.Internal;

/// <summary>
/// An immutable snapshot of a principal's identity, used to decide whether a later request belongs to the
/// same user as the one that negotiated a connection.
/// </summary>
/// <remarks>
/// <para>
/// The snapshot is captured eagerly from a live <see cref="ClaimsPrincipal"/>. This matters because a
/// <see cref="ClaimsIdentity"/> subclass may decide <see cref="ClaimsIdentity.IsAuthenticated"/> for itself -
/// <see cref="System.Security.Principal.GenericIdentity"/> is authenticated whenever it has a name, even
/// though its <see cref="ClaimsIdentity.AuthenticationType"/> is empty. Rebuilding such an identity as a base
/// <see cref="ClaimsIdentity"/> would silently make it unauthenticated and discard its identity claims.
/// </para>
/// <para>
/// For connection ownership, the first authenticated identity with claims or a name is authoritative. Its first
/// <c>sub</c>, <see cref="ClaimTypes.NameIdentifier"/>, or <see cref="ClaimTypes.Upn"/> claim wins. When it
/// carries none of those, its claims are used instead, ordered so that claim ordering does not affect the result.
/// When it has no claims, its nonempty <see cref="ClaimsIdentity.Name"/> is used.
/// </para>
/// </remarks>
internal sealed class UserIdentitySnapshot
{
    private static readonly string[] _preferredClaimTypes = ["sub", ClaimTypes.NameIdentifier, ClaimTypes.Upn];

    private readonly (string Type, string Value, string Issuer)? _preferredClaim;
    private readonly string[]? _authenticatedClaims;
    private readonly string? _name;

    private UserIdentitySnapshot((string Type, string Value, string Issuer) preferredClaim)
    {
        _preferredClaim = preferredClaim;
    }

    private UserIdentitySnapshot(string[] authenticatedClaims)
    {
        _authenticatedClaims = authenticatedClaims;
    }

    private UserIdentitySnapshot(string name)
    {
        _name = name;
    }

    /// <summary>
    /// Captures <paramref name="user"/>'s identity, or <see langword="null"/> when the principal has no
    /// authenticated identity with claims or a name to identify it by.
    /// </summary>
    public static UserIdentitySnapshot? Capture(ClaimsPrincipal? user)
    {
        if (user is null)
        {
            return null;
        }

        var authenticatedIdentity = GetFirstAuthenticatedIdentity(user);
        if (authenticatedIdentity is null)
        {
            return null;
        }

        if (GetUserIdentityKey(authenticatedIdentity) is { } preferredClaim)
        {
            return new UserIdentitySnapshot(preferredClaim);
        }

        List<Claim>? authenticatedClaims = null;
        foreach (var claim in authenticatedIdentity.Claims)
        {
            (authenticatedClaims ??= []).Add(claim);
        }

        if (authenticatedClaims is null)
        {
            var name = authenticatedIdentity.Name;
            return string.IsNullOrEmpty(name) ? null : new UserIdentitySnapshot(name);
        }

        return CreateClaimsSnapshot(authenticatedClaims);
    }

    /// <summary>
    /// Captures a principal using the existing identity-selection behavior for authentication refresh.
    /// </summary>
    public static UserIdentitySnapshot? CaptureForAuthenticationRefresh(ClaimsPrincipal? user)
    {
        if (user is null)
        {
            return null;
        }

        if (GetUserIdentityKeyAcrossAuthenticatedIdentities(user) is { } preferredClaim)
        {
            return new UserIdentitySnapshot(preferredClaim);
        }

        ClaimsIdentity? firstAuthenticatedIdentity = null;
        List<Claim>? authenticatedClaims = null;
        foreach (var identity in user.Identities)
        {
            if (!identity.IsAuthenticated)
            {
                continue;
            }

            firstAuthenticatedIdentity ??= identity;
            foreach (var claim in identity.Claims)
            {
                (authenticatedClaims ??= []).Add(claim);
            }
        }

        if (authenticatedClaims is null)
        {
            var name = firstAuthenticatedIdentity?.Name;
            return string.IsNullOrEmpty(name) ? null : new UserIdentitySnapshot(name);
        }

        return CreateClaimsSnapshot(authenticatedClaims);
    }

    private static UserIdentitySnapshot CreateClaimsSnapshot(List<Claim> authenticatedClaims)
    {
        authenticatedClaims.Sort(static (a, b) =>
        {
            var result = string.CompareOrdinal(a.Type, b.Type);
            if (result != 0)
            {
                return result;
            }

            result = string.CompareOrdinal(a.Value, b.Value);

            return result != 0 ? result : string.CompareOrdinal(a.Issuer, b.Issuer);
        });

        var parameters = new string[authenticatedClaims.Count * 3];
        for (var i = 0; i < authenticatedClaims.Count; i++)
        {
            var claim = authenticatedClaims[i];
            parameters[i * 3] = claim.Type;
            parameters[(i * 3) + 1] = claim.Value;
            parameters[(i * 3) + 2] = claim.Issuer;
        }

        return new UserIdentitySnapshot(parameters);
    }

    /// <summary>
    /// Returns the preferred identity claim from the first authenticated identity with claims or a name in
    /// <paramref name="user"/>, or <see langword="null"/> when it carries none.
    /// </summary>
    public static (string Type, string Value, string Issuer)? GetUserIdentityKey(ClaimsPrincipal user)
    {
        var identity = GetFirstAuthenticatedIdentity(user);
        return identity is null ? null : GetUserIdentityKey(identity);
    }

    private static ClaimsIdentity? GetFirstAuthenticatedIdentity(ClaimsPrincipal user)
    {
        foreach (var identity in user.Identities)
        {
            if (!identity.IsAuthenticated)
            {
                continue;
            }

            foreach (var _ in identity.Claims)
            {
                return identity;
            }

            if (!string.IsNullOrEmpty(identity.Name))
            {
                return identity;
            }
        }

        return null;
    }

    private static (string Type, string Value, string Issuer)? GetUserIdentityKey(ClaimsIdentity identity)
    {
        foreach (var claimType in _preferredClaimTypes)
        {
            var claim = identity.FindFirst(claim => string.Equals(claim.Type, claimType, StringComparison.Ordinal));
            if (claim is not null && !string.IsNullOrEmpty(claim.Value))
            {
                return (claim.Type, claim.Value, claim.Issuer);
            }
        }

        return null;
    }

    private static (string Type, string Value, string Issuer)? GetUserIdentityKeyAcrossAuthenticatedIdentities(ClaimsPrincipal user)
    {
        foreach (var identity in user.Identities)
        {
            if (!identity.IsAuthenticated)
            {
                continue;
            }

            if (GetUserIdentityKey(identity) is { } identityKey)
            {
                return identityKey;
            }
        }

        return null;
    }

    /// <summary>
    /// Gets the preferred identity key across all authenticated identities
    /// for authentication refresh logging.
    /// </summary>
    public static (string Type, string Value, string Issuer)? GetUserIdentityKeyForAuthenticationRefresh(ClaimsPrincipal user)
    {
        return GetUserIdentityKeyAcrossAuthenticatedIdentities(user);
    }

    /// <summary>
    /// Determines whether two captured identities refer to the same user. Two principals that both lack an
    /// identifiable authenticated identity are considered to match, because neither is bound to a user.
    /// </summary>
    public static bool Matches(UserIdentitySnapshot? current, UserIdentitySnapshot? incoming)
    {
        if (current is null || incoming is null)
        {
            return current is null && incoming is null;
        }

        // A principal carrying a preferred identity claim can never match one that doesn't.
        if (current._preferredClaim is not null || incoming._preferredClaim is not null)
        {
            return current._preferredClaim == incoming._preferredClaim;
        }

        if (current._authenticatedClaims is not null || incoming._authenticatedClaims is not null)
        {
            return current._authenticatedClaims is not null
                && incoming._authenticatedClaims is not null
                && current._authenticatedClaims.AsSpan().SequenceEqual(incoming._authenticatedClaims);
        }

        var comparer = IsHttpUri(incoming._name) ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        return comparer.Equals(current._name, incoming._name);
    }

    private static bool IsHttpUri(string? value)
    {
        return value is not null
            && (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
    }
}
