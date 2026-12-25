// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Microsoft.AspNetCore.Internal;

internal static class SharedUrlHelper
{
    [return: NotNullIfNotNull("contentPath")]
    internal static string? Content(HttpContext httpContext, string? contentPath)
    {
        if (string.IsNullOrEmpty(contentPath))
        {
            return null;
        }
        else if (contentPath[0] == '~')
        {
            var segment = new PathString(contentPath.Substring(1));
            var applicationPath = httpContext.Request.PathBase;

            var path = applicationPath.Add(segment);
            Debug.Assert(path.HasValue);

            var value = path.Value;
            // Keep the result an absolute local path: "//host" and "/\host" are network-path references,
            // and browsers ignore ASCII tab and newline characters, so "/\t/host" is one as well.
            if (value.Length > 1 && value[0] == '/')
            {
                var i = 1;
                while (i < value.Length && (value[i] == '\t' || value[i] == '\n' || value[i] == '\r'))
                {
                    i++;
                }

                if (i < value.Length && (value[i] == '/' || value[i] == '\\'))
                {
                    var builder = new StringBuilder(value.Length + (2 * i));
                    builder.Append('/');
                    for (var j = 1; j <= i; j++)
                    {
                        builder.Append(value[j] switch
                        {
                            '\t' => "%09",
                            '\n' => "%0A",
                            '\r' => "%0D",
                            '/' => "%2F",
                            _ => "%5C",
                        });
                    }

                    builder.Append(value, i + 1, value.Length - i - 1);
                    return builder.ToString();
                }
            }

            return value;
        }

        return contentPath;
    }

    // SECURITY: This is the open-redirect guard used by MVC URL helpers, Results.LocalRedirect,
    // and CookieAuthenticationHandler. Changes to the accepted/rejected shapes (control characters,
    // "//", "/\", "~/", etc.) must be reviewed against all call sites and the existing test corpus.
    // Do not relax any check without security review.
    internal static bool IsLocalUrl([NotNullWhen(true)] string? url)
    {
        if (string.IsNullOrEmpty(url))
        {
            return false;
        }

        // Allows "/" or "/foo" but not "//" or "/\".
        if (url[0] == '/')
        {
            // url is exactly "/"
            if (url.Length == 1)
            {
                return true;
            }

            // url doesn't start with "//" or "/\"
            if (url[1] != '/' && url[1] != '\\')
            {
                return !HasControlCharacter(url.AsSpan(1));
            }

            return false;
        }

        // Allows "~/" or "~/foo" but not "~//" or "~/\".
        if (url[0] == '~' && url.Length > 1 && url[1] == '/')
        {
            // url is exactly "~/"
            if (url.Length == 2)
            {
                return true;
            }

            // url doesn't start with "~//" or "~/\"
            if (url[2] != '/' && url[2] != '\\')
            {
                return !HasControlCharacter(url.AsSpan(2));
            }

            return false;
        }

        return false;

        static bool HasControlCharacter(ReadOnlySpan<char> readOnlySpan)
        {
            // URLs may not contain ASCII control characters.
            for (var i = 0; i < readOnlySpan.Length; i++)
            {
                if (char.IsControl(readOnlySpan[i]))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
