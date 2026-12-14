// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// The Server render mode adds a <c>frame-ancestors</c> Content-Security-Policy to its pages when WebSocket compression is
/// on, by default or through the accept context callback, so the policy decides whether a page can embed the app (the
/// Selenium suite's WebSocketCompressionTests).
/// </summary>
[TestClass]
[RequiresCircuit]
[DependsOnConfiguration(ConfigurationDimensions.Interactivity | ConfigurationDimensions.Prerendering)]
public partial class WebSocketCompressionTest : ScenarioTest
{
    private const string IFramePage = "websocket-compression/iframe";

    [TestMethod]
    [DataRow(WebSocketCompressionAttribute.Default, "'self'")]
    [DataRow(WebSocketCompressionAttribute.CallbackEnablesCompression, "'self'")]
    [DataRow(WebSocketCompressionAttribute.CompressionDisabled, null)]
    [WebSocketCompression(FromParameter = "compressionCase")]
    public async Task EmbeddingServerAppInsideIframe_Works(string compressionCase, string? expectedPolicy)
    {
        var response = await Page.GotoAsync(IFramePage);

        await Expect(Page.FrameLocator("iframe").Locator("#inside-iframe")).ToBeVisibleAsync();
        CollectionAssert.AreEqual(
            expectedPolicy is null ? Array.Empty<string>() : new[] { $"frame-ancestors {expectedPolicy}" },
            await GetContentSecurityPoliciesAsync(response!));
    }

    // The policy joins the page's own Content-Security-Policy header.
    [TestMethod]
    [DataRow(WebSocketCompressionAttribute.Default, "'self'")]
    [DataRow(WebSocketCompressionAttribute.CallbackEnablesCompression, "'self'")]
    [DataRow(WebSocketCompressionAttribute.CompressionDisabled, null)]
    [WebSocketCompression(FromParameter = "compressionCase")]
    public async Task EmbeddingServerAppInsideIframe_WorksWithMultipleCspHeaders(string compressionCase, string? expectedPolicy)
    {
        var response = await Page.GotoAsync($"{IFramePage}?add-csp");

        await Expect(Page.FrameLocator("iframe").Locator("#inside-iframe")).ToBeVisibleAsync();
        string[] expected = expectedPolicy is null
            ? ["script-src 'self' 'unsafe-inline'"]
            : ["script-src 'self' 'unsafe-inline'", $"frame-ancestors {expectedPolicy}"];
        CollectionAssert.AreEqual(expected, await GetContentSecurityPoliciesAsync(response!));
    }

    [TestMethod]
    [DataRow(WebSocketCompressionAttribute.NoneAncestor)]
    [DataRow(WebSocketCompressionAttribute.NoneAncestorWithCallback)]
    [WebSocketCompression(FromParameter = "compressionCase")]
    public async Task EmbeddingServerAppInsideIframe_WithCompressionEnabled_Fails(string compressionCase)
    {
        await BrowserConsole.RunAndWaitForErrorAsync(
            () => Page.GotoAsync(IFramePage),
            "violates the following Content Security Policy directive: \"frame-ancestors 'none'\"");

        await Expect(Page.FrameLocator("iframe").Locator("#inside-iframe")).ToHaveCountAsync(0);
    }

    private static async Task<string[]> GetContentSecurityPoliciesAsync(IResponse response)
        => (await response.HeadersArrayAsync())
            .Where(header => string.Equals(header.Name, "Content-Security-Policy", StringComparison.OrdinalIgnoreCase))
            .Select(header => header.Value)
            .ToArray();
}
