// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Net.Http.Headers;

namespace Microsoft.AspNetCore.Http.HttpResults;

public class FileResultHelperIfRangeTests
{
    private static readonly DateTimeOffset LastModified = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, true)]
    [InlineData(-1, false)]
    [InlineData(1, false)]
    public void IfRangeValid_DateMustMatchLastModifiedExactly(int offsetInDays, bool expected)
    {
        // Arrange
        var httpRequestHeaders = new DefaultHttpContext().Request.GetTypedHeaders();
        httpRequestHeaders.IfRange = new RangeConditionHeaderValue(LastModified.AddDays(offsetInDays));

        // Act
        var result = FileResultHelper.IfRangeValid(httpRequestHeaders, LastModified, etag: null, NullLogger.Instance);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public void IfRangeValid_DateWithoutLastModified_IgnoresRange()
    {
        // Arrange
        var httpRequestHeaders = new DefaultHttpContext().Request.GetTypedHeaders();
        httpRequestHeaders.IfRange = new RangeConditionHeaderValue(LastModified);

        // Act
        var result = FileResultHelper.IfRangeValid(httpRequestHeaders, lastModified: null, new EntityTagHeaderValue("\"Etag\""), NullLogger.Instance);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void IfRangeValid_ETagWithoutCurrentETag_IgnoresRange()
    {
        // Arrange
        var httpRequestHeaders = new DefaultHttpContext().Request.GetTypedHeaders();
        httpRequestHeaders.IfRange = new RangeConditionHeaderValue(new EntityTagHeaderValue("\"Etag\""));

        // Act
        var result = FileResultHelper.IfRangeValid(httpRequestHeaders, LastModified, etag: null, NullLogger.Instance);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void IfRangeValid_NoIfRangeHeader_ProcessesRange()
    {
        // Arrange
        var httpRequestHeaders = new DefaultHttpContext().Request.GetTypedHeaders();

        // Act
        var result = FileResultHelper.IfRangeValid(httpRequestHeaders, lastModified: null, etag: null, NullLogger.Instance);

        // Assert
        Assert.True(result);
    }

    [Theory]
    [InlineData(0, StatusCodes.Status206PartialContent)]
    [InlineData(1, StatusCodes.Status200OK)]
    [InlineData(-1, StatusCodes.Status200OK)]
    public async Task FileContentHttpResult_IfRangeDate_OnlyExactMatchProcessesRange(int offsetInDays, int expectedStatusCode)
    {
        // Arrange
        var httpContext = new DefaultHttpContext();
        httpContext.RequestServices = new ServiceCollection()
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddSingleton<ILoggerFactory, NullLoggerFactory>()
            .BuildServiceProvider();
        httpContext.Request.Method = HttpMethods.Get;
        httpContext.Response.Body = new MemoryStream();
        var requestHeaders = httpContext.Request.GetTypedHeaders();
        requestHeaders.Range = new RangeHeaderValue(0, 4);
        requestHeaders.IfRange = new RangeConditionHeaderValue(LastModified.AddDays(offsetInDays));
        var result = new FileContentHttpResult("0123456789abcdefghij"u8.ToArray(), "text/plain")
        {
            LastModified = LastModified,
            EnableRangeProcessing = true,
        };

        // Act
        await result.ExecuteAsync(httpContext);

        // Assert
        Assert.Equal(expectedStatusCode, httpContext.Response.StatusCode);
        httpContext.Response.Body.Seek(0, SeekOrigin.Begin);
        var body = await new StreamReader(httpContext.Response.Body).ReadToEndAsync();
        Assert.Equal(expectedStatusCode == StatusCodes.Status206PartialContent ? "01234" : "0123456789abcdefghij", body);
    }

    [Fact]
    public async Task FileContentHttpResult_IfRangeETag_WithoutResultETag_ServesFullContent()
    {
        // Arrange
        var httpContext = new DefaultHttpContext();
        httpContext.RequestServices = new ServiceCollection()
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddSingleton<ILoggerFactory, NullLoggerFactory>()
            .BuildServiceProvider();
        httpContext.Request.Method = HttpMethods.Get;
        httpContext.Response.Body = new MemoryStream();
        var requestHeaders = httpContext.Request.GetTypedHeaders();
        requestHeaders.Range = new RangeHeaderValue(0, 4);
        requestHeaders.IfRange = new RangeConditionHeaderValue(new EntityTagHeaderValue("\"some-etag\""));
        var result = new FileContentHttpResult("0123456789abcdefghij"u8.ToArray(), "text/plain")
        {
            EnableRangeProcessing = true,
        };

        // Act
        await result.ExecuteAsync(httpContext);

        // Assert
        Assert.Equal(StatusCodes.Status200OK, httpContext.Response.StatusCode);
        httpContext.Response.Body.Seek(0, SeekOrigin.Begin);
        Assert.Equal("0123456789abcdefghij", await new StreamReader(httpContext.Response.Body).ReadToEndAsync());
    }
}
