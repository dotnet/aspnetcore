// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

using System;
using System.Threading;

namespace Microsoft.AspNetCore.Identity
{
    /// <summary>
    /// Implements <see cref="ILookupNormalizer"/> by converting keys to their upper cased invariant culture representation.
    /// </summary>
    public class UpperInvariantLookupNormalizer : ILookupNormalizer
    {
        private static readonly bool s_allowArbitraryLength = GetAllowArbitraryLength();

        // Overrides the cached AppContext switch for isolated tests.
        internal static readonly AsyncLocal<bool?> AllowArbitraryLengthForTesting = new AsyncLocal<bool?>();

        /// <summary>
        /// Returns a normalized representation of the specified <paramref name="key"/>
        /// by converting keys to their upper cased invariant culture representation.
        /// </summary>
        /// <param name="key">The key to normalize.</param>
        /// <returns>A normalized representation of the specified <paramref name="key"/>.</returns>
        public virtual string Normalize(string key)
        {
            if (key == null)
            {
                return null;
            }

            // We want to avoid the expensive work of normalization if all the following applies:
            // - user didn't opt-in to allow arbitrary length normalization
            // - the input string is longer than 256 characters.
            // - the input string is not ASCII (ASCII strings are already normalized).
            // Note that we intentionally do IsAscii check instead of IsNormalized because IsNormalized is expensive.
            // Ascii covers the common case and achieves the goal needed.
            // That check is intended to prevent the exception when we are sure that Normalize isn't going to do expensive work.
            if (!(AllowArbitraryLengthForTesting.Value ?? s_allowArbitraryLength) && key.Length > 256 &&
                !IsAscii(key))
            {
                throw new InvalidOperationException("The key is too long to normalize. Consider enabling the Microsoft.AspNetCore.Identity.InsecureAllowArbitraryLengthNormalization switch to allow normalization of arbitrary length strings, or write your own ILookupNormalizer implementation.");
            }

            // Input string requires normalization, and is either short enough or the user has opted into allowing arbitrary length normalization.
            // In this case, we normalize and return the string.
            return key.Normalize().ToUpperInvariant();
        }

        private static bool GetAllowArbitraryLength()
        {
            return AppContext.TryGetSwitch("Microsoft.AspNetCore.Identity.InsecureAllowArbitraryLengthNormalization", out var allowArbitrary) &&
                allowArbitrary;
        }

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
    }
}
