// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Http;

namespace Microsoft.AspNetCore.ResponseCaching.Tests;

public class ResponseCachingKeyProviderTests
{
    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageBaseKey_IncludesOnlyNormalizedMethodSchemeHostPortAndPath()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Method = "head";
        context.HttpContext.Request.Path = "/path/subpath";
        context.HttpContext.Request.Scheme = "https";
        context.HttpContext.Request.Host = new HostString("example.com", 80);
        context.HttpContext.Request.PathBase = "/pathBase";
        context.HttpContext.Request.QueryString = new QueryString("?query.Key=a&query.Value=b");

        var key = cacheKeyProvider.CreateBaseKey(context);

        var request = context.HttpContext.Request;
        request.Method = "HEAD";
        request.Scheme = "HTTPS";
        request.Host = new HostString("EXAMPLE.COM", 80);
        request.PathBase = "/PATHBASE";
        request.Path = "/PATH/SUBPATH";
        request.QueryString = QueryString.Empty;
        Assert.Equal(key, cacheKeyProvider.CreateBaseKey(context));

        request.Method = "GET";
        Assert.NotEqual(key, cacheKeyProvider.CreateBaseKey(context));
        request.Method = "HEAD";
        request.Scheme = "HTTP";
        Assert.NotEqual(key, cacheKeyProvider.CreateBaseKey(context));
        request.Scheme = "HTTPS";
        request.Host = new HostString("other.example", 80);
        Assert.NotEqual(key, cacheKeyProvider.CreateBaseKey(context));
        request.Host = new HostString("EXAMPLE.COM", 81);
        Assert.NotEqual(key, cacheKeyProvider.CreateBaseKey(context));
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageBaseKey_CaseInsensitivePath_NormalizesPath()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider(new ResponseCachingOptions()
        {
            UseCaseSensitivePaths = false
        });
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Method = HttpMethods.Get;
        context.HttpContext.Request.Path = "/Path";

        var key = cacheKeyProvider.CreateBaseKey(context);
        context.HttpContext.Request.Path = "/PATH";
        Assert.Equal(key, cacheKeyProvider.CreateBaseKey(context));
        context.HttpContext.Request.Path = "/other";
        Assert.NotEqual(key, cacheKeyProvider.CreateBaseKey(context));
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageBaseKey_CaseSensitivePath_PreservesPathCase()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider(new ResponseCachingOptions()
        {
            UseCaseSensitivePaths = true
        });
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Method = HttpMethods.Get;
        context.HttpContext.Request.Path = "/Path";

        var key = cacheKeyProvider.CreateBaseKey(context);
        context.HttpContext.Request.Path = "/PATH";
        Assert.NotEqual(key, cacheKeyProvider.CreateBaseKey(context));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ResponseCachingKeyProvider_CreateStorageBaseKey_PathBaseAndPathBoundaryIsInjective(bool useCaseSensitivePaths)
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider(new ResponseCachingOptions()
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

        Assert.NotEqual(cacheKeyProvider.CreateBaseKey(contextA), cacheKeyProvider.CreateBaseKey(contextB));

        var contextC = TestUtils.CreateTestContext();
        contextC.HttpContext.Request.Method = HttpMethods.Get;
        contextC.HttpContext.Request.PathBase = PathString.Empty;
        contextC.HttpContext.Request.Path = "/a/b";

        Assert.NotEqual(cacheKeyProvider.CreateBaseKey(contextC), cacheKeyProvider.CreateBaseKey(contextB));
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryByKey_Throws_IfVaryByRulesIsNull()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();

        Assert.Throws<InvalidOperationException>(() => cacheKeyProvider.CreateStorageVaryByKey(context));
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryKey_ReturnsCachedVaryByGuid_IfVaryByRulesIsEmpty()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.CachedVaryByRules = new CachedVaryByRules()
        {
            VaryByKeyPrefix = FastGuid.NewGuid().IdString
        };

        Assert.Equal(context.CachedVaryByRules.VaryByKeyPrefix, cacheKeyProvider.CreateStorageVaryByKey(context));
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryKey_IncludesPrefixAndMatchesLookupKey()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Headers["HeaderA"] = "ValueA";
        context.CachedVaryByRules = new CachedVaryByRules()
        {
            VaryByKeyPrefix = "first",
            Headers = new string[] { "HeaderA" }
        };

        var key = cacheKeyProvider.CreateStorageVaryByKey(context);
        Assert.Equal(key, Assert.Single(cacheKeyProvider.CreateLookupVaryByKeys(context)));

        context.CachedVaryByRules = new CachedVaryByRules()
        {
            VaryByKeyPrefix = "second",
            Headers = new string[] { "HeaderA" }
        };
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageVaryByKey(context));
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryKey_IncludesListedHeadersOnly()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Headers["HeaderA"] = "ValueA";
        context.HttpContext.Request.Headers["HeaderB"] = "ValueB";
        context.CachedVaryByRules = new CachedVaryByRules()
        {
            Headers = new string[] { "HeaderA", "HeaderC" }
        };

