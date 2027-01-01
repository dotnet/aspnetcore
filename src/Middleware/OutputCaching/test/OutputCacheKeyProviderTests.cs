// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Microsoft.AspNetCore.OutputCaching.Tests;

public class OutputCacheKeyProviderTests
{
    private const char KeyDelimiter = '\x1e';

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_IncludesOnlyNormalizedMethodSchemeHostPortAndPath()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Method = "head";
        context.HttpContext.Request.Path = "/path/subpath";
        context.HttpContext.Request.Scheme = "https";
        context.HttpContext.Request.Host = new HostString("example.com", 80);
        context.HttpContext.Request.PathBase = "/pathBase";
        context.HttpContext.Request.QueryString = new QueryString("?query.Key=a&query.Value=b");

        var key = cacheKeyProvider.CreateStorageKey(context);

        var request = context.HttpContext.Request;
        request.Method = "HEAD";
        request.Scheme = "HTTPS";
        request.Host = new HostString("EXAMPLE.COM", 80);
        request.PathBase = "/PATHBASE";
        request.Path = "/PATH/SUBPATH";
        request.QueryString = QueryString.Empty;
        Assert.Equal(key, cacheKeyProvider.CreateStorageKey(context));

        request.Method = "GET";
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
        request.Method = "HEAD";
        request.Scheme = "HTTP";
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
        request.Scheme = "HTTPS";
        request.Host = new HostString("other.example", 80);
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
        request.Host = new HostString("EXAMPLE.COM", 81);
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_IgnoresHost()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.CacheVaryByRules.VaryByHost = false;

        context.HttpContext.Request.Method = "head";
        context.HttpContext.Request.Path = "/path/subpath";
        context.HttpContext.Request.Scheme = "https";
        context.HttpContext.Request.Host = new HostString("example.com", 80);
        context.HttpContext.Request.PathBase = "/pathBase";
        context.HttpContext.Request.QueryString = new QueryString("?query.Key=a&query.Value=b");

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.HttpContext.Request.Host = new HostString("other.example", 81);
        Assert.Equal(key, cacheKeyProvider.CreateStorageKey(context));

        context.CacheVaryByRules.VaryByHost = true;
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_CaseInsensitivePath_NormalizesPath()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider(new OutputCacheOptions()
        {
            UseCaseSensitivePaths = false
        });
        var context = TestUtils.CreateTestContext();

        context.HttpContext.Request.Method = HttpMethods.Get;
        context.HttpContext.Request.Path = "/Path";

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.HttpContext.Request.Path = "/PATH";
        Assert.Equal(key, cacheKeyProvider.CreateStorageKey(context));
        context.HttpContext.Request.Path = "/other";
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_CaseSensitivePath_PreservesPathCase()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider(new OutputCacheOptions()
        {
            UseCaseSensitivePaths = true
        });
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Method = HttpMethods.Get;
        context.HttpContext.Request.Path = "/Path";

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.HttpContext.Request.Path = "/PATH";
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OutputCachingKeyProvider_CreateStorageKey_PathBaseAndPathBoundaryIsInjective(bool useCaseSensitivePaths)
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider(new OutputCacheOptions()
        {
            UseCaseSensitivePaths = useCaseSensitivePaths
        });

        // Distinct (PathBase, Path) pairs whose concatenations are equal must not collide.
        var contextA = TestUtils.CreateTestContext();
        contextA.HttpContext.Request.Method = HttpMethods.Get;
        contextA.HttpContext.Request.PathBase = "/a";
        contextA.HttpContext.Request.Path = "/b";

        var contextB = TestUtils.CreateTestContext();
        contextB.HttpContext.Request.Method = HttpMethods.Get;
        contextB.HttpContext.Request.PathBase = "/a/b";
        contextB.HttpContext.Request.Path = PathString.Empty;

        Assert.NotEqual(cacheKeyProvider.CreateStorageKey(contextA), cacheKeyProvider.CreateStorageKey(contextB));

