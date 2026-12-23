// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text;
using Microsoft.AspNetCore.Http;

namespace Microsoft.AspNetCore.Rewrite;

internal static class UrlNormalizer
{
    // Escapes literal '%' so that captures preserving complete escape tokens round-trip through a single
    // PathString.FromUriComponent decode. Server variables and substitutions that split or transform escape
    // tokens are not covered.
    // A '%' starting "%2F" is left alone: servers keep encoded slashes encoded in the path and
    // PathString.FromUriComponent never decodes %2F, so it already round-trips and rules (or query strings
    // built from captures) that rely on the existing "%2F" keep working.
    public static string EscapePath(PathString path)
    {
        var value = path.Value;
        if (value is null)
        {
            return path.ToUriComponent();
        }

        StringBuilder? builder = null;
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '%' && !IsEncodedSlash(value, i))
            {
                builder ??= new StringBuilder(value.Length + 8).Append(value, 0, i);
                builder.Append("%25");
            }
            else
            {
                builder?.Append(value[i]);
            }
        }

        return builder is null ? path.ToUriComponent() : new PathString(builder.ToString()).ToUriComponent();
    }

    private static bool IsEncodedSlash(string value, int index) =>
        index + 2 < value.Length && value[index + 1] == '2' && (value[index + 2] == 'F' || value[index + 2] == 'f');

    // Reverses the extra escaping applied by EscapePath ("%25XX" back to "%XX") for consumers that compare text
    // instead of assigning it to the path, such as rewrite map lookups.
    public static string UnescapePath(string value)
    {
        StringBuilder? builder = null;
        var start = 0;
        for (var i = 0; i + 4 < value.Length; i++)
        {
            if (value[i] == '%' && value[i + 1] == '2' && value[i + 2] == '5' && Uri.IsHexDigit(value[i + 3]) && Uri.IsHexDigit(value[i + 4]))
            {
                builder ??= new StringBuilder(value.Length);
                builder.Append(value, start, i + 1 - start);
                start = i + 3;
                i += 2;
            }
        }

        return builder is null ? value : builder.Append(value, start, value.Length - start).ToString();
    }

    // Collapses a leading run of '/' and '\' to a single '/' so a redirect/rewrite target cannot resolve as a
    // scheme-relative authority. Mirrors the rejection predicate in SharedUrlHelper.IsLocalUrl.
    public static string CollapseLeadingSlashes(string url)
    {
        if (string.IsNullOrEmpty(url))
        {
            return url;
        }

        if ((url[0] != '/' && url[0] != '\\') ||
            (url[0] == '/' && (url.Length == 1 || (url[1] != '/' && url[1] != '\\'))))
        {
            return url;
        }

        var firstNonSlash = url.AsSpan().IndexOfAnyExcept('/', '\\');

        if (firstNonSlash < 0)
        {
            return "/";
        }

        return string.Concat("/", url.AsSpan(firstNonSlash));
    }
}
