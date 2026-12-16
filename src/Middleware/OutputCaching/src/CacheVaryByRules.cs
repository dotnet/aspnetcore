// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using Microsoft.Extensions.Primitives;

namespace Microsoft.AspNetCore.OutputCaching;

/// <summary>
/// Represents vary-by rules.
/// </summary>
public sealed class CacheVaryByRules
{
    private Dictionary<string, string>? _varyByValues;

    internal bool HasVaryByValues => _varyByValues != null && _varyByValues.Any();

    /// <summary>
    /// Gets a dictionary of key-pair values to vary by.
    /// </summary>
    public IDictionary<string, string> VaryByValues => _varyByValues ??= new Dictionary<string, string>();

    /// <summary>
    /// Gets or sets the list of route value names to vary by.
    /// </summary>
    public StringValues RouteValueNames { get; set; }

    /// <summary>
    /// Gets or sets the list of header names to vary by.
    /// </summary>
    public StringValues HeaderNames { get; set; }

    /// <summary>
    /// Gets or sets the list of query string keys to vary by.
    /// </summary>
    /// <remarks>
    /// <c>"*"</c> varies by all query string keys. A list that contains <c>"*"</c> is stored as <c>"*"</c>.
    /// An empty list doesn't vary by the query string.
    /// </remarks>
    public StringValues QueryKeys
    {
        get;
        set => field = ContainsWildcard(value) ? "*" : value;
    }

    private static bool ContainsWildcard(StringValues keys)
    {
        foreach (var key in keys)
        {
            if (key is "*")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Gets or sets a prefix to vary by.
    /// </summary>
    public string? CacheKeyPrefix { get; set; }

    /// <summary>
    /// Gets or sets whether to vary by the HOST header value or not.
    /// </summary>
    /// <remarks>Default is <c>true</c></remarks>
    public bool VaryByHost { get; set; } = true;
}