        var contextC = TestUtils.CreateTestContext();
        contextC.HttpContext.Request.Method = HttpMethods.Get;
        contextC.HttpContext.Request.PathBase = PathString.Empty;
        contextC.HttpContext.Request.Path = "/a/b";

        Assert.NotEqual(cacheKeyProvider.CreateStorageKey(contextC), cacheKeyProvider.CreateStorageKey(contextB));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_VaryByRulesIsotNull()
    {
        var context = TestUtils.CreateTestContext();

        Assert.NotNull(context.CacheVaryByRules);
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_IncludesKeyPrefix_IfOtherVaryByRulesAreEmpty()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.CacheVaryByRules.CacheKeyPrefix = Guid.NewGuid().ToString("n");

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.CacheVaryByRules.CacheKeyPrefix = null;
        var unprefixedKey = cacheKeyProvider.CreateStorageKey(context);
        Assert.NotEqual(key, unprefixedKey);
        context.CacheVaryByRules.CacheKeyPrefix = string.Empty;
        Assert.Equal(unprefixedKey, cacheKeyProvider.CreateStorageKey(context));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_IncludesListedRouteValuesOnly()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.RouteValues["RouteA"] = "ValueA";
        context.HttpContext.Request.RouteValues["RouteB"] = "ValueB";
        context.CacheVaryByRules.RouteValueNames = new string[] { "RouteA", "RouteC" };

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.HttpContext.Request.RouteValues["RouteB"] = "Changed";
        Assert.Equal(key, cacheKeyProvider.CreateStorageKey(context));
        context.HttpContext.Request.RouteValues["RouteA"] = "Changed";
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_SerializeRouteValueToStringInvariantCulture()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.RouteValues["RouteA"] = 123.456;
        context.CacheVaryByRules.RouteValueNames = new string[] { "RouteA", "RouteC" };

        var culture = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var key = cacheKeyProvider.CreateStorageKey(context);
            context.HttpContext.Request.RouteValues["RouteA"] = "123.456";
            Assert.Equal(key, cacheKeyProvider.CreateStorageKey(context));
            context.HttpContext.Request.RouteValues["RouteA"] = "123,456";
            Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = culture;
        }
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_ValuesAreSorted()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.CacheVaryByRules.VaryByValues["b"] = "ValueB";
        context.CacheVaryByRules.VaryByValues["a"] = "ValueA";

