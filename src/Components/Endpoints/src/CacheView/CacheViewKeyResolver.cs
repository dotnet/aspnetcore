// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Internal;

namespace Microsoft.AspNetCore.Components.Endpoints;

internal static class CacheViewKeyResolver
{
    internal static string ComputeKey(CacheView cacheView, HttpContext httpContext)
    {
        var builder = new CompositeIdentifierBuilder(stackalloc char[256]);
        try
        {
            builder.Add("Domain", "CacheView");
            builder.Add("Version", "2");
            builder.Add("TreePosition", cacheView.TreePositionKey ?? "");
            builder.Add("CacheKey", cacheView.CacheKey);
            builder.Add("VaryBy", cacheView.VaryBy);

            var request = httpContext.Request;
            if (!string.IsNullOrEmpty(cacheView.VaryByQuery))
            {
                var wildcard = cacheView.VaryByQuery.Trim() is "*";
                var names = wildcard ? new List<string>(request.Query.Keys) : CollectSortedNames(cacheView.VaryByQuery);
                if (wildcard)
                {
                    names.Sort(StringComparer.Ordinal);
                }

                builder.AddCount(wildcard ? "VaryByAllQuery" : "VaryByQuery", names.Count);
                foreach (var name in names)
                {
                    builder.Add(name, request.Query[name]);
                }
            }

            if (!string.IsNullOrEmpty(cacheView.VaryByRoute))
            {
                var names = CollectSortedNames(cacheView.VaryByRoute);
                builder.AddCount("VaryByRoute", names.Count);
                foreach (var name in names)
                {
                    builder.Add(name, request.RouteValues[name]?.ToString());
                }
            }

            if (!string.IsNullOrEmpty(cacheView.VaryByHeader))
            {
                var names = CollectSortedNames(cacheView.VaryByHeader);
                builder.AddCount("VaryByHeader", names.Count);
                foreach (var name in names)
                {
                    builder.Add(name, request.Headers[name]);
                }
            }

            if (!string.IsNullOrEmpty(cacheView.VaryByCookie))
            {
                var names = CollectSortedNames(cacheView.VaryByCookie);
                builder.AddCount("VaryByCookie", names.Count);
                foreach (var name in names)
                {
                    builder.Add(name, request.Cookies[name]);
                }
            }

            if (cacheView.VaryByUser)
            {
                AppendUserIdentity(ref builder, httpContext.User);
            }

            if (cacheView.VaryByCulture)
            {
                builder.Add("Culture", CultureInfo.CurrentCulture.Name);
                builder.Add("UICulture", CultureInfo.CurrentUICulture.Name);
            }

            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            builder.GetSha256(digest);
            return Convert.ToBase64String(digest);
        }
        finally
        {
            builder.Dispose();
        }
    }

    private static List<string> CollectSortedNames(string separatedValues)
    {
        var names = new List<string>();
        foreach (var segment in separatedValues.AsSpan().Split(','))
        {
            var name = separatedValues.AsSpan()[segment].Trim();
            if (!name.IsEmpty)
            {
                names.Add(name.ToString());
            }
        }

        names.Sort(StringComparer.Ordinal);
        return names;
    }

    private static void AppendUserIdentity(ref CompositeIdentifierBuilder builder, ClaimsPrincipal user)
    {
        Span<byte> userIdentifier = stackalloc byte[SecurityHelper.UserIdentifierSize];
        if (SecurityHelper.TryGetUserIdentifier(user, userIdentifier))
        {
            builder.Add("VaryByUser", userIdentifier);
        }
        else
        {
            builder.Add("VaryByUser", SecurityHelper.IsAuthenticated(user) ? "AuthenticatedWithoutIdentifier" : "Anonymous");
        }
    }
}
