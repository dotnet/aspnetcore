// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Text.RegularExpressions;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Patterns for text that the app formats with its culture.
/// </summary>
/// <remarks>
/// The app's .NET code and the test can use different ICU data, whose formats differ in the kind of space, for example
/// the narrow no-break space before AM and PM in en-US times. <c>ToHaveTextAsync(string)</c> normalizes whitespace, but
/// <c>ToHaveValueAsync(string)</c> doesn't, so compare formatted values with these patterns.
/// </remarks>
public static class TextPatterns
{
    /// <summary>
    /// Matches exactly <paramref name="text"/>, with any kind of space where it has a space.
    /// </summary>
    public static Regex WithAnySpaces(string text) => new($"^{AnySpaces(text)}$");

    /// <summary>
    /// Matches <paramref name="dateTime"/> followed by any UTC offset, with any kind of space where it has a space.
    /// </summary>
    /// <remarks>
    /// A <see cref="DateTimeOffset"/> that the app creates from a local time, or parses without an offset, has the
    /// offset of the app's time zone, which can differ from the test's.
    /// </remarks>
    public static Regex WithAnyOffset(string dateTime) => new($@"^{AnySpaces(dateTime)}\s[+-]\d\d:\d\d$");

    private static string AnySpaces(string text) => string.Join(@"\s", Regex.Split(text, @"\s").Select(Regex.Escape));
}
