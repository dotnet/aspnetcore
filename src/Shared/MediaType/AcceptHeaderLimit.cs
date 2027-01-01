// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Extensions.Primitives;

namespace Microsoft.AspNetCore.Http.Headers;

internal static class AcceptHeaderLimit
{
    // Bounds the work done for each request; entries beyond this limit are ignored.
    // Legitimate clients send far fewer Accept entries.
    public const int MaxEntries = 256;

    // Returns the values cut after MaxEntries comma-separated entries.
    public static StringValues Truncate(StringValues values)
    {
        var remaining = MaxEntries;
        for (var i = 0; i < values.Count; i++)
        {
            if (remaining == 0)
            {
                return values.ToArray()[..i];
            }

            var value = values[i] ?? string.Empty;
            var index = value.IndexOf(',');
            while (index != -1 && --remaining > 0)
            {
                index = value.IndexOf(',', index + 1);
            }

            if (index != -1)
            {
                var kept = values.ToArray()[..(i + 1)];
                kept[i] = value.Substring(0, index);
                return kept;
            }

            remaining--;
        }

        return values;
    }
}
