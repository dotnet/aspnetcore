// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Mvc.TagHelpers.Internal;
using Microsoft.Extensions.Primitives;

namespace Microsoft.AspNetCore.Mvc.TagHelpers.Cache;

/// <summary>
/// An instance of <see cref="CacheTagKey"/> represents the state of <see cref="CacheTagHelper"/>
/// or <see cref="DistributedCacheTagHelper"/> keys.
/// </summary>
public class CacheTagKey : IEquatable<CacheTagKey>
{
    private static readonly char[] AttributeSeparator = new[] { ',' };
    private static readonly Func<IRequestCookieCollection, string, StringValues> CookieAccessor = (c, key) => c[key];
    private static readonly Func<IHeaderDictionary, string, StringValues> HeaderAccessor = (c, key) => c[key].ToString();
    private static readonly Func<IQueryCollection, string, StringValues> QueryAccessor = (c, key) => c[key];
    private static readonly Func<RouteValueDictionary, string, StringValues> RouteValueAccessor = (c, key) =>
        Convert.ToString(c[key], CultureInfo.InvariantCulture);

    private const string CacheKeyVersion = "v2";
    private const string VaryByName = "VaryBy";
    private const string VaryByHeaderName = "VaryByHeader";
    private const string VaryByQueryName = "VaryByQuery";
    private const string VaryByRouteName = "VaryByRoute";
    private const string VaryByCookieName = "VaryByCookie";
    private const string VaryByUserName = "VaryByUser";
    private const string UserIdentifierName = "Identifier";
    private const string AnonymousUserName = "Anonymous";
    private const string AuthenticatedUserWithoutIdentifierName = "AuthenticatedWithoutIdentifier";
    private const string VaryByCulture = "VaryByCulture";

    private readonly string _prefix;
    private readonly string _varyBy;
    private readonly DateTimeOffset? _expiresOn;
    private readonly TimeSpan? _expiresAfter;
    private readonly TimeSpan? _expiresSliding;
    private readonly IList<KeyValuePair<string, StringValues>> _headers;
    private readonly IList<KeyValuePair<string, StringValues>> _queries;
    private readonly IList<KeyValuePair<string, StringValues>> _routeValues;
    private readonly IList<KeyValuePair<string, StringValues>> _cookies;
    private readonly bool _varyByUser;
    private readonly bool _varyByCulture;
    private readonly string _userIdentifierName;
    private readonly string _userIdentifier;
    private readonly CultureInfo _requestCulture;
    private readonly CultureInfo _requestUICulture;

    private string _generatedKey;
    private int? _hashcode;

    /// <summary>
    /// Creates an instance of <see cref="CacheTagKey"/> for a specific <see cref="CacheTagHelper"/>.
    /// </summary>
    /// <param name="tagHelper">The <see cref="CacheTagHelper"/>.</param>
    /// <param name="context">The <see cref="TagHelperContext"/>.</param>
    /// <returns>A new <see cref="CacheTagKey"/>.</returns>
    public CacheTagKey(CacheTagHelper tagHelper, TagHelperContext context)
        : this(tagHelper)
    {
        Key = context.UniqueId;
        _prefix = nameof(CacheTagHelper);
    }

    /// <summary>
    /// Creates an instance of <see cref="CacheTagKey"/> for a specific <see cref="DistributedCacheTagHelper"/>.
    /// </summary>
    /// <param name="tagHelper">The <see cref="DistributedCacheTagHelper"/>.</param>
    /// <returns>A new <see cref="CacheTagKey"/>.</returns>
    public CacheTagKey(DistributedCacheTagHelper tagHelper)
        : this((CacheTagHelperBase)tagHelper)
    {
        Key = tagHelper.Name;
        _prefix = nameof(DistributedCacheTagHelper);
    }

    private CacheTagKey(CacheTagHelperBase tagHelper)
    {
        var httpContext = tagHelper.ViewContext.HttpContext;
        var request = httpContext.Request;

        _expiresAfter = tagHelper.ExpiresAfter;
        _expiresOn = tagHelper.ExpiresOn;
        _expiresSliding = tagHelper.ExpiresSliding;
        _varyBy = tagHelper.VaryBy;
        _cookies = ExtractCollection(tagHelper.VaryByCookie, request.Cookies, CookieAccessor);
        _headers = ExtractCollection(tagHelper.VaryByHeader, request.Headers, HeaderAccessor);
        _queries = ExtractCollection(tagHelper.VaryByQuery, request.Query, QueryAccessor);
        _routeValues = ExtractCollection(
            tagHelper.VaryByRoute,
            tagHelper.ViewContext.RouteData.Values,
            RouteValueAccessor);
        _varyByUser = tagHelper.VaryByUser;
        _varyByCulture = tagHelper.VaryByCulture;

        if (_varyByUser)
        {
            Span<byte> userIdentifier = stackalloc byte[SecurityHelper.UserIdentifierSize];
            if (SecurityHelper.TryGetUserIdentifier(httpContext.User, userIdentifier))
            {
                _userIdentifierName = UserIdentifierName;
                _userIdentifier = Convert.ToBase64String(userIdentifier);
            }
            else
            {
                _userIdentifierName = SecurityHelper.IsAuthenticated(httpContext.User)
                    ? AuthenticatedUserWithoutIdentifierName
                    : AnonymousUserName;
            }
        }

        if (_varyByCulture)
        {
            _requestCulture = CultureInfo.CurrentCulture;
            _requestUICulture = CultureInfo.CurrentUICulture;
        }
    }

