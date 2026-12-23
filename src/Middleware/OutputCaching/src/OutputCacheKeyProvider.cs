// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Linq;
using Microsoft.Extensions.Internal;
using Microsoft.Extensions.ObjectPool;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Microsoft.AspNetCore.OutputCaching;

internal sealed class OutputCacheKeyProvider : IOutputCacheKeyProvider
{
    private readonly OutputCacheOptions _options;

    internal OutputCacheKeyProvider(ObjectPoolProvider poolProvider, IOptions<OutputCacheOptions> options)
    {
        ArgumentNullException.ThrowIfNull(poolProvider);
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
    }

    public string CreateStorageKey(OutputCacheContext context)
    {
        var builder = new CompositeIdentifierBuilder(stackalloc char[256]);
        try
        {
            var request = context.HttpContext.Request;
            var rules = context.CacheVaryByRules;
            var prefix = rules.CacheKeyPrefix;
            var pathBase = request.PathBase.Value;
            var path = request.Path.Value;

            // Entries: OutputCache (format version), k (key prefix), m (method), s (scheme), h (host), b (path base),
            // p (path), then the non-empty H (headers), Q (query), R (route values) and V (custom values) sections.
            builder.Add("OutputCache", "2");
            builder.Add("k", string.IsNullOrEmpty(prefix) ? null : prefix);
            builder.AddUpperInvariant("m", request.Method);
            builder.AddUpperInvariant("s", request.Scheme);
            if (rules.VaryByHost)
            {
                builder.AddUpperInvariant("h", request.Host.Value);
            }
            else
            {
                builder.Add("h", (string?)null);
            }

            if (_options.UseCaseSensitivePaths)
            {
                builder.Add("b", pathBase ?? "");
                builder.Add("p", path ?? "");
            }
            else
            {
                builder.AddUpperInvariant("b", pathBase);
                builder.AddUpperInvariant("p", path);
            }

            var headers = rules.HeaderNames;
            if (headers.Count > 0)
            {
                builder.AddCount("H", headers.Count);
                foreach (var header in headers)
                {
                    var name = header ?? string.Empty;
                    builder.Add(name, request.Headers[name]);
                }
            }

            var queryKeys = rules.QueryKeys;
            if (ContainsWildcard(queryKeys) && request.Query.Count > 0)
            {
                var query = request.Query.ToArray();
                Array.Sort(query, static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Key, b.Key));
                builder.AddCount("Q", query.Length);
                foreach (var pair in query)
                {
                    builder.AddWithUpperInvariantName(pair.Key, pair.Value);
                }
            }
            else if (queryKeys.Count > 0)
            {
                builder.AddCount("Q", queryKeys.Count);
                foreach (var queryKey in queryKeys)
                {
                    var name = queryKey ?? string.Empty;
                    builder.Add(name, request.Query[name]);
                }
            }

            var routeNames = rules.RouteValueNames;
            if (routeNames.Count > 0)
            {
                builder.AddCount("R", routeNames.Count);
                foreach (var routeName in routeNames)
                {
                    var name = routeName ?? string.Empty;
                    builder.Add(name, Convert.ToString(request.RouteValues[name], CultureInfo.InvariantCulture) ?? string.Empty);
                }
            }

            var keys = GetOrderDictionaryKeys(rules.HasVaryByValues ? rules.VaryByValues : null);
            if (keys.Length > 0)
            {
                builder.AddCount("V", keys.Length);
                foreach (var key in keys)
                {
                    builder.Add(key, rules.VaryByValues[key] ?? string.Empty);
                }
            }

            return builder.ToString();
        }
        finally
        {
            builder.Dispose();
        }
    }

    private static bool ContainsWildcard(StringValues queryKeys)
    {
        foreach (var queryKey in queryKeys)
        {
            if (string.Equals(queryKey, "*", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    internal static string[] GetOrderDictionaryKeys(IDictionary<string, string>? dictionary)
    {
        if (dictionary == null || dictionary.Count == 0)
        {
            return Array.Empty<string>();
        }

        var newArray = dictionary.Keys.ToArray();

        Array.Sort(newArray, StringComparer.OrdinalIgnoreCase);

        return newArray;
    }
}
