// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net;
using System.Net.Http;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class TestSessionForwardingHandlerTests
{
    [Theory]
    [InlineData("http://localhost:5000/api")]
    [InlineData("http://127.0.0.1:5000/api")]
    [InlineData("http://[::1]:5000/api")]
    public async Task AddsTheTestsSessionToRequestsToThisMachine(string url)
    {
        var request = await SendAsync(url, session: "test-session");

        Assert.Equal("test-session", Assert.Single(request.Headers.GetValues(TestSessionContext.SessionHeader)));
    }

    [Fact]
    public async Task DoesNotAddTheSessionToRequestsToOtherHosts()
    {
        var request = await SendAsync("https://example.com/api", session: "test-session");

        Assert.False(request.Headers.Contains(TestSessionContext.SessionHeader));
    }

    [Fact]
    public async Task DoesNotAddASessionWithoutATest()
    {
        var request = await SendAsync("http://localhost:5000/api", session: null);

        Assert.False(request.Headers.Contains(TestSessionContext.SessionHeader));
    }

    [Fact]
    public async Task KeepsASessionThatTheRequestHas()
    {
        var request = await SendAsync("http://localhost:5000/api", session: "test-session", existingSession: "other-session");

        Assert.Equal("other-session", Assert.Single(request.Headers.GetValues(TestSessionContext.SessionHeader)));
    }

    private static async Task<HttpRequestMessage> SendAsync(string url, string session, string existingSession = null)
    {
        var inner = new CapturingHandler();
        using var invoker = new HttpMessageInvoker(new TestSessionForwardingHandler { InnerHandler = inner });
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (existingSession is not null)
        {
            request.Headers.Add(TestSessionContext.SessionHeader, existingSession);
        }

        TestSessionContext.CurrentSession = session;
        try
        {
            using var response = await invoker.SendAsync(request, TestContext.Current.CancellationToken);
        }
        finally
        {
            TestSessionContext.CurrentSession = null;
        }

        return inner.Request;
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public HttpRequestMessage Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }
}
