// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Security.Claims;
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
        AssertKey(key, id);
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
        var cacheTagHelper = new DistributedCacheTagHelper(
            Mock.Of<IDistributedCacheTagHelperService>(),
            new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            Name = "some-name",
        };

        AssertFormatVector(new CacheTagKey(cacheTagHelper),
            "02" +
            "190000004400690073007400720069006200750074006500640043006100630068006500540061006700480065006C00700065007200" +
            "0900000073006F006D0065002D006E0061006D006500" +
            "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF",
            "v2:odsYpQUn6TNWVjTnjA4tZhqmRguwB6Z4W7vhsu3bkz8=");
    }

    [Fact]
    [ReplaceCulture("fr-FR", "es-ES")]
    public void GenerateKey_EncodesAllDistributedVaryByOptions()
    {
        var cacheTagHelper = new DistributedCacheTagHelper(
            Mock.Of<IDistributedCacheTagHelperService>(),
            new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            Name = "some-name",
            VaryBy = "",
            VaryByCookie = "c",
            VaryByHeader = "x",
            VaryByQuery = "a,b",
            VaryByRoute = " , ",
            VaryByUser = true,
            VaryByCulture = true,
        };
        var request = cacheTagHelper.ViewContext.HttpContext.Request;
        request.Headers.Cookie = "c=cookie";
        request.Headers["x"] = new StringValues(["one", "two"]);
        request.QueryString = new QueryString("?a=%C3%A9%7C%7C(");

        AssertFormatVector(new CacheTagKey(cacheTagHelper),
            "02" +
            "190000004400690073007400720069006200750074006500640043006100630068006500540061006700480065006C00700065007200" +
            "0900000073006F006D0065002D006E0061006D006500" +
            "00000000" +
            "010000000100000063000600000063006F006F006B0069006500" +
            "01000000010000007800070000006F006E0065002C00740077006F00" +
            "0200000001000000610004000000E9007C007C00280001000000620000000000" +
            "00000000" +
            "0900000041006E006F006E0079006D006F0075007300FFFFFFFF" +
            "05000000660072002D004600520005000000660072002D0046005200" +
            "05000000650073002D004500530005000000650073002D0045005300",
            "v2:ewha24bMzKXpsvfE1FqKb3KbbrTnvhLlkzZSBz6ma4E=");
    }

    [Fact]
    public void GenerateKey_DistinguishesUnpairedSurrogates()
    {
        var cacheTagHelper = new DistributedCacheTagHelper(
            Mock.Of<IDistributedCacheTagHelperService>(),
            new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            Name = "fragment",
            VaryBy = "\uD800",
        };
        var firstKey = new CacheTagKey(cacheTagHelper);
        cacheTagHelper.VaryBy = "\uD801";
        var secondKey = new CacheTagKey(cacheTagHelper);

        Assert.NotEqual(firstKey.GenerateKey(), secondKey.GenerateKey());
        Assert.NotEqual(firstKey.GenerateHashedKey(), secondKey.GenerateHashedKey());
    }

    [Fact]
    public void GenerateKey_UsesCultureComparisonIdentity()
    {
        var cacheTagHelper = new DistributedCacheTagHelper(
            Mock.Of<IDistributedCacheTagHelperService>(),
            new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            Name = "fragment",
            VaryByCulture = true,
        };

        CacheTagKey firstKey;
        using (new CultureReplacer(CultureInfo.GetCultureInfo("fr-FR"), CultureInfo.InvariantCulture))
        {
            firstKey = new CacheTagKey(cacheTagHelper);
        }

        CacheTagKey secondKey;
        using (new CultureReplacer(CultureInfo.GetCultureInfo("fr-FR", "en-US"), CultureInfo.InvariantCulture))
        {
            secondKey = new CacheTagKey(cacheTagHelper);
        }

        Assert.NotEqual(firstKey, secondKey);
        Assert.NotEqual(firstKey.GenerateKey(), secondKey.GenerateKey());
    }

    [Fact]
    public void GenerateKey_DoesNotIncludeExpiration()
    {
        var cacheTagHelper = new DistributedCacheTagHelper(
            Mock.Of<IDistributedCacheTagHelperService>(),
            new HtmlTestEncoder())
        {
            ViewContext = GetViewContext(),
            Name = "fragment",
            ExpiresAfter = TimeSpan.FromMinutes(1),
        };
        var firstKey = new CacheTagKey(cacheTagHelper);
        cacheTagHelper.ExpiresAfter = TimeSpan.FromMinutes(2);
        var secondKey = new CacheTagKey(cacheTagHelper);

        Assert.NotEqual(firstKey, secondKey);
        Assert.Equal(firstKey.GenerateKey(), secondKey.GenerateKey());
        Assert.Equal(firstKey.GenerateHashedKey(), secondKey.GenerateHashedKey());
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
        AssertKey(key, varyBy: varyBy);
    }

    [Theory]
    [InlineData("Cookie0", new[] { "Cookie0", "Cookie0Value" })]
    [InlineData("Cookie0,Cookie1", new[] { "Cookie0", "Cookie0Value", "Cookie1", "Cookie1Value" })]
    [InlineData("Cookie0, Cookie1", new[] { "Cookie0", "Cookie0Value", "Cookie1", "Cookie1Value" })]
    [InlineData("   Cookie0,   ,   Cookie1   ", new[] { "Cookie0", "Cookie0Value", "Cookie1", "Cookie1Value" })]
    [InlineData(",Cookie0,,Cookie1,", new[] { "Cookie0", "Cookie0Value", "Cookie1", "Cookie1Value" })]
    public void GenerateKey_UsesVaryByCookieName(string varyByCookie, string[] expected)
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
        AssertKey(key, cookies: expected);
    }

    [Theory]
    [InlineData("Accept-Language", new[] { "Accept-Language", "en-us;charset=utf8" })]
    [InlineData("X-CustomHeader,Accept-Encoding, NotAvailable",
        new[] { "X-CustomHeader", "Header-Value", "Accept-Encoding", "utf8", "NotAvailable", "" })]
    [InlineData("X-CustomHeader,  , Accept-Encoding, NotAvailable",
        new[] { "X-CustomHeader", "Header-Value", "Accept-Encoding", "utf8", "NotAvailable", "" })]
    public void GenerateKey_UsesVaryByHeader(string varyByHeader, string[] expected)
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
        AssertKey(key, headers: expected);
    }

    [Theory]
    [InlineData("category", new[] { "category", "cats" })]
    [InlineData("Category,SortOrder,SortOption",
        new[] { "Category", "cats", "SortOrder", "", "SortOption", "Adorability" })]
    [InlineData("Category,  SortOrder, SortOption,  ",
        new[] { "Category", "cats", "SortOrder", "", "SortOption", "Adorability" })]
    public void GenerateKey_UsesVaryByQuery(string varyByQuery, string[] expected)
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
        AssertKey(key, queries: expected);
    }

    [Theory]
    [InlineData("id", new[] { "id", "4" })]
    [InlineData("Category,,Id,OptionRouteValue",
        new[] { "Category", "MyCategory", "Id", "4", "OptionRouteValue", "" })]
    [InlineData(" Category,  , Id,   OptionRouteValue,   ",
        new[] { "Category", "MyCategory", "Id", "4", "OptionRouteValue", "" })]
    public void GenerateKey_UsesVaryByRoute(string varyByRoute, string[] expected)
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
        AssertKey(key, routeValues: expected);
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
        AssertKey(key, routeValues: ["Category", "10/31/2018 07:37:38 -07:00"]);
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
        AssertKey(key, userKind: "Anonymous");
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
        AssertKey(key, userKind: "Identifier", userIdentifier: "wKNzuxHuw8whTcbXNGFvkB/QW/8LQlUWLEgkQsd03Oc=");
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
    public void GenerateKey_VaryByUser_DoesNotCollideWithLegacyUserNames(bool distributed)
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
        var prefix = distributed ? "DistributedCacheTagHelper" : "CacheTagHelper";

        Assert.NotEqual($"{prefix}||testid||VaryByUser||NoIdentifier", anonymousKey);
        Assert.NotEqual(
            $"{prefix}||testid||VaryByUser||Identifier||wKNzuxHuw8whTcbXNGFvkB/QW/8LQlUWLEgkQsd03Oc=",
            identifiedKey);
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
        AssertKey(key, culture: "fr-FR", uiCulture: "es-ES");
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
        AssertKey(key, varyBy: "custom-value", headers: ["content-type", "text/html"],
            userKind: "Identifier", userIdentifier: "g6GQB/k6nAau9yZ+aDyvA4dEZMh2bWNoHaiB9tLmcfM=");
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
        AssertKey(key, varyBy: "custom-value", headers: ["content-type", "text/html"], culture: "zh", uiCulture: "zh-Hans");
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

    private static void AssertFormatVector(CacheTagKey key, string expectedHex, string expectedHash)
    {
        Assert.Equal("v2:" + Convert.ToBase64String(Convert.FromHexString(expectedHex)), key.GenerateKey());
        Assert.Equal(expectedHash, key.GenerateHashedKey());
    }

    private static void AssertKey(
        string key,
        string name = "testid",
        string varyBy = null,
        string[] cookies = null,
        string[] headers = null,
        string[] queries = null,
        string[] routeValues = null,
        string userKind = null,
        string userIdentifier = null,
        string culture = null,
        string uiCulture = null)
    {
        Assert.StartsWith("v2:", key);
        using var reader = new BinaryReader(new MemoryStream(Convert.FromBase64String(key[3..])));
        Assert.Equal(2, reader.ReadByte());
        Assert.Equal("CacheTagHelper", ReadString());
        Assert.Equal(name, ReadString());
        Assert.Equal(varyBy, ReadString());
        AssertCollection(cookies);
        AssertCollection(headers);
        AssertCollection(queries);
        AssertCollection(routeValues);
        Assert.Equal(userKind, ReadString());
        Assert.Equal(userIdentifier, ReadString());
        Assert.Equal(culture, ReadString());
        Assert.Equal(culture, ReadString());
        Assert.Equal(uiCulture, ReadString());
        Assert.Equal(uiCulture, ReadString());
        Assert.Equal(reader.BaseStream.Length, reader.BaseStream.Position);

        string ReadString()
        {
            var length = reader.ReadInt32();
            if (length == -1)
            {
                return null;
            }

            var characters = new char[length];
            for (var i = 0; i < length; i++)
            {
                characters[i] = (char)reader.ReadUInt16();
            }

            return new string(characters);
        }

        void AssertCollection(string[] expectedFields)
        {
            Assert.Equal(expectedFields is null ? -1 : expectedFields.Length / 2, reader.ReadInt32());
            if (expectedFields is not null)
            {
                foreach (var field in expectedFields)
                {
                    Assert.Equal(field, ReadString());
                }
            }
        }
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