    // Internal for unit testing.
    internal string Key { get; }

    internal long GetEstimatedSize()
    {
        var characterCount = GetStringLength(_prefix) +
            GetStringLength(Key) +
            GetStringLength(_varyBy) +
            GetStringLength(_userIdentifierName) +
            GetStringLength(_userIdentifier) +
            GetStringLength(_requestCulture?.Name) +
            GetStringLength(_requestUICulture?.Name) +
            GetStringCollectionLength(_cookies) +
            GetStringCollectionLength(_headers) +
            GetStringCollectionLength(_queries) +
            GetStringCollectionLength(_routeValues);

        return characterCount * sizeof(char) +
            GetStringCollectionArraySize(_cookies) +
            GetStringCollectionArraySize(_headers) +
            GetStringCollectionArraySize(_queries) +
            GetStringCollectionArraySize(_routeValues);
    }

    /// <summary>
    /// Creates a <see cref="string"/> representation of the key.
    /// </summary>
    /// <returns>A <see cref="string"/> uniquely representing the key.</returns>
    public string GenerateKey()
    {
        // Caching as the key is immutable and it can be called multiple times during a request.
        if (_generatedKey != null)
        {
            return _generatedKey;
        }

        var builder = new CompositeIdentifierBuilder(stackalloc char[256]);
        try
        {
            WriteKey(ref builder);
            _generatedKey = builder.ToString();
        }
        finally
        {
            builder.Dispose();
        }

        return _generatedKey;
    }

    private void WriteKey(ref CompositeIdentifierBuilder builder)
    {
        builder.Add("Domain", _prefix);
        builder.Add("Version", CacheKeyVersion);
        builder.Add("Key", Key);
        builder.Add(VaryByName, _varyBy);

        AddStringCollection(ref builder, VaryByCookieName, _cookies);
        AddStringCollection(ref builder, VaryByHeaderName, _headers);
        AddStringCollection(ref builder, VaryByQueryName, _queries);
        AddStringCollection(ref builder, VaryByRouteName, _routeValues);

        if (_varyByUser)
        {
            builder.Add(VaryByUserName, _userIdentifierName);
            builder.Add(UserIdentifierName, _userIdentifier);
        }

        if (_varyByCulture)
        {
            builder.Add(VaryByCulture, _requestCulture.Name);
            builder.Add("CompareInfo", _requestCulture.CompareInfo.Name);
            builder.Add("UICulture", _requestUICulture.Name);
            builder.Add("UICompareInfo", _requestUICulture.CompareInfo.Name);
        }
    }

    /// <summary>
    /// Creates a hashed value of the key.
    /// </summary>
    /// <returns>A cryptographic hash of the key.</returns>
    public string GenerateHashedKey()
    {
        var key = GenerateKey();

        // The key is typically too long to be useful, so we use a cryptographic hash
        // as the actual key (better randomization and key distribution, so small vary
        // values will generate dramatically different keys).
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        CompositeIdentifierBuilder.GetSha256(key, digest);
        return string.Concat(CacheKeyVersion, ":", Convert.ToBase64String(digest));
    }

    /// <inheritdoc />
    public override bool Equals(object obj)
    {
        if (obj is CacheTagKey other)
        {
            return Equals(other);
        }

        return false;
    }

