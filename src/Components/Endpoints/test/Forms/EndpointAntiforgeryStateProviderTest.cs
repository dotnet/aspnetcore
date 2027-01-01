// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Components.Endpoints.Forms;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Moq;

namespace Microsoft.AspNetCore.Components.Endpoints.Tests.Forms;

public class EndpointAntiforgeryStateProviderTest
{
    [Fact]
    public void GetAntiforgeryToken_ReturnsNull_WhenAntiforgeryMiddlewareDidNotRun()
    {
        var antiforgery = new Mock<IAntiforgery>(MockBehavior.Strict);
        var provider = new EndpointAntiforgeryStateProvider(antiforgery.Object);

        var context = new DefaultHttpContext();
        provider.SetRequestContext(context);

        var token = provider.GetAntiforgeryToken();

        Assert.Null(token);
        antiforgery.VerifyNoOtherCalls();
    }

    [Fact]
    public void GetAntiforgeryToken_MintsToken_WhenAntiforgeryMiddlewareRan()
    {
        var antiforgery = new Mock<IAntiforgery>(MockBehavior.Strict);
        antiforgery
            .Setup(a => a.GetAndStoreTokens(It.IsAny<HttpContext>()))
            .Returns(new AntiforgeryTokenSet("request-token", "cookie-token", "__RequestVerificationToken", null));

        var provider = new EndpointAntiforgeryStateProvider(antiforgery.Object);

        var context = new DefaultHttpContext();
        context.Items[MiddlewareInvokedKeys.Antiforgery] = MiddlewareInvokedKeys.Sentinel;
        provider.SetRequestContext(context);

        var token = provider.GetAntiforgeryToken();

        Assert.NotNull(token);
        Assert.Equal("request-token", token!.Value);
        Assert.Equal("__RequestVerificationToken", token.FormFieldName);
        antiforgery.Verify(a => a.GetAndStoreTokens(context), Times.Once);
    }

    [Fact]
    public void DisableTokenGeneration_PreventsTokenMinting_EvenIfAntiforgeryMiddlewareRan()
    {
        var antiforgery = new Mock<IAntiforgery>(MockBehavior.Strict);
        var provider = new EndpointAntiforgeryStateProvider(antiforgery.Object);

        var context = new DefaultHttpContext();
        context.Items[MiddlewareInvokedKeys.Antiforgery] = MiddlewareInvokedKeys.Sentinel;
        provider.SetRequestContext(context);
        provider.DisableTokenGeneration();

        var token = provider.GetAntiforgeryToken();

        Assert.Null(token);
        antiforgery.VerifyNoOtherCalls();
    }

    [Fact]
    public void PersistingState_PreparesTokenForActivationWithoutAnSsrForm()
    {
        var antiforgery = new Mock<IAntiforgery>(MockBehavior.Strict);
        antiforgery.Setup(a => a.GetAndStoreTokens(It.IsAny<HttpContext>()))
            .Returns(new AntiforgeryTokenSet("request-token", "cookie-token", "field", null));
        var provider = new EndpointAntiforgeryStateProvider(antiforgery.Object);
        var context = new DefaultHttpContext();
        context.Items[MiddlewareInvokedKeys.Antiforgery] = MiddlewareInvokedKeys.Sentinel;
        provider.SetRequestContext(context);

        var token = provider.CurrentToken;

        Assert.Equal("request-token", token?.Value);
        antiforgery.Verify(a => a.GetAndStoreTokens(context), Times.Once);
        antiforgery.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("new-cookie")]
    public void PersistingCrossSiteGetState_ReusesCookieWithoutReplacingIt(string newCookieToken)
    {
        var antiforgery = new Mock<IAntiforgery>(MockBehavior.Strict);
        antiforgery.Setup(a => a.GetTokens(It.IsAny<HttpContext>()))
            .Returns(new AntiforgeryTokenSet("request-token", newCookieToken, "field", null));
        var provider = new EndpointAntiforgeryStateProvider(antiforgery.Object);
        var context = CreateCrossSiteGetContext();
        provider.SetRequestContext(context);

        var token = provider.CurrentToken;

        Assert.Equal(newCookieToken is null ? "request-token" : null, token?.Value);
        antiforgery.Verify(a => a.GetTokens(context), Times.Once);
        antiforgery.VerifyNoOtherCalls();
    }

    [Fact]
    public void CrossSiteGetForm_IssuesCookieBeforeResponseStarts()
    {
        var antiforgery = new Mock<IAntiforgery>(MockBehavior.Strict);
        antiforgery.Setup(a => a.GetAndStoreTokens(It.IsAny<HttpContext>()))
            .Returns(new AntiforgeryTokenSet("request-token", "new-cookie", "field", null));
        var provider = new EndpointAntiforgeryStateProvider(antiforgery.Object);
        var context = CreateCrossSiteGetContext();
        provider.SetRequestContext(context);

        var token = provider.GetAntiforgeryToken();

        Assert.Equal("request-token", token?.Value);
        antiforgery.Verify(a => a.GetAndStoreTokens(context), Times.Once);
        antiforgery.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "request-token")]
    public void AfterResponseStarts_ReturnsTokenUnlessCrossSiteGetNeedsNewCookie(bool crossSite, string expectedToken)
    {
        var antiforgery = new Mock<IAntiforgery>(MockBehavior.Strict);
        antiforgery.Setup(a => a.GetTokens(It.IsAny<HttpContext>()))
            .Returns(new AntiforgeryTokenSet("request-token", "cookie-token", "field", null));
        var provider = new EndpointAntiforgeryStateProvider(antiforgery.Object);
        var context = crossSite ? CreateCrossSiteGetContext() : new DefaultHttpContext();
        context.Items[MiddlewareInvokedKeys.Antiforgery] = MiddlewareInvokedKeys.Sentinel;
        var response = new Mock<IHttpResponseFeature>();
        response.SetupGet(feature => feature.HasStarted).Returns(true);
        context.Features.Set(response.Object);
        provider.SetRequestContext(context);

        var token = provider.GetAntiforgeryToken();

        Assert.Equal(expectedToken, token?.Value);
        antiforgery.Verify(a => a.GetTokens(context), Times.Once);
        antiforgery.VerifyNoOtherCalls();
    }

    private static DefaultHttpContext CreateCrossSiteGetContext()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.Headers["Sec-Fetch-Site"] = "cross-site";
        context.Items[MiddlewareInvokedKeys.Antiforgery] = MiddlewareInvokedKeys.Sentinel;
        return context;
    }
}
