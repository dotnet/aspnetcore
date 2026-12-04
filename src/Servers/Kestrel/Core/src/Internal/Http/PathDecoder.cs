// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.AspNetCore.Internal;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Infrastructure;

namespace Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http;

internal static class PathDecoder
{
    // Callers check for percent-encoding first; these are the paths DecodePath leaves unchanged.
    public static bool TryGetUnmodifiedPath(ReadOnlySpan<char> path, string rawTarget, int queryLength, [NotNullWhen(true)] out string? result)
    {
        if (path.Contains("/.", StringComparison.Ordinal))
        {
            result = null;
            return false;
        }

        if (queryLength == 0)
        {
            if (path.ContainsAnyExceptInRange((char)0, (char)byte.MaxValue))
            {
                result = null;
                return false;
            }

            result = rawTarget;
            return true;
        }

        if (!System.Text.Ascii.IsValid(path))
        {
            result = null;
            return false;
        }

        result = path.ToString();
        return true;
    }

    public static string DecodePath(Span<byte> path, bool pathEncoded, string rawTarget, int queryLength)
    {
        int pathLength;
        if (pathEncoded)
        {
            // URI was encoded, unescape and then parse as UTF-8
            pathLength = UrlDecoder.DecodeInPlace(path, isFormEncoding: false);

            // Removing dot segments must be done after unescaping. From RFC 3986:
            //
            // URI producing applications should percent-encode data octets that
            // correspond to characters in the reserved set unless these characters
            // are specifically allowed by the URI scheme to represent data in that
            // component.  If a reserved character is found in a URI component and
            // no delimiting role is known for that character, then it must be
            // interpreted as representing the data octet corresponding to that
            // character's encoding in US-ASCII.
            //
            // https://tools.ietf.org/html/rfc3986#section-2.2
            pathLength = PathNormalizer.RemoveDotSegments(path.Slice(0, pathLength));

            return Encoding.UTF8.GetString(path.Slice(0, pathLength));
        }

        pathLength = PathNormalizer.RemoveDotSegments(path);

        if (path.Length == pathLength && queryLength == 0)
        {
            // If no decoding was required, no dot segments were removed and
            // there is no query, the request path is the same as the raw target
            return rawTarget;
        }

        return path.Slice(0, pathLength).GetAsciiString();
    }
}
