// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net;
using System.Net.Http;
using System.Reflection;
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit.Abstractions;

namespace Microsoft.AspNetCore.Mvc.FunctionalTests;

// These tests test razor caching which is affected if the site is built by another test class
// Use a named Collection to avoid the test classes running in parallel
[Collection("RazorBuildWebSite")]
public class RazorBuildTest : LoggedTest
{
    protected override void Initialize(TestContext context, MethodInfo methodInfo, object[] testMethodArguments, ITestOutputHelper testOutputHelper)
    {
        base.Initialize(context, methodInfo, testMethodArguments, testOutputHelper);
        Factory = new MvcTestFixture<RazorBuildWebSite.Startup>(LoggerFactory);
        Client = Factory.CreateDefaultClient();
    }

    public override void Dispose()
    {
        Factory.Dispose();
        base.Dispose();
    }

    public WebApplicationFactory<RazorBuildWebSite.Startup> Factory { get; private set; }
    public HttpClient Client { get; private set; }

    [Fact]
    public async Task RzcViewsArePreferredToPrecompiledViews()
    {
        // Verifies that when two views have the same paths, the one compiled using rzc is preferred to the one from Precompilation.
        // Act
        var response = await Client.GetAsync("http://localhost/Common/View");
        var responseBody = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Hello from buildtime-compiled rzc view!", responseBody.Trim());
        [Fact]
        public async Task BuildTimeCompilation_WithFallbackPage_Works()
        {
            var response = await Client.GetAsync("Fallback");

            await response.AssertStatusCodeAsync(HttpStatusCode.OK);
            var responseBody = await response.Content.ReadAsStringAsync();
            Assert.Equal("Hello from fallback page!", responseBody.Trim());
        }

        [Theory]
        [InlineData("/Rzc/Page", "Hello from build-time compiled page!")]
        [InlineData("/Rzc/View", "Hello from build-time compiled view!")]
        public async Task LocalRazorFiles_AreCompiledAtBuildTime(string path, string expected)
        {
            var response = await Client.GetAsync(path);

            await response.AssertStatusCodeAsync(HttpStatusCode.OK);
            var responseBody = await response.Content.ReadAsStringAsync();
            Assert.Equal(expected, responseBody.Trim());
        }
    }

}