        var key = cacheKeyProvider.CreateStorageVaryByKey(context);
        context.HttpContext.Request.Headers["HeaderB"] = "Changed";
        Assert.Equal(key, cacheKeyProvider.CreateStorageVaryByKey(context));
        context.HttpContext.Request.Headers["HeaderA"] = "Changed";
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageVaryByKey(context));
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryKey_HeaderValuesPreserveOriginalOrder()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Headers["HeaderA"] = "ValueB";
        context.HttpContext.Request.Headers.Append("HeaderA", "ValueA");
        context.CachedVaryByRules = new CachedVaryByRules()
        {
            Headers = new string[] { "HeaderA", "HeaderC" }
        };

        var key = cacheKeyProvider.CreateStorageVaryByKey(context);
        context.HttpContext.Request.Headers["HeaderA"] = new[] { "ValueA", "ValueB" };
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageVaryByKey(context));
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryKey_EmptyHeaderValueDoesNotCollideWithAbsentHeader()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var absentContext = TestUtils.CreateTestContext();
        absentContext.CachedVaryByRules = new CachedVaryByRules()
        {
            Headers = new string[] { "HeaderA" }
        };
        var emptyContext = TestUtils.CreateTestContext();
        emptyContext.HttpContext.Request.Headers["HeaderA"] = string.Empty;
        emptyContext.CachedVaryByRules = new CachedVaryByRules()
        {
            Headers = new string[] { "HeaderA" }
        };

        Assert.NotEqual(cacheKeyProvider.CreateStorageVaryByKey(absentContext), cacheKeyProvider.CreateStorageVaryByKey(emptyContext));
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryKey_EncodesEmptyHeaderValueInSequence()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Headers["HeaderA"] = string.Empty;
        context.HttpContext.Request.Headers.Append("HeaderA", "ValueA");
        context.CachedVaryByRules = new CachedVaryByRules()
        {
            Headers = new string[] { "HeaderA" }
        };

        var key = cacheKeyProvider.CreateStorageVaryByKey(context);
        context.HttpContext.Request.Headers["HeaderA"] = "ValueA";
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageVaryByKey(context));
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryKey_IncludesListedQueryKeysOnly()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA&QueryB=ValueB");
        context.CachedVaryByRules = new CachedVaryByRules()
        {
            VaryByKeyPrefix = FastGuid.NewGuid().IdString,
            QueryKeys = new string[] { "QueryA", "QueryC" }
        };

        var key = cacheKeyProvider.CreateStorageVaryByKey(context);
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA&QueryB=Changed");
        Assert.Equal(key, cacheKeyProvider.CreateStorageVaryByKey(context));
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=Changed&QueryB=Changed");
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageVaryByKey(context));
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryKey_ExplicitQueryLookupIgnoresRequestKeyCasing()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString("?queryA=ValueA&queryB=ValueB");
        context.CachedVaryByRules = new CachedVaryByRules()
        {
            VaryByKeyPrefix = FastGuid.NewGuid().IdString,
            QueryKeys = new string[] { "QueryA", "QueryC" }
        };

        var key = cacheKeyProvider.CreateStorageVaryByKey(context);
        context.HttpContext.Request.QueryString = new QueryString("?QUERYA=ValueA&QueryB=ValueB");
        Assert.Equal(key, cacheKeyProvider.CreateStorageVaryByKey(context));

        context.CachedVaryByRules = new CachedVaryByRules()
        {
            VaryByKeyPrefix = context.CachedVaryByRules.VaryByKeyPrefix,
            QueryKeys = new string[] { "QUERYA", "QueryC" }
        };
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageVaryByKey(context));
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryKey_IncludesAllQueryKeysGivenAsterisk()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA&QueryB=ValueB");
        context.CachedVaryByRules = new CachedVaryByRules()
        {
            VaryByKeyPrefix = FastGuid.NewGuid().IdString,
            QueryKeys = new string[] { "*" }
        };

        var key = cacheKeyProvider.CreateStorageVaryByKey(context);
        context.HttpContext.Request.QueryString = new QueryString("?queryb=ValueB&querya=ValueA");
        Assert.Equal(key, cacheKeyProvider.CreateStorageVaryByKey(context));
        context.HttpContext.Request.QueryString = new QueryString("?queryb=Changed&querya=ValueA");
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageVaryByKey(context));
        context.HttpContext.Request.QueryString = new QueryString("?queryb=ValueB&querya=Changed");
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageVaryByKey(context));
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryKey_QueryKeysValuesNotConsolidated()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA&QueryA=ValueB");
        context.CachedVaryByRules = new CachedVaryByRules()
        {
            VaryByKeyPrefix = FastGuid.NewGuid().IdString,
            QueryKeys = new string[] { "*" }
        };

        var key = cacheKeyProvider.CreateStorageVaryByKey(context);
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA");
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageVaryByKey(context));
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueB");
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageVaryByKey(context));
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryKey_QueryKeysValuesPreserveOriginalOrder()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueB&QueryA=ValueA");
        context.CachedVaryByRules = new CachedVaryByRules()
        {
            VaryByKeyPrefix = FastGuid.NewGuid().IdString,
            QueryKeys = new string[] { "*" }
        };

        var key = cacheKeyProvider.CreateStorageVaryByKey(context);
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA&QueryA=ValueB");
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageVaryByKey(context));
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryKey_EmptyQueryValueDoesNotCollideWithAbsentQuery()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var absentContext = TestUtils.CreateTestContext();
        absentContext.CachedVaryByRules = new CachedVaryByRules()
        {
            QueryKeys = new string[] { "QueryA" }
        };
        var emptyContext = TestUtils.CreateTestContext();
        emptyContext.HttpContext.Request.QueryString = new QueryString("?QueryA=");
        emptyContext.CachedVaryByRules = new CachedVaryByRules()
        {
            QueryKeys = new string[] { "QueryA" }
        };

        Assert.NotEqual(cacheKeyProvider.CreateStorageVaryByKey(absentContext), cacheKeyProvider.CreateStorageVaryByKey(emptyContext));
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryKey_EncodesEmptyExplicitQueryValueInSequence()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=&QueryA=ValueA");
        context.CachedVaryByRules = new CachedVaryByRules()
        {
            QueryKeys = new string[] { "QueryA" }
        };

        var key = cacheKeyProvider.CreateStorageVaryByKey(context);
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA");
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageVaryByKey(context));
    }

    [Theory]
    [InlineData("?QueryA=", "")]
    [InlineData("?QueryA=&QueryA=ValueA", "?QueryA=ValueA")]
    public void ResponseCachingKeyProvider_CreateStorageVaryKey_EncodesEmptyWildcardQueryValues(string queryString, string withoutEmptyValue)
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString(queryString);
        context.CachedVaryByRules = new CachedVaryByRules()
        {
            QueryKeys = new string[] { "*" }
        };

        var key = cacheKeyProvider.CreateStorageVaryByKey(context);
        context.HttpContext.Request.QueryString = new QueryString(withoutEmptyValue);
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageVaryByKey(context));
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryByKey_SelectedHeaderValues_DoesNotMutateRequestHeaderValueOrder()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Headers["HeaderA"] = "ValueB";
        context.HttpContext.Request.Headers.Append("HeaderA", "ValueA");
        context.CachedVaryByRules = new CachedVaryByRules()
        {
            Headers = new string[] { "HeaderA" }
        };

        _ = cacheKeyProvider.CreateStorageVaryByKey(context);

        Assert.Equal(new[] { "ValueB", "ValueA" }, context.HttpContext.Request.Headers["HeaderA"].ToArray());
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryByKey_ExplicitQueryValues_DoesNotMutateRequestQueryValueOrder()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueB&QueryA=ValueA");
        context.CachedVaryByRules = new CachedVaryByRules()
        {
            QueryKeys = new string[] { "QueryA" }
        };

        _ = cacheKeyProvider.CreateStorageVaryByKey(context);

        Assert.Equal(new[] { "ValueB", "ValueA" }, context.HttpContext.Request.Query["QueryA"].ToArray());
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryByKey_WildcardQueryValues_DoesNotMutateRequestQueryValueOrder()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueB&QueryA=ValueA");
        context.CachedVaryByRules = new CachedVaryByRules()
        {
            QueryKeys = new string[] { "*" }
        };

        _ = cacheKeyProvider.CreateStorageVaryByKey(context);

        Assert.Equal(new[] { "ValueB", "ValueA" }, context.HttpContext.Request.Query["QueryA"].ToArray());
    }

    [Fact]
    public void ResponseCachingKeyProvider_CreateStorageVaryKey_IncludesListedHeadersAndQueryKeys()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var context = TestUtils.CreateTestContext();
        context.HttpContext.Request.Headers["HeaderA"] = "ValueA";
        context.HttpContext.Request.Headers["HeaderB"] = "ValueB";
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA&QueryB=ValueB");
        context.CachedVaryByRules = new CachedVaryByRules()
        {
            VaryByKeyPrefix = FastGuid.NewGuid().IdString,
            Headers = new string[] { "HeaderA", "HeaderC" },
            QueryKeys = new string[] { "QueryA", "QueryC" }
        };

        var key = cacheKeyProvider.CreateStorageVaryByKey(context);
        context.HttpContext.Request.Headers["HeaderC"] = "ValueC";
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageVaryByKey(context));
        context.HttpContext.Request.Headers.Remove("HeaderC");
        context.HttpContext.Request.QueryString = new QueryString("?QueryA=ValueA&QueryB=ValueB&QueryC=ValueC");
        Assert.NotEqual(key, cacheKeyProvider.CreateStorageVaryByKey(context));
    }

    [Fact]
    public void CreateBaseKey_PathBaseAndPathWithControlCharacters_DoNotCollide()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var contextA = TestUtils.CreateTestContext();
        contextA.HttpContext.Request.PathBase = "/a\u001e/b";
        contextA.HttpContext.Request.Path = "/c";
        var contextB = TestUtils.CreateTestContext();
        contextB.HttpContext.Request.PathBase = "/a";
        contextB.HttpContext.Request.Path = "/b\u001e/c";

        Assert.NotEqual(cacheKeyProvider.CreateBaseKey(contextA), cacheKeyProvider.CreateBaseKey(contextB));
    }

    [Fact]
    public void CreateStorageVaryByKey_HeaderValueWithControlCharacter_DoesNotCollideWithMultipleValues()
    {
        var cacheKeyProvider = TestUtils.CreateTestKeyProvider();
        var varyByRules = new CachedVaryByRules()
        {
            VaryByKeyPrefix = FastGuid.NewGuid().IdString,
            Headers = new string[] { "HeaderA" }
        };
        var contextA = TestUtils.CreateTestContext();
        contextA.HttpContext.Request.Headers["HeaderA"] = "A\u001fB";
        contextA.CachedVaryByRules = varyByRules;
        var contextB = TestUtils.CreateTestContext();
        contextB.HttpContext.Request.Headers["HeaderA"] = new[] { "A", "B" };
        contextB.CachedVaryByRules = varyByRules;

        Assert.NotEqual(cacheKeyProvider.CreateStorageVaryByKey(contextA), cacheKeyProvider.CreateStorageVaryByKey(contextB));
    }
    [Fact]
    public void CreateStorageVaryByKey_QueryValuesWithEncodedEquals_DoNotCollide_WildcardMode()
    {
        // Two distinct query inputs that previously serialized to the same vary key because '='
        // was used as the name/value separator: (key "a", value "B=") vs (key "a=B", value "").
        var keyProvider = TestUtils.CreateTestKeyProvider();

        var contextA = TestUtils.CreateTestContext();
        contextA.HttpContext.Request.QueryString = QueryString.Create("a", "B=");
        contextA.CachedVaryByRules = new CachedVaryByRules()
        {
            VaryByKeyPrefix = "prefix",
            QueryKeys = new string[] { "*" }
        };

        var contextB = TestUtils.CreateTestContext();
        contextB.HttpContext.Request.QueryString = QueryString.Create("a=B", string.Empty);
        contextB.CachedVaryByRules = new CachedVaryByRules()
        {
            VaryByKeyPrefix = "prefix",
            QueryKeys = new string[] { "*" }
        };

        Assert.NotEqual(keyProvider.CreateStorageVaryByKey(contextA), keyProvider.CreateStorageVaryByKey(contextB));
    }
}
