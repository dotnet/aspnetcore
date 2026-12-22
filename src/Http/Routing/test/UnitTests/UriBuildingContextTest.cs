// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Extensions.WebEncoders.Testing;

namespace Microsoft.AspNetCore.Routing;

public class UriBuildingContextTest
{
    [Fact]
    public void EncodeValue_EncodesEntireValue_WhenEncodeSlashes_IsFalse()
    {
        // Arrange
        var urlTestEncoder = new UrlTestEncoder();
        var value = "a/b b1/c";
        var expected = "/UrlEncode[[a/b b1/c]]";
        var uriBuilldingContext = new UriBuildingContext(urlTestEncoder);

        // Act
        uriBuilldingContext.EncodeValue(value, 0, value.Length, encodeSlashes: true);

        // Assert
        Assert.Equal(expected, uriBuilldingContext.ToString());
    }

    [Fact]
    public void EncodeValue_EncodesOnlySlashes_WhenEncodeSlashes_IsFalse()
    {
        // Arrange
        var urlTestEncoder = new UrlTestEncoder();
        var value = "a/b b1/c";
        var expected = "/UrlEncode[[a]]/UrlEncode[[b b1]]/UrlEncode[[c]]";
        var uriBuilldingContext = new UriBuildingContext(urlTestEncoder);

        // Act
        uriBuilldingContext.EncodeValue(value, 0, value.Length, encodeSlashes: false);

        // Assert
        Assert.Equal(expected, uriBuilldingContext.ToString());
    }

    [Theory]
    [InlineData("a/b b1/c", 0, 2, "/UrlEncode[[a]]/")]
    [InlineData("a/b b1/c", 3, 4, "/UrlEncode[[ b1]]/")]
    [InlineData("a/b b1/c", 3, 5, "/UrlEncode[[ b1]]/UrlEncode[[c]]")]
    [InlineData("a/b b1/c/", 8, 1, "/")]
    [InlineData("/", 0, 1, "/")]
    [InlineData("/a", 0, 2, "/UrlEncode[[a]]")]
    [InlineData("a", 0, 1, "/UrlEncode[[a]]")]
    [InlineData("a/", 0, 2, "/UrlEncode[[a]]/")]
    [InlineData("//segment/rest", 0, 14, "/%2FUrlEncode[[segment]]/UrlEncode[[rest]]")]
    [InlineData("//", 0, 2, "/%2F")]
    public void EncodeValue_EncodesOnlySlashes_WithinSubsegment_WhenEncodeSlashes_IsFalse(
        string value,
        int startIndex,
        int characterCount,
        string expected)
    {
        // Arrange
        var urlTestEncoder = new UrlTestEncoder();
        var uriBuilldingContext = new UriBuildingContext(urlTestEncoder);

        // Act
        uriBuilldingContext.EncodeValue(value, startIndex, characterCount, encodeSlashes: false);

        // Assert
        Assert.Equal(expected, uriBuilldingContext.ToString());
    }

    [Theory]
    [InlineData("//segment/rest", false, "/%2FUrlEncode[[segment]]/UrlEncode[[rest]]")]
    [InlineData("//segment/rest", true, "/%2FUrlEncode[[segment/rest]]")]
    [InlineData("///segment", false, "/%2F/UrlEncode[[segment]]")]
    [InlineData("//", false, "/%2F")]
    [InlineData("/segment/rest", false, "/UrlEncode[[segment]]/UrlEncode[[rest]]")]
    public void Accept_ValueWithDoubleLeadingSlash_EncodesSecondSlash(string value, bool encodeSlashes, string expected)
    {
        // Arrange
        var urlTestEncoder = new UrlTestEncoder();
        var uriBuilldingContext = new UriBuildingContext(urlTestEncoder);

        // Act
        uriBuilldingContext.Accept(value, encodeSlashes);

        // Assert
        Assert.Equal(expected, uriBuilldingContext.ToString());
        Assert.Equal(expected, uriBuilldingContext.ToPathString().Value);
    }

    [Theory]
    [InlineData("/Author", false, false, "/UrlEncode[[Author]]")]
    [InlineData("/Author", false, true, "/UrlEncode[[Author]]")]
    [InlineData("/Author", true, false, "/UrlEncode[[Author]]/")]
    [InlineData("/Author", true, true, "/UrlEncode[[Author]]/")]
    [InlineData("/Author/", false, false, "/UrlEncode[[Author]]/")]
    [InlineData("/Author/", false, true, "/UrlEncode[[Author/]]")]
    [InlineData("/Author/", true, false, "/UrlEncode[[Author]]/")]
    [InlineData("/Author/", true, true, "/UrlEncode[[Author/]]/")]
    [InlineData("Author", false, false, "/UrlEncode[[Author]]")]
    [InlineData("Author", false, true, "/UrlEncode[[Author]]")]
    [InlineData("Author", true, false, "/UrlEncode[[Author]]/")]
    [InlineData("Author", true, true, "/UrlEncode[[Author]]/")]
    [InlineData("", false, false, "")]
    [InlineData("", false, true, "")]
    [InlineData("", true, false, "")]
    [InlineData("", true, true, "")]
    [InlineData("//segment/rest", false, false, "/%2FUrlEncode[[segment]]/UrlEncode[[rest]]")]
    [InlineData("//segment/rest", false, true, "/%2FUrlEncode[[segment/rest]]")]
    [InlineData("//segment/rest", true, false, "/%2FUrlEncode[[segment]]/UrlEncode[[rest]]/")]
    [InlineData("//", false, false, "/%2F")]
    [InlineData("///segment", false, false, "/%2F/UrlEncode[[segment]]")]
    public void ToPathString(string url, bool appendTrailingSlash, bool encodeSlashes, string expected)
    {
        // Arrange
        var urlTestEncoder = new UrlTestEncoder();
        var uriBuilldingContext = new UriBuildingContext(urlTestEncoder);
        uriBuilldingContext.AppendTrailingSlash = appendTrailingSlash;

        // Act
        uriBuilldingContext.Accept(url, encodeSlashes);

        // Assert
        Assert.Equal(expected, uriBuilldingContext.ToPathString().Value);
    }
}
