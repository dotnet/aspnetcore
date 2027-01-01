// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using Microsoft.Extensions.Internal;
using Microsoft.Extensions.ObjectPool;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Microsoft.AspNetCore.ResponseCaching;

internal sealed class ResponseCachingKeyProvider : IResponseCachingKeyProvider
{
    private readonly ResponseCachingOptions _options;

    internal ResponseCachingKeyProvider(ObjectPoolProvider poolProvider, IOptions<ResponseCachingOptions> options)
    {
        ArgumentNullException.ThrowIfNull(poolProvider);
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
    }

    public IEnumerable<string> CreateLookupVaryByKeys(ResponseCachingContext context)
    {
        return new string[] { CreateStorageVaryByKey(context) };
    }

    public string CreateBaseKey(ResponseCachingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var request = context.HttpContext.Request;
        var pathBase = request.PathBase.Value;
        var path = request.Path.Value;

        var builder = new CompositeIdentifierBuilder(stackalloc char[256]);
        try
        {
            // Entries: ResponseCache (format version), m (method), s (scheme), h (host), b (path base), p (path).
            builder.Add("ResponseCache", "2");
            builder.AddUpperInvariant("m", request.Method);
            builder.AddUpperInvariant("s", request.Scheme);
            builder.AddUpperInvariant("h", request.Host.Value);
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

            return builder.ToString();
        }
        finally
        {
            builder.Dispose();
        }
    }

    public string CreateStorageVaryByKey(ResponseCachingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var varyByRules = context.CachedVaryByRules;
        if (varyByRules == null)
        {
            throw new InvalidOperationException($"{nameof(CachedVaryByRules)} must not be null on the {nameof(ResponseCachingContext)}");
        }

        if (StringValues.IsNullOrEmpty(varyByRules.Headers) && StringValues.IsNullOrEmpty(varyByRules.QueryKeys))
        {
            return varyByRules.VaryByKeyPrefix;
        }

        var request = context.HttpContext.Request;
        var builder = new CompositeIdentifierBuilder(stackalloc char[256]);
        try
        {
            // Entries: x (vary-by rules prefix), then the non-empty H (headers) and Q (query) sections.
            // The first entry name keeps vary keys distinct from base keys.
            builder.Add("x", varyByRules.VaryByKeyPrefix);
            var headers = varyByRules.Headers;
            if (headers.Count > 0)
            {
                builder.AddCount("H", headers.Count);
                foreach (var header in headers)
                {
                    var name = header ?? string.Empty;
                    builder.Add(name, request.Headers[name]);
                }
            }

            var queryKeys = varyByRules.QueryKeys;
            if (queryKeys.Count == 1 && string.Equals(queryKeys[0], "*", StringComparison.Ordinal))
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

            return builder.ToString();
        }
        finally
        {
            builder.Dispose();
        }
    }
}