    /// <inheritdoc />
    public bool Equals(CacheTagKey other)
    {
        return string.Equals(other.Key, Key, StringComparison.Ordinal) &&
            other._expiresAfter == _expiresAfter &&
            other._expiresOn == _expiresOn &&
            other._expiresSliding == _expiresSliding &&
            string.Equals(other._varyBy, _varyBy, StringComparison.Ordinal) &&
            AreSame(_cookies, other._cookies) &&
            AreSame(_headers, other._headers) &&
            AreSame(_queries, other._queries) &&
            AreSame(_routeValues, other._routeValues) &&
            (_varyByUser == other._varyByUser &&
                (!_varyByUser ||
                    (string.Equals(other._userIdentifierName, _userIdentifierName, StringComparison.Ordinal) &&
                    string.Equals(other._userIdentifier, _userIdentifier, StringComparison.Ordinal)))) &&
            CultureEquals();

        bool CultureEquals()
        {
            if (_varyByCulture != other._varyByCulture)
            {
                return false;
            }

            if (!_varyByCulture)
            {
                // Neither has culture set.
                return true;
            }

            return _requestCulture.Equals(other._requestCulture) &&
                _requestUICulture.Equals(other._requestUICulture);
        }
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        // The hashcode is intentionally not using the computed
        // stringified key in order to prevent string allocations
        // in the common case where it's not explicitly required.

        // Caching as the key is immutable and it can be called
        // multiple times during a request.
        if (_hashcode.HasValue)
        {
            return _hashcode.Value;
        }

        var hashCode = new HashCode();

        hashCode.Add(Key, StringComparer.Ordinal);
        hashCode.Add(_expiresAfter);
        hashCode.Add(_expiresOn);
        hashCode.Add(_expiresSliding);
        hashCode.Add(_varyBy, StringComparer.Ordinal);
        hashCode.Add(_userIdentifierName, StringComparer.Ordinal);
        hashCode.Add(_userIdentifier, StringComparer.Ordinal);
        hashCode.Add(_requestCulture);
        hashCode.Add(_requestUICulture);

        CombineCollectionHashCode(ref hashCode, VaryByCookieName, _cookies);
        CombineCollectionHashCode(ref hashCode, VaryByHeaderName, _headers);
        CombineCollectionHashCode(ref hashCode, VaryByQueryName, _queries);
        CombineCollectionHashCode(ref hashCode, VaryByRouteName, _routeValues);

        _hashcode = hashCode.ToHashCode();

        return _hashcode.Value;
    }

    private static IList<KeyValuePair<string, StringValues>> ExtractCollection<TSourceCollection>(
        string keys,
        TSourceCollection collection,
        Func<TSourceCollection, string, StringValues> accessor)
    {
        if (string.IsNullOrEmpty(keys))
        {
            return null;
        }

        var tokenizer = new StringTokenizer(keys, AttributeSeparator);

        var result = new List<KeyValuePair<string, StringValues>>();

        foreach (var item in tokenizer)
        {
            var trimmedValue = item.Trim();

            if (trimmedValue.Length != 0)
            {
                var value = accessor(collection, trimmedValue.Value);
                result.Add(new KeyValuePair<string, StringValues>(trimmedValue.Value, Snapshot(value)));
            }
        }

        return result;
    }

    private static StringValues Snapshot(StringValues values)
    {
        if (values.Count < 2)
        {
            return values.Count == 0 ? string.Empty : values[0] ?? string.Empty;
        }

        var copy = new string[values.Count];
        for (var i = 0; i < copy.Length; i++)
        {
            copy[i] = values[i] ?? string.Empty;
        }

        return copy;
    }

    private static void AddStringCollection(
        ref CompositeIdentifierBuilder builder,
        string collectionName,
        IList<KeyValuePair<string, StringValues>> values)
    {
        if (values is null)
        {
            return;
        }

        builder.AddCount(collectionName, values.Count);
        for (var i = 0; i < values.Count; i++)
        {
            var item = values[i];
            builder.Add(item.Key, item.Value);
        }
    }

    private static long GetStringCollectionLength(IList<KeyValuePair<string, StringValues>> values)
    {
        if (values is null)
        {
            return 0;
        }

        long length = 0;
        for (var i = 0; i < values.Count; i++)
        {
            length += GetStringLength(values[i].Key);
            for (var j = 0; j < values[i].Value.Count; j++)
            {
                length += GetStringLength(values[i].Value[j]);
            }
        }

        return length;
    }

    private static long GetStringLength(string value)
        => value?.Length ?? 0;

    private static long GetStringCollectionArraySize(IList<KeyValuePair<string, StringValues>> values)
    {
        if (values is null)
        {
            return 0;
        }

        long size = 0;
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i].Value.Count > 1)
            {
                size += (long)values[i].Value.Count * IntPtr.Size;
            }
        }

        return size;
    }

    private static void CombineCollectionHashCode(
        ref HashCode hashCode,
        string collectionName,
        IList<KeyValuePair<string, StringValues>> values)
    {
        if (values != null)
        {
            hashCode.Add(collectionName, StringComparer.Ordinal);

            for (var i = 0; i < values.Count; i++)
            {
                var item = values[i];
                hashCode.Add(item.Key);
                hashCode.Add(item.Value.Count);
                for (var j = 0; j < item.Value.Count; j++)
                {
                    hashCode.Add(item.Value[j], StringComparer.Ordinal);
                }
            }
        }
    }

    private static bool AreSame(IList<KeyValuePair<string, StringValues>> values1, IList<KeyValuePair<string, StringValues>> values2)
    {
        if (values1 == values2)
        {
            return true;
        }

        if (values1 == null || values2 == null || values1.Count != values2.Count)
        {
            return false;
        }

        for (var i = 0; i < values1.Count; i++)
        {
            if (!string.Equals(values1[i].Key, values2[i].Key, StringComparison.Ordinal) ||
                !StringValues.Equals(values1[i].Value, values2[i].Value))
            {
                return false;
            }
        }

        return true;
    }
}
