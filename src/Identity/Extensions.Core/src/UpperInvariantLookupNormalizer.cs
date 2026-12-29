// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Microsoft.AspNetCore.Identity;

/// <summary>
/// Implements <see cref="ILookupNormalizer"/> by converting keys to their upper cased invariant culture representation.
/// </summary>
public sealed class UpperInvariantLookupNormalizer : ILookupNormalizer
{
    private static readonly bool s_allowArbitraryLength = AppContext.TryGetSwitch("Microsoft.AspNetCore.Identity.InsecureAllowArbitraryLengthNormalization", out var allowArbitrary) &&
        allowArbitrary;

    /// <summary>
    /// Returns a normalized representation of the specified <paramref name="name"/>.
    /// </summary>
    /// <param name="name">The key to normalize.</param>
    /// <returns>A normalized representation of the specified <paramref name="name"/>.</returns>
    [return: NotNullIfNotNull("name")]
    public string? NormalizeName(string? name)
    {
        if (name == null)
        {
            return null;
        }

        // ASCII strings are already normalized. Avoid IsNormalized here because it can be expensive.
        if (!s_allowArbitraryLength && name.Length > 256 &&
#if NET10_0_OR_GREATER
            !Ascii.IsValid(name)
#else
            !IsAscii(name)
#endif
            )
        {
            throw new InvalidOperationException("The name is too long to normalize. Consider enabling the Microsoft.AspNetCore.Identity.InsecureAllowArbitraryLengthNormalization switch to allow normalization of arbitrary length strings, or write your own ILookupNormalizer implementation.");
        }

        return name.Normalize().ToUpperInvariant();
    }

    /// <summary>
    /// Returns a normalized representation of the specified <paramref name="email"/>.
    /// </summary>
    /// <param name="email">The email to normalize.</param>
    /// <returns>A normalized representation of the specified <paramref name="email"/>.</returns>
    [return: NotNullIfNotNull("email")]
    public string? NormalizeEmail(string? email) => NormalizeName(email);

#if !NET10_0_OR_GREATER
    private static bool IsAscii(string value)
    {
        foreach (var c in value)
        {
            if ((uint)c <= '\x007f')
            {
                continue;
            }

            return false;
        }

        return true;
    }
#endif
}
