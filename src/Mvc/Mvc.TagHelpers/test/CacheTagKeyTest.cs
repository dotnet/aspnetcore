// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.TagHelpers.Cache;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;
using Microsoft.Extensions.WebEncoders.Testing;
using Moq;

namespace Microsoft.AspNetCore.Mvc.TagHelpers;

public class CacheTagKeyTest
{
    [Fact]
    public void GenerateKey_ReturnsKeyBasedOnTagHelperUniqueId()
    {
        // Arrange
        var id = Guid.NewGuid().ToString();
        var tagHelperContext = GetTagHelperContext(id);
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext()
        };

        // Act
        var cacheTagKey = new CacheTagKey(cacheTagHelper, tagHelperContext);
        var key = cacheTagKey.GenerateKey();

        // Assert
        Assert.Equal(key, new CacheTagKey(cacheTagHelper, GetTagHelperContext(id)).GenerateKey());
        Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, GetTagHelperContext("different-id")).GenerateKey());
    }

    [Fact]
    public void Equals_ReturnsTrueOnSameKey()
    {
        // Arrange
        var id = Guid.NewGuid().ToString();
        var tagHelperContext1 = GetTagHelperContext(id);
        var cacheTagHelper1 = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext()
        };

        var tagHelperContext2 = GetTagHelperContext(id);
        var cacheTagHelper2 = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext()
        };

        // Act
        var cacheTagKey1 = new CacheTagKey(cacheTagHelper1, tagHelperContext1);
        var cacheTagKey2 = new CacheTagKey(cacheTagHelper2, tagHelperContext2);

        // Assert
        Assert.Equal(cacheTagKey1, cacheTagKey2);
    }

    [Fact]
    public void Equals_ReturnsFalseOnDifferentKey()
    {
        // Arrange
        var tagHelperContext1 = GetTagHelperContext("some-id");
        var cacheTagHelper1 = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext()
        };

        var tagHelperContext2 = GetTagHelperContext("some-other-id");
        var cacheTagHelper2 = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext()
        };

        // Act
        var cacheTagKey1 = new CacheTagKey(cacheTagHelper1, tagHelperContext1);
        var cacheTagKey2 = new CacheTagKey(cacheTagHelper2, tagHelperContext2);

        // Assert
        Assert.NotEqual(cacheTagKey1, cacheTagKey2);
    }

    [Fact]
    public void GetHashCode_IsSameForSimilarCacheTagHelper()
    {
        // Arrange
        var tagHelperContext1 = GetTagHelperContext("some-id");
        var cacheTagHelper1 = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext()
        };

        var tagHelperContext2 = GetTagHelperContext("some-id");
        var cacheTagHelper2 = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext()
        };

        var cacheKey1 = new CacheTagKey(cacheTagHelper1, tagHelperContext1);
        var cacheKey2 = new CacheTagKey(cacheTagHelper2, tagHelperContext2);

        // Act
        var hashcode1 = cacheKey1.GetHashCode();
        var hashcode2 = cacheKey2.GetHashCode();

        // Assert
        Assert.Equal(hashcode1, hashcode2);
    }

    [Fact]
    public void GetHashCode_VariesByUniqueId()
    {
        // Arrange
        var tagHelperContext1 = GetTagHelperContext("some-id");
        var cacheTagHelper1 = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext()
        };

        var tagHelperContext2 = GetTagHelperContext("some-other-id");
        var cacheTagHelper2 = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext()
        };

        var cacheKey1 = new CacheTagKey(cacheTagHelper1, tagHelperContext1);
        var cacheKey2 = new CacheTagKey(cacheTagHelper2, tagHelperContext2);

        // Act
        var hashcode1 = cacheKey1.GetHashCode();
        var hashcode2 = cacheKey2.GetHashCode();

        // Assert
        Assert.NotEqual(hashcode1, hashcode2);
    }

    [Fact]
    public void GenerateKey_ReturnsKeyBasedOnTagHelperName()
    {
        // Arrange
        var name = "some-name";
        var cacheTagHelper = new DistributedCacheTagHelper(
            Mock.Of<IDistributedCacheTagHelperService>(),
            new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            Name = name
        };

        // Act
        var cacheTagKey = new CacheTagKey(cacheTagHelper);
        var key = cacheTagKey.GenerateKey();

        // Assert
        Assert.Equal(key, new CacheTagKey(cacheTagHelper).GenerateKey());
        cacheTagHelper.Name = "different-name";
        Assert.NotEqual(key, new CacheTagKey(cacheTagHelper).GenerateKey());
    }

    [Fact]
    public void GenerateHashedKey_HashesTheCanonicalKey()
    {
        var cacheTagKey = CreateCacheTagKey(new ClaimsPrincipal(), GetTagHelperContext(), distributed: true);

        var expectedHash = "v2:" + Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(cacheTagKey.GenerateKey())));

        Assert.Equal(expectedHash, cacheTagKey.GenerateHashedKey());
    }

    [Fact]
    public void GenerateHashedKey_UsesV2FormatAndIgnoresLegacyV1Entries()
    {
        const string keyName = "cache-name";
        var helper = new DistributedCacheTagHelper(Mock.Of<IDistributedCacheTagHelperService>(), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            Name = keyName,
        };
        var legacyKey = $"{nameof(DistributedCacheTagHelper)}||v1||{keyName}";
        var legacyHash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(legacyKey)));

        Assert.NotEqual(legacyHash, new CacheTagKey(helper).GenerateHashedKey());
    }

    [Theory]
    [InlineData("Vary-By-Value")]
    [InlineData("Vary  with spaces")]
    [InlineData("  Vary  with more spaces   ")]
    public void GenerateKey_UsesVaryByPropertyToGenerateKey(string varyBy)
    {
        // Arrange
        var tagHelperContext = GetTagHelperContext();
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryBy = varyBy
        };

        // Act
        var cacheTagKey = new CacheTagKey(cacheTagHelper, tagHelperContext);
        var key = cacheTagKey.GenerateKey();

        // Assert
        cacheTagHelper.VaryBy = varyBy + " ";
        Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
        cacheTagHelper.VaryBy = null;
        Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
    }

    [Theory]
    [InlineData("Cookie0", "Cookie0")]
    [InlineData("Cookie0,Cookie1", "Cookie0,Cookie1")]
    [InlineData("Cookie0, Cookie1", "Cookie0,Cookie1")]
    [InlineData("   Cookie0,   ,   Cookie1   ", "Cookie0,Cookie1")]
    [InlineData(",Cookie0,,Cookie1,", "Cookie0,Cookie1")]
    public void GenerateKey_UsesVaryByCookieName(string varyByCookie, string normalizedNames)
    {
        // Arrange
        var tagHelperContext = GetTagHelperContext();
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByCookie = varyByCookie
        };
        cacheTagHelper.ViewContext.HttpContext.Request.Headers["Cookie"] =
            "Cookie0=Cookie0Value;Cookie1=Cookie1Value";

        // Act
        var cacheTagKey = new CacheTagKey(cacheTagHelper, tagHelperContext);
        var key = cacheTagKey.GenerateKey();

        // Assert
        cacheTagHelper.VaryByCookie = normalizedNames;
        Assert.Equal(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
        cacheTagHelper.ViewContext.HttpContext.Request.Headers.Cookie = "Cookie0=Cookie0Value;Cookie1=Changed";
        if (normalizedNames == "Cookie0")
        {
            Assert.Equal(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
        }
        else
        {
            Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
        }
        cacheTagHelper.ViewContext.HttpContext.Request.Headers.Cookie = "Cookie0=Changed;Cookie1=Cookie1Value";
        Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
    }

    [Theory]
    [InlineData("Accept-Language", "Accept-Language", "Accept-Language")]
    [InlineData("X-CustomHeader,Accept-Encoding, NotAvailable", "X-CustomHeader,Accept-Encoding,NotAvailable", "Accept-Encoding")]
    [InlineData("X-CustomHeader,  , Accept-Encoding, NotAvailable", "X-CustomHeader,Accept-Encoding,NotAvailable", "Accept-Encoding")]
    public void GenerateKey_UsesVaryByHeader(string varyByHeader, string normalizedNames, string selectedHeader)
    {
        // Arrange
        var tagHelperContext = GetTagHelperContext();
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByHeader = varyByHeader
        };
        var headers = cacheTagHelper.ViewContext.HttpContext.Request.Headers;
        headers["Accept-Language"] = "en-us;charset=utf8";
        headers["Accept-Encoding"] = "utf8";
        headers["X-CustomHeader"] = "Header-Value";

        // Act
        var cacheTagKey = new CacheTagKey(cacheTagHelper, tagHelperContext);
        var key = cacheTagKey.GenerateKey();

        // Assert
        cacheTagHelper.VaryByHeader = normalizedNames;
        Assert.Equal(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
        headers[selectedHeader] = "Changed";
        Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
    }

    [Theory]
    [InlineData("category", "category")]
    [InlineData("Category,SortOrder,SortOption", "Category,SortOrder,SortOption")]
    [InlineData("Category,  SortOrder, SortOption,  ", "Category,SortOrder,SortOption")]
    public void GenerateKey_UsesVaryByQuery(string varyByQuery, string normalizedNames)
    {
        // Arrange
        var tagHelperContext = GetTagHelperContext();
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByQuery = varyByQuery
        };
        cacheTagHelper.ViewContext.HttpContext.Request.QueryString =
            new QueryString("?sortoption=Adorability&Category=cats&sortOrder=");

        // Act
        var cacheTagKey = new CacheTagKey(cacheTagHelper, tagHelperContext);
        var key = cacheTagKey.GenerateKey();

        // Assert
        cacheTagHelper.VaryByQuery = normalizedNames;
        cacheTagHelper.ViewContext.HttpContext.Request.QueryString = new QueryString("?SortOption=Adorability&category=cats");
        Assert.Equal(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
        cacheTagHelper.ViewContext.HttpContext.Request.QueryString = new QueryString("?SortOption=Adorability&category=dogs");
        Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
    }

    [Fact]
    public void GenerateHashedKey_VaryByQuery_DistinguishesValuesContainingTheLegacySeparator()
    {
        var helper = new DistributedCacheTagHelper(Mock.Of<IDistributedCacheTagHelperService>(), new HtmlTestEncoder())
        {
            Name = "name",
            ViewContext = GetViewContext(),
            VaryByQuery = "a,b"
        };

        helper.ViewContext.HttpContext.Request.QueryString = QueryString.Create(new Dictionary<string, string> { ["a"] = "x||b||y", ["b"] = "z" });
        var first = new CacheTagKey(helper).GenerateHashedKey();
        helper.ViewContext.HttpContext.Request.QueryString = QueryString.Create(new Dictionary<string, string> { ["a"] = "x", ["b"] = "y||b||z" });
        var second = new CacheTagKey(helper).GenerateHashedKey();

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void GenerateKey_VaryByQuery_DistinguishesMultipleValuesFromACommaSeparatedValue()
    {
        var helper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByQuery = "scope",
        };
        var context = GetTagHelperContext();
        helper.ViewContext.HttpContext.Request.QueryString = new QueryString("?scope=alpha&scope=beta");
        var multiple = new CacheTagKey(helper, context);
        helper.ViewContext.HttpContext.Request.QueryString = new QueryString("?scope=alpha%2Cbeta");
        var single = new CacheTagKey(helper, context);

        Assert.NotEqual(multiple, single);
        Assert.NotEqual(multiple.GenerateKey(), single.GenerateKey());
        Assert.NotEqual(multiple.GenerateHashedKey(), single.GenerateHashedKey());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Equals_VaryByQuery_SnapshotsStringValues(int valueCount)
    {
        var values = new string[valueCount];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = $"value-{i}";
        }

        var firstHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByQuery = "query-name",
        };
        firstHelper.ViewContext.HttpContext.Request.Query = new QueryCollection(
            new Dictionary<string, StringValues> { ["query-name"] = values });
        var first = new CacheTagKey(firstHelper, GetTagHelperContext());
        _ = first.GetHashCode();
        values[0] = "changed";

        var secondHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByQuery = "query-name",
        };
        secondHelper.ViewContext.HttpContext.Request.QueryString = valueCount == 1
            ? new QueryString("?query-name=value-0")
            : new QueryString("?query-name=value-0&query-name=value-1");
        var second = new CacheTagKey(secondHelper, GetTagHelperContext());

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void GenerateKey_VaryByQuery_NormalizesNullValues(int valueCount)
    {
        var nullValues = new string[valueCount];
        var emptyValues = new string[valueCount];
        for (var i = 1; i < valueCount; i++)
        {
            nullValues[i] = "value";
            emptyValues[i] = "value";
        }

        emptyValues[0] = string.Empty;
        var nullKey = CreateQueryKey(nullValues);
        var emptyKey = CreateQueryKey(emptyValues);

        Assert.Equal(nullKey, emptyKey);
        Assert.Equal(nullKey.GenerateKey(), emptyKey.GenerateKey());
        Assert.Equal(nullKey.GenerateHashedKey(), emptyKey.GenerateHashedKey());

        static CacheTagKey CreateQueryKey(StringValues values)
        {
            var helper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
            {
                ViewContext = GetViewContext(),
                VaryByQuery = "query-name",
            };
            helper.ViewContext.HttpContext.Request.Query = new QueryCollection(
                new Dictionary<string, StringValues> { ["query-name"] = values });

            return new CacheTagKey(helper, GetTagHelperContext());
        }
    }

    [Theory]
    [InlineData("id", "id")]
    [InlineData("Category,,Id,OptionRouteValue", "Category,Id,OptionRouteValue")]
    [InlineData(" Category,  , Id,   OptionRouteValue,   ", "Category,Id,OptionRouteValue")]
    public void GenerateKey_UsesVaryByRoute(string varyByRoute, string normalizedNames)
    {
        // Arrange
        var tagHelperContext = GetTagHelperContext();
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByRoute = varyByRoute
        };
        cacheTagHelper.ViewContext.RouteData.Values["id"] = 4;
        cacheTagHelper.ViewContext.RouteData.Values["category"] = "MyCategory";

        // Act
        var cacheTagKey = new CacheTagKey(cacheTagHelper, tagHelperContext);
        var key = cacheTagKey.GenerateKey();

        // Assert
        cacheTagHelper.VaryByRoute = normalizedNames;
        Assert.Equal(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
        cacheTagHelper.ViewContext.RouteData.Values["id"] = 5;
        Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
    }

    [Fact]
    [ReplaceCulture("de-CH", "de-CH")]
    public void GenerateKey_UsesVaryByRoute_UsesInvariantCulture()
    {
        // Arrange
        var tagHelperContext = GetTagHelperContext();
        var cacheTagHelper = new CacheTagHelper(
            new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByRoute = "Category",
        };
        cacheTagHelper.ViewContext.RouteData.Values["id"] = 4;
        cacheTagHelper.ViewContext.RouteData.Values["category"] =
            new DateTimeOffset(2018, 10, 31, 7, 37, 38, TimeSpan.FromHours(-7));

        // Act
        var cacheTagKey = new CacheTagKey(cacheTagHelper, tagHelperContext);
        var key = cacheTagKey.GenerateKey();

        // Assert
        cacheTagHelper.ViewContext.RouteData.Values["category"] = "10/31/2018 07:37:38 -07:00";
        Assert.Equal(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
        cacheTagHelper.ViewContext.RouteData.Values["category"] = "10/31/2018 08:37:38 -07:00";
        Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
    }

    [Fact]
    public void GenerateKey_UsesVaryByUser_WhenUserIsNotAuthenticated()
    {
        // Arrange
        var tagHelperContext = GetTagHelperContext();
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByUser = true
        };

        // Act
        var cacheTagKey = new CacheTagKey(cacheTagHelper, tagHelperContext);
        var key = cacheTagKey.GenerateKey();

        // Assert
        cacheTagHelper.ViewContext.HttpContext.User = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.Name, "anonymous-name")]));
        Assert.Equal(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
        cacheTagHelper.VaryByUser = false;
        Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
    }

    [Fact]
    public void GenerateKey_UsesVaryByUserAndAuthenticatedUserName()
    {
        // Arrange
        var tagHelperContext = GetTagHelperContext();
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByUser = true
        };
        var identity = new ClaimsIdentity(
            [new Claim(ClaimsIdentity.DefaultNameClaimType, "test_name")],
            "Test");
        cacheTagHelper.ViewContext.HttpContext.User = new ClaimsPrincipal(identity);

        // Act
        var cacheTagKey = new CacheTagKey(cacheTagHelper, tagHelperContext);
        var key = cacheTagKey.GenerateKey();

        // Assert
        cacheTagHelper.ViewContext.HttpContext.User = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.Name, "other-name")], "Test"));
        Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GenerateKey_VaryByUser_DistinguishesAuthenticatedUsersWithoutNames(bool distributed)
    {
        var tagHelperContext = GetTagHelperContext();
        var firstKey = CreateCacheTagKey(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "user-1")], "Test")),
            tagHelperContext,
            distributed).GenerateKey();
        var secondKey = CreateCacheTagKey(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "user-2")], "Test")),
            tagHelperContext,
            distributed).GenerateKey();

        Assert.NotEqual(firstKey, secondKey);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GenerateKey_VaryByUser_DistinguishesAnonymousFromAuthenticatedWithoutClaims(bool distributed)
    {
        var tagHelperContext = GetTagHelperContext();
        var anonymousKey = CreateCacheTagKey(
            new ClaimsPrincipal(new ClaimsIdentity()),
            tagHelperContext,
            distributed);
        var authenticatedKey = CreateCacheTagKey(
            new ClaimsPrincipal(new ClaimsIdentity(authenticationType: "Test")),
            tagHelperContext,
            distributed);

        Assert.NotEqual(anonymousKey, authenticatedKey);
        Assert.NotEqual(anonymousKey.GenerateKey(), authenticatedKey.GenerateKey());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GenerateKey_VaryByUser_DistinguishesAnonymousFromAuthenticatedWithName(bool distributed)
    {
        var tagHelperContext = GetTagHelperContext();
        var anonymousKey = CreateCacheTagKey(
            new ClaimsPrincipal(new ClaimsIdentity()),
            tagHelperContext,
            distributed).GenerateKey();
        var identifiedKey = CreateCacheTagKey(
            new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimsIdentity.DefaultNameClaimType, "test_name")],
                "Test")),
            tagHelperContext,
            distributed).GenerateKey();
        Assert.NotEqual(anonymousKey, identifiedKey);
    }

    [Fact]
    public void GenerateKey_VaryByUser_UsesClaimTypeValueIssuerAndPrecedence()
    {
        var tagHelperContext = GetTagHelperContext();
        var subject = new Claim("sub", "subject", ClaimValueTypes.String, "issuer");
        var subjectKey = CreateCacheTagKey(
            new ClaimsPrincipal(new ClaimsIdentity([subject], "Test")),
            tagHelperContext).GenerateKey();
        var sameSubjectKey = CreateCacheTagKey(
            new ClaimsPrincipal(new ClaimsIdentity([subject], "OtherAuthenticationType")),
            tagHelperContext).GenerateKey();
        var differentIssuerKey = CreateCacheTagKey(
            new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("sub", "subject", ClaimValueTypes.String, "other-issuer")],
                "Test")),
            tagHelperContext).GenerateKey();
        var precedenceKey = CreateCacheTagKey(
            new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "name-id"),
                subject,
            ],
            "Test")),
            tagHelperContext).GenerateKey();

        Assert.Equal(subjectKey, sameSubjectKey);
        Assert.NotEqual(subjectKey, differentIssuerKey);
        Assert.Equal(subjectKey, precedenceKey);
    }

    [Fact]
    public void GenerateKey_VaryByUser_FallsBackToAllAuthenticatedClaims()
    {
        var tagHelperContext = GetTagHelperContext();
        var firstKey = CreateCacheTagKey(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim("custom", "first")], "Test")),
            tagHelperContext).GenerateKey();
        var secondKey = CreateCacheTagKey(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim("custom", "second")], "Test")),
            tagHelperContext).GenerateKey();

        Assert.NotEqual(firstKey, secondKey);
    }

    [Fact]
    public void GenerateKey_WithoutVaryByUser_IgnoresUserIdentifier()
    {
        var tagHelperContext = GetTagHelperContext();
        var firstKey = CreateCacheTagKey(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "first")], "Test")),
            tagHelperContext,
            varyByUser: false).GenerateKey();
        var secondKey = CreateCacheTagKey(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "second")], "Test")),
            tagHelperContext,
            varyByUser: false).GenerateKey();

        Assert.Equal(firstKey, secondKey);
    }

    [Fact]
    [ReplaceCulture("fr-FR", "es-ES")]
    public void GenerateKey_UsesCultureAndUICultureName_IfVaryByCulture_IsSet()
    {
        // Arrange
        var tagHelperContext = GetTagHelperContext();
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByCulture = true
        };

        // Act
        var cacheTagKey = new CacheTagKey(cacheTagHelper, tagHelperContext);
        var key = cacheTagKey.GenerateKey();

        // Assert
        using (new CultureReplacer("fr-FR", "fr-FR"))
        {
            Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
        }
        using (new CultureReplacer("es-ES", "es-ES"))
        {
            Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
        }
    }

    [Fact]
    public void GenerateKey_VaryByCulture_DistinguishesAlternateSortCultures()
    {
        var tagHelperContext = GetTagHelperContext();
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByCulture = true
        };

        string key;
        using (new CultureReplacer(new CultureInfo("de-DE"), new CultureInfo("de-DE")))
        {
            key = new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey();
        }

        using (new CultureReplacer(new CultureInfo("de-DE_phoneb"), new CultureInfo("de-DE_phoneb")))
        {
            Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
        }
    }

    [Fact]
    public void GenerateKey_VaryByCulture_DistinguishesComparisonCultures()
    {
        var tagHelperContext = GetTagHelperContext();
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByCulture = true
        };

        string key;
        using (new CultureReplacer(CultureInfo.GetCultureInfo("fr-FR"), CultureInfo.InvariantCulture))
        {
            key = new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey();
        }

        using (new CultureReplacer(CultureInfo.GetCultureInfo("fr-FR", "en-US"), CultureInfo.InvariantCulture))
        {
            Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
        }
    }

    [Fact]
    public void GenerateKey_WithMultipleVaryByOptions_CreatesCombinedKey()
    {
        // Arrange
        var tagHelperContext = GetTagHelperContext();
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByUser = true,
            VaryByHeader = "content-type",
            VaryBy = "custom-value"
        };
        cacheTagHelper.ViewContext.HttpContext.Request.Headers["Content-Type"] = "text/html";
        var identity = new ClaimsIdentity(
            [new Claim(ClaimsIdentity.DefaultNameClaimType, "someuser")],
            "Test");
        cacheTagHelper.ViewContext.HttpContext.User = new ClaimsPrincipal(identity);

        // Act
        var cacheTagKey = new CacheTagKey(cacheTagHelper, tagHelperContext);
        var key = cacheTagKey.GenerateKey();

        // Assert
        cacheTagHelper.VaryByUser = false;
        Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
        cacheTagHelper.VaryByUser = true;
        cacheTagHelper.ViewContext.HttpContext.Request.Headers["Content-Type"] = "text/plain";
        Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
        cacheTagHelper.ViewContext.HttpContext.Request.Headers["Content-Type"] = "text/html";
        cacheTagHelper.VaryBy = "other-value";
        Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
    }

    [Fact]
    [ReplaceCulture("fr-FR", "es-ES")]
    public void GetEstimatedSize_ReturnsSizeOfRetainedStrings()
    {
        var tagHelperContext = GetTagHelperContext();
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryBy = "vary-by-value",
            VaryByCookie = "cookie-name",
            VaryByHeader = "header-name",
            VaryByQuery = "query-name",
            VaryByRoute = "route-name",
            VaryByUser = true,
            VaryByCulture = true,
        };
        cacheTagHelper.ViewContext.HttpContext.Request.Headers.Cookie = "cookie-name=cookie-value";
        cacheTagHelper.ViewContext.HttpContext.Request.Headers["header-name"] = "header-value";
        cacheTagHelper.ViewContext.HttpContext.Request.QueryString = new QueryString("?query-name=query-value");
        cacheTagHelper.ViewContext.RouteData.Values["route-name"] = "route-value";
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "user-id")], "Test");
        cacheTagHelper.ViewContext.HttpContext.User = new ClaimsPrincipal(identity);
        var expectedCharacterCount = CacheTagHelper.CacheKeyPrefix.Length +
            "testid".Length +
            "vary-by-value".Length +
            "cookie-name".Length +
            "cookie-value".Length +
            "header-name".Length +
            "header-value".Length +
            "query-name".Length +
            "query-value".Length +
            "route-name".Length +
            "route-value".Length +
            "Identifier".Length +
            44 +
            "fr-FR".Length +
            "es-ES".Length;

        var cacheTagKey = new CacheTagKey(cacheTagHelper, tagHelperContext);
        var size = cacheTagKey.GetEstimatedSize();

        Assert.Equal(expectedCharacterCount * sizeof(char), size);
    }

    [Fact]
    public void GetEstimatedSize_IncludesRepeatedEmptyQueryValueStorage()
    {
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByQuery = "query-name",
        };
        cacheTagHelper.ViewContext.HttpContext.Request.QueryString =
            new QueryString("?query-name=&query-name=&query-name=");
        var cacheTagKey = new CacheTagKey(cacheTagHelper, GetTagHelperContext());

        var expected = (CacheTagHelper.CacheKeyPrefix.Length +
            "testid".Length +
            "query-name".Length) * sizeof(char) +
            3 * IntPtr.Size;

        Assert.Equal(expected, cacheTagKey.GetEstimatedSize());
    }

    [Fact]
    [ReplaceCulture("zh", "zh-Hans")]
    public void GenerateKey_WithVaryByCulture_ComposesWithOtherOptions()
    {
        // Arrange
        var tagHelperContext = GetTagHelperContext();
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByCulture = true,
            VaryByHeader = "content-type",
            VaryBy = "custom-value"
        };
        cacheTagHelper.ViewContext.HttpContext.Request.Headers["Content-Type"] = "text/html";

        // Act
        var cacheTagKey = new CacheTagKey(cacheTagHelper, tagHelperContext);
        var key = cacheTagKey.GenerateKey();

        // Assert
        cacheTagHelper.VaryByCulture = false;
        Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
        cacheTagHelper.VaryByCulture = true;
        cacheTagHelper.ViewContext.HttpContext.Request.Headers["Content-Type"] = "text/plain";
        Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
        cacheTagHelper.ViewContext.HttpContext.Request.Headers["Content-Type"] = "text/html";
        cacheTagHelper.VaryBy = "other-value";
        Assert.NotEqual(key, new CacheTagKey(cacheTagHelper, tagHelperContext).GenerateKey());
    }

    [Fact]
    public void Equality_ReturnsFalse_WhenVaryByCultureIsTrue_AndCultureIsDifferent()
    {
        // Arrange
        var tagHelperContext = GetTagHelperContext();
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByCulture = true,
        };

        // Act
        CacheTagKey key1;
        using (new CultureReplacer("fr-FR"))
        {
            key1 = new CacheTagKey(cacheTagHelper, tagHelperContext);
        }

        CacheTagKey key2;
        using (new CultureReplacer("es-ES"))
        {
            key2 = new CacheTagKey(cacheTagHelper, tagHelperContext);
        }
        var equals = key1.Equals(key2);
        var hashCode1 = key1.GetHashCode();
        var hashCode2 = key2.GetHashCode();

        // Assert
        Assert.False(equals, "CacheTagKeys must not be equal");
        Assert.NotEqual(hashCode1, hashCode2);
    }

    [Fact]
    public void Equality_ReturnsFalse_WhenVaryByCultureIsTrue_AndUICultureIsDifferent()
    {
        // Arrange
        var tagHelperContext = GetTagHelperContext();
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByCulture = true,
        };

        // Act
        CacheTagKey key1;
        using (new CultureReplacer("fr", "fr-FR"))
        {
            key1 = new CacheTagKey(cacheTagHelper, tagHelperContext);
        }

        CacheTagKey key2;
        using (new CultureReplacer("fr", "fr-CA"))
        {
            key2 = new CacheTagKey(cacheTagHelper, tagHelperContext);
        }
        var equals = key1.Equals(key2);
        var hashCode1 = key1.GetHashCode();
        var hashCode2 = key2.GetHashCode();

        // Assert
        Assert.False(equals, "CacheTagKeys must not be equal");
        Assert.NotEqual(hashCode1, hashCode2);
    }

    [Fact]
    public void Equality_ReturnsTrue_WhenVaryByCultureIsTrue_AndCultureIsSame()
    {
        // Arrange
        var tagHelperContext = GetTagHelperContext();
        var cacheTagHelper = new CacheTagHelper(new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()), new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            VaryByCulture = true,
        };

        // Act
        CacheTagKey key1;
        CacheTagKey key2;
        using (new CultureReplacer("fr-FR", "fr-FR"))
        {
            key1 = new CacheTagKey(cacheTagHelper, tagHelperContext);
        }

        using (new CultureReplacer("fr-fr", "fr-fr"))
        {
            key2 = new CacheTagKey(cacheTagHelper, tagHelperContext);
        }

        var equals = key1.Equals(key2);
        var hashCode1 = key1.GetHashCode();
        var hashCode2 = key2.GetHashCode();

        // Assert
        Assert.True(equals, "CacheTagKeys must be equal");
        Assert.Equal(hashCode1, hashCode2);
    }

    private static ViewContext GetViewContext()
    {
        var actionContext = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor());
        return new ViewContext(actionContext,
            Mock.Of<IView>(),
            new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary()),
            Mock.Of<ITempDataDictionary>(),
            TextWriter.Null,
            new HtmlHelperOptions());
    }

    private static CacheTagKey CreateCacheTagKey(
        ClaimsPrincipal principal,
        TagHelperContext context,
        bool distributed = false,
        bool varyByUser = true)
    {
        var viewContext = GetViewContext();
        viewContext.HttpContext.User = principal;

        if (distributed)
        {
            return new CacheTagKey(new DistributedCacheTagHelper(
                Mock.Of<IDistributedCacheTagHelperService>(),
                new HtmlTestEncoder())
            {
                Name = context.UniqueId,
                ViewContext = viewContext,
                VaryByUser = varyByUser,
            });
        }

        return new CacheTagKey(new CacheTagHelper(
            new CacheTagHelperMemoryCacheFactory(Mock.Of<IMemoryCache>()),
            new HtmlTestEncoder())
        {
            ViewContext = viewContext,
            VaryByUser = varyByUser,
        }, context);
    }

    private static TagHelperContext GetTagHelperContext(string id = "testid")
    {
        return new TagHelperContext(
            tagName: "test",
            allAttributes: new TagHelperAttributeList(),
            items: new Dictionary<object, object>(),
            uniqueId: id);
    }
}
