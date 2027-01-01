// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

// Registers TestSessionForwardingFilter in apps that use IHttpClientFactory. Only those apps have Microsoft.Extensions.Http,
// so code that runs in every app checks with IsUsedBy, which names no type of that assembly, before it calls AddTo.
internal static class TestSessionForwarding
{
    internal static bool IsUsedBy(IServiceCollection services)
        => services.Any(descriptor => descriptor.ServiceType.FullName == "System.Net.Http.IHttpClientFactory");

    // Not inlined, so the runtime loads Microsoft.Extensions.Http only when the method runs.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void AddTo(IServiceCollection services)
        => services.TryAddEnumerable(ServiceDescriptor.Singleton<IHttpMessageHandlerBuilderFilter, TestSessionForwardingFilter>());
}

// Adds the test's session to the requests that the app sends with IHttpClientFactory clients to apps on this machine,
// such as its backend API. The other app then attributes the work and the log entries of those requests to the test,
// so the test can hold that app's code (ServerLock) and fails on its errors. Requests to other hosts never get it.
// The handler is the client's last, so it sees the address that the request goes to after the client's other handlers
// have changed it, such as service discovery, which resolves a name like http://apiservice to the API's address.
internal sealed class TestSessionForwardingFilter : IHttpMessageHandlerBuilderFilter
{
    public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next)
        => builder =>
        {
            next(builder);
            builder.AdditionalHandlers.Add(new TestSessionForwardingHandler());
        };
}

internal sealed class TestSessionForwardingHandler : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        AddSession(request, TestSessionContext.CurrentSession);
        return base.SendAsync(request, cancellationToken);
    }

    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        AddSession(request, TestSessionContext.CurrentSession);
        return base.Send(request, cancellationToken);
    }

    internal static void AddSession(HttpRequestMessage request, string? session)
    {
        if (session is not null &&
            request.RequestUri is { IsAbsoluteUri: true, IsLoopback: true } &&
            !request.Headers.Contains(TestSessionContext.SessionHeader))
        {
            request.Headers.Add(TestSessionContext.SessionHeader, session);
        }
    }
}
