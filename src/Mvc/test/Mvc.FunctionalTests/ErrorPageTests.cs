// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.InternalTesting;
using Xunit.Abstractions;
using System.Reflection;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Microsoft.AspNetCore.Mvc.FunctionalTests;

/// <summary>
/// Functional tests for error reporting by diagnostic middleware.
/// </summary>
public class ErrorPageTests : LoggedTest
{
    protected override void Initialize(TestContext context, MethodInfo methodInfo, object[] testMethodArguments, ITestOutputHelper testOutputHelper)
    {
        base.Initialize(context, methodInfo, testMethodArguments, testOutputHelper);
        Factory = new MvcTestFixture<ErrorPageMiddlewareWebSite.Startup>(LoggerFactory)
            .WithWebHostBuilder(b => b.UseStartup<ErrorPageMiddlewareWebSite.Startup>());
        Client = Factory.CreateDefaultClient();
        Client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
    }

    public override void Dispose()
    {
        Factory.Dispose();
        base.Dispose();
    }

    public WebApplicationFactory<ErrorPageMiddlewareWebSite.Startup> Factory { get; private set; }
    public HttpClient Client { get; private set; }

    [Fact]
    public async Task RuntimeErrorAreListedByErrorPageMiddleware()
    {
        // Arrange
        var expectedMessage = HtmlEncoder.Default.Encode("throw new Exception(\"Error from view\");");
        var expectedMediaType = MediaTypeHeaderValue.Parse("text/html; charset=utf-8");

        // Act
        var response = await Client.GetAsync("http://localhost/RuntimeError");

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(expectedMediaType, response.Content.Headers.ContentType);
        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("RuntimeError.cshtml", content);
        Assert.Contains(expectedMessage, content);
    }

    [Fact]
    public async Task LoaderExceptionsFromReflectionTypeLoadExceptionsAreListed()
    {
        // Arrange
        var expectedMessage = "Custom Loader Exception.";
        var expectedMediaType = MediaTypeHeaderValue.Parse("text/html; charset=utf-8");

        // Act
        var response = await Client.GetAsync("http://localhost/LoaderException");

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(expectedMediaType, response.Content.Headers.ContentType);
        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("Loader Exceptions:", content);
        Assert.Contains(expectedMessage, content);
    }

    [Fact]
    public async Task AggregateException_FlattensInnerExceptions()
    {
        // Arrange
        var aggregateException = "AggregateException: One or more errors occurred.";
        var nullReferenceException = "NullReferenceException: Foo cannot be null";
        var indexOutOfRangeException = "IndexOutOfRangeException: Index is out of range";

        // Act
        var response = await Client.GetAsync("http://localhost/AggregateException");
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Contains(aggregateException, content);
        Assert.Contains(nullReferenceException, content);
        Assert.Contains(indexOutOfRangeException, content);
    }
}