        var key = cacheKeyProvider.CreateStorageKey(context);
        var otherContext = TestUtils.CreateTestContext();
        otherContext.CacheVaryByRules.VaryByValues["a"] = "ValueA";
        otherContext.CacheVaryByRules.VaryByValues["b"] = "ValueB";
        Assert.Equal(key, cacheKeyProvider.CreateStorageKey(otherContext));
        otherContext.CacheVaryByRules.VaryByValues["a"] = "Changed";
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(otherContext));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_PreservesUnpairedSurrogatesInUtf8Stores()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var firstContext = TestUtils.CreateTestContext();
        firstContext.CacheVaryByRules.VaryByValues["value"] = "\ud800";
        var secondContext = TestUtils.CreateTestContext();
        secondContext.CacheVaryByRules.VaryByValues["value"] = "\ufffd";

        var firstKey = cacheKeyProvider.CreateStorageKey(firstContext);
        var secondKey = cacheKeyProvider.CreateStorageKey(secondContext);

        Assert.DoesNotContain('\ud800', firstKey);
        Assert.NotEqual(
            Convert.ToHexString(Encoding.UTF8.GetBytes(firstKey)),
            Convert.ToHexString(Encoding.UTF8.GetBytes(secondKey)));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_IncludesListedHeadersOnly()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Headers["HeaderA"] = "ValueA";
        context.HttpContext.Request.Headers["HeaderB"] = "ValueB";
        context.CacheVaryByRules.HeaderNames = new string[] { "HeaderA", "HeaderC" };

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.HttpContext.Request.Headers["HeaderB"] = "Changed";
        Assert.Equal(key, cacheKeyProvider.CreateStorageKey(context));
        context.HttpContext.Request.Headers["HeaderA"] = "Changed";
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_UsesListedHeaderKey_AsKey()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Headers["HeaderA"] = "ValueA";
        context.CacheVaryByRules.HeaderNames = new string[] { "HEADERA" };

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.HttpContext.Request.Headers.Remove("HeaderA");
        context.HttpContext.Request.Headers["HEADERA"] = "ValueA";
        Assert.Equal(key, cacheKeyProvider.CreateStorageKey(context));
        context.CacheVaryByRules.HeaderNames = new string[] { "HeaderA" };
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_HeaderValuesPreserveOriginalOrder()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Headers["HeaderA"] = "ValueB";
        context.HttpContext.Request.Headers.Append("HeaderA", "ValueA");
        context.CacheVaryByRules.HeaderNames = new string[] { "HeaderA", "HeaderC" };

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.HttpContext.Request.Headers["HeaderA"] = new[] { "ValueA", "ValueB" };
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_EmptyHeaderValueDoesNotCollideWithAbsentHeader()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var absentContext = TestUtils.CreateTestContext();
        absentContext.CacheVaryByRules.HeaderNames = new string[] { "HeaderA" };
        var emptyContext = TestUtils.CreateTestContext();
        emptyContext.HttpContext.Request.Headers["HeaderA"] = string.Empty;
        emptyContext.CacheVaryByRules.HeaderNames = new string[] { "HeaderA" };

        Assert.NotEqual(cacheKeyProvider.CreateStorageKey(absentContext), cacheKeyProvider.CreateStorageKey(emptyContext));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_EncodesEmptyHeaderValueInSequence()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Headers["HeaderA"] = string.Empty;
        context.HttpContext.Request.Headers.Append("HeaderA", "ValueA");
        context.CacheVaryByRules.HeaderNames = new string[] { "HeaderA" };

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.HttpContext.Request.Headers["HeaderA"] = "ValueA";
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_IncludesListedQueryKeysOnly()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA&QueryB=ValueB");
        context.CacheVaryByRules.CacheKeyPrefix = Guid.NewGuid().ToString("n");
        context.CacheVaryByRules.QueryKeys = new string[] { "QueryA", "QueryC" };

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA&QueryB=Changed");
        Assert.Equal(key, cacheKeyProvider.CreateStorageKey(context));
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=Changed&QueryB=Changed");
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_ExplicitQueryLookupIgnoresRequestKeyCasing()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString("?queryA=ValueA&queryB=ValueB");
        context.CacheVaryByRules.CacheKeyPrefix = Guid.NewGuid().ToString("n");
        context.CacheVaryByRules.QueryKeys = new string[] { "QueryA", "QueryC" };

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.HttpContext.Request.QueryString = new QueryString("?QUERYA=ValueA&QueryB=ValueB");
        Assert.Equal(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_UseListedQueryKeys_AsKey()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString("?queryA=ValueA");
        context.CacheVaryByRules.CacheKeyPrefix = Guid.NewGuid().ToString("n");
        context.CacheVaryByRules.QueryKeys = new string[] { "QUERYA" };

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.CacheVaryByRules.QueryKeys = new string[] { "QueryA" };
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Theory]
    [InlineData("*")]
    [InlineData("QueryA,*")]
    [InlineData("*,QueryA")]
    public void OutputCachingKeyProvider_CreateStorageKey_IncludesAllQueryKeysGivenAsterisk(string queryKeys)
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA&QueryB=ValueB");
        context.CacheVaryByRules.CacheKeyPrefix = Guid.NewGuid().ToString("n");
        context.CacheVaryByRules.QueryKeys = queryKeys.Split(',');

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.HttpContext.Request.QueryString = new QueryString("?queryb=ValueB&querya=ValueA");
        Assert.Equal(key, cacheKeyProvider.CreateStorageKey(context));
        context.HttpContext.Request.QueryString = new QueryString("?queryb=Changed&querya=ValueA");
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
        context.HttpContext.Request.QueryString = new QueryString("?queryb=ValueB&querya=Changed");
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_QueryKeysValuesNotConsolidated()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA&QueryA=ValueB");
        context.CacheVaryByRules.CacheKeyPrefix = Guid.NewGuid().ToString("n");
        context.CacheVaryByRules.QueryKeys = new string[] { "*" };

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA");
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueB");
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_QueryKeysValuesPreserveOriginalOrder()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueB&QueryA=ValueA");
        context.CacheVaryByRules.CacheKeyPrefix = Guid.NewGuid().ToString("n");
        context.CacheVaryByRules.QueryKeys = new string[] { "*" };

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA&QueryA=ValueB");
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_EmptyQueryValueDoesNotCollideWithAbsentQuery()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var absentContext = TestUtils.CreateTestContext();
        absentContext.CacheVaryByRules.QueryKeys = new string[] { "QueryA" };
        var emptyContext = TestUtils.CreateTestContext();
        emptyContext.HttpContext.Request.QueryString = new QueryString("?QueryA=");
        emptyContext.CacheVaryByRules.QueryKeys = new string[] { "QueryA" };

        Assert.NotEqual(cacheKeyProvider.CreateStorageKey(absentContext), cacheKeyProvider.CreateStorageKey(emptyContext));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_EncodesEmptyExplicitQueryValueInSequence()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=&QueryA=ValueA");
        context.CacheVaryByRules.QueryKeys = new string[] { "QueryA" };

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA");
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Theory]
    [InlineData("?QueryA=", "")]
    [InlineData("?QueryA=&QueryA=ValueA", "?QueryA=ValueA")]
    public void OutputCachingKeyProvider_CreateStorageKey_EncodesEmptyWildcardQueryValues(string queryString, string withoutEmptyValue)
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString(queryString);
        context.CacheVaryByRules.QueryKeys = new string[] { "*" };

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.HttpContext.Request.QueryString = new QueryString(withoutEmptyValue);
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_SelectedHeaderValues_DoesNotMutateRequestHeaderValueOrder()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Headers["HeaderA"] = "ValueB";
        context.HttpContext.Request.Headers.Append("HeaderA", "ValueA");
        context.CacheVaryByRules.HeaderNames = new string[] { "HeaderA" };

        _ = cacheKeyProvider.CreateStorageKey(context);

        Assert.Equal(new[] { "ValueB", "ValueA" }, context.HttpContext.Request.Headers["HeaderA"].ToArray());
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_ExplicitQueryValues_DoesNotMutateRequestQueryValueOrder()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueB&QueryA=ValueA");
        context.CacheVaryByRules.QueryKeys = new string[] { "QueryA" };

        _ = cacheKeyProvider.CreateStorageKey(context);

        Assert.Equal(new[] { "ValueB", "ValueA" }, context.HttpContext.Request.Query["QueryA"].ToArray());
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_WildcardQueryValues_DoesNotMutateRequestQueryValueOrder()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueB&QueryA=ValueA");
        context.CacheVaryByRules.QueryKeys = new string[] { "*" };

        _ = cacheKeyProvider.CreateStorageKey(context);

        Assert.Equal(new[] { "ValueB", "ValueA" }, context.HttpContext.Request.Query["QueryA"].ToArray());
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_IncludesListedHeadersAndQueryKeysAndRouteValues()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Headers["HeaderA"] = "ValueA";
        context.HttpContext.Request.Headers["HeaderB"] = "ValueB";
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA&QueryB=ValueB");
        context.HttpContext.Request.RouteValues["RouteA"] = "ValueA";
        context.HttpContext.Request.RouteValues["RouteB"] = "ValueB";
        context.CacheVaryByRules.CacheKeyPrefix = Guid.NewGuid().ToString("n");
        context.CacheVaryByRules.HeaderNames = new string[] { "HeaderA", "HeaderC" };
        context.CacheVaryByRules.QueryKeys = new string[] { "QueryA", "QueryC" };
        context.CacheVaryByRules.RouteValueNames = new string[] { "RouteA", "RouteC" };

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.HttpContext.Request.Headers["HeaderC"] = "ValueC";
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
        context.HttpContext.Request.Headers.Remove("HeaderC");
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA&QueryB=ValueB&QueryC=ValueC");
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA&QueryB=ValueB");
        context.HttpContext.Request.RouteValues["RouteC"] = "ValueC";
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_HostCantContainDelimiter()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();

        Assert.Throws<ArgumentException>(() =>
        {
            context.HttpContext.Request.Host = new HostString("example.com" + KeyDelimiter, 80);
            cacheKeyProvider.CreateStorageKey(context);
        });
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_HeaderValueWithControlCharacter_DoesNotCollideWithMultipleValues()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var contextA = TestUtils.CreateTestContext();
        contextA.HttpContext.Request.Headers["HeaderA"] = "A\u001fB";
        contextA.CacheVaryByRules.HeaderNames = new string[] { "HeaderA" };
        var contextB = TestUtils.CreateTestContext();
        contextB.HttpContext.Request.Headers["HeaderA"] = new[] { "A", "B" };
        contextB.CacheVaryByRules.HeaderNames = new string[] { "HeaderA" };

        var keyA = cacheKeyProvider.CreateStorageKey(contextA);

        Assert.NotEmpty(keyA);
        Assert.NotEqual(keyA, cacheKeyProvider.CreateStorageKey(contextB));
    }
    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_UnlistedHeadersCanContainDelimiter()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Headers["HeaderA"] = "ValueA";
        context.HttpContext.Request.Headers["HeaderB"] = "ValueB" + KeyDelimiter;
        context.CacheVaryByRules.HeaderNames = new string[] { "HeaderA", "HeaderC" };

        var cacheKey = cacheKeyProvider.CreateStorageKey(context);

        Assert.NotEmpty(cacheKey);
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_UnlistedQueryStringCanContainDelimiter()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString($"?QueryA=ValueA&QueryB=ValueB{KeyDelimiter}");
        context.CacheVaryByRules.QueryKeys = new string[] { "QueryA", "QueryC" };

        var cacheKey = cacheKeyProvider.CreateStorageKey(context);

        Assert.NotEmpty(cacheKey);
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_UnlistedRouteValuesCanContainDelimiter()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.RouteValues["RouteA"] = "ValueA";
        context.HttpContext.Request.RouteValues["RouteB"] = "ValueB" + KeyDelimiter;
        context.CacheVaryByRules.RouteValueNames = new string[] { "RouteA", "RouteC" };

        var cacheKey = cacheKeyProvider.CreateStorageKey(context);

        Assert.NotEmpty(cacheKey);
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_UseListedRouteValueNames_AsKey()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.RouteValues["RouteA"] = "ValueA";
        context.CacheVaryByRules.CacheKeyPrefix = Guid.NewGuid().ToString("n");
        context.CacheVaryByRules.RouteValueNames = new string[] { "ROUTEA" };

        var key = cacheKeyProvider.CreateStorageKey(context);
        context.CacheVaryByRules.RouteValueNames = new string[] { "RouteA" };
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageKey(context));
    }

    [Fact]
    public void OutputCachingKeyProvider_CreateStorageKey_QueryValuesWithEncodedEquals_DoNotCollide_WildcardMode()
    {
        // Two distinct query inputs that previously serialized to the same cache key because '='
        // was used as the name/value separator: (key "a", value "B=") vs (key "a=B", value "").
        var keyProvider = TestUtils.CreateTestKeyProvider();

        var contextA = TestUtils.CreateTestContext();
        contextA.HttpContext.Request.QueryString = QueryString.Create("a", "B=");
        contextA.CacheVaryByRules.QueryKeys = new string[] { "*" };

        var contextB = TestUtils.CreateTestContext();
        contextB.HttpContext.Request.QueryString = QueryString.Create("a=B", string.Empty);
        contextB.CacheVaryByRules.QueryKeys = new string[] { "*" };

        Assert.NotEqual(keyProvider.CreateStorageKey(contextA), keyProvider.CreateStorageKey(contextB));
    }
}
