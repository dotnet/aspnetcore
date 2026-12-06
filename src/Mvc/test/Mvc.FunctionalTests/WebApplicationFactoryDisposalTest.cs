// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;

namespace Microsoft.AspNetCore.Mvc.FunctionalTests;

public class WebApplicationFactoryDisposalTest
{
    [Fact]
    public async Task FailedChildDisposal_StaysTracked_AndParentRetriesIt()
    {
        var parent = new ThrowingFactory();
        var child = (ThrowingFactory)parent.WithWebHostBuilder(_ => { });
        _ = child.Server; // forces the host to be created
        child.Host.ThrowOnStop = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => child.DisposeAsync().AsTask());
        Assert.False(child.Host.Disposed); // failed, so not cleaned up

        await parent.DisposeAsync(); // retry succeeds because the child stayed attached

        Assert.True(child.Host.Disposed);
    }

    [Fact]
    public async Task ParentTeardown_WhenFirstChildThrows_KeepsUnprocessedChildTracked()
    {
        var parent = new ThrowingFactory();
        var first = (ThrowingFactory)parent.WithWebHostBuilder(_ => { });
        var second = (ThrowingFactory)parent.WithWebHostBuilder(_ => { });
        _ = first.Server;
        _ = second.Server;
        first.Host.ThrowOnStop = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => parent.DisposeAsync().AsTask());
        Assert.False(second.Host.Disposed); // never reached

        await parent.DisposeAsync(); // retry: both children are still tracked

        Assert.True(first.Host.Disposed);
        Assert.True(second.Host.Disposed);
    }

    private class ThrowingFactory : WebApplicationFactory<BasicWebSite.Startup>
    {
        public ThrowingHost Host { get; private set; }

        protected override IHost CreateHost(IHostBuilder builder)
            => Host = new ThrowingHost(base.CreateHost(builder));

        protected override WebApplicationFactory<BasicWebSite.Startup> CreateWebApplicationFactory()
            => new ThrowingFactory();
    }

    private class ThrowingHost : IHost
    {
        private readonly IHost _inner;
        public ThrowingHost(IHost inner) => _inner = inner;

        public bool ThrowOnStop { get; set; }
        public bool Disposed { get; private set; }

        public IServiceProvider Services => _inner.Services;

        public Task StartAsync(CancellationToken cancellationToken = default) => _inner.StartAsync(cancellationToken);

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            if (ThrowOnStop)
            {
                ThrowOnStop = false; // fail once, then succeed on retry
                throw new InvalidOperationException("Stop failed");
            }
            return _inner.StopAsync(cancellationToken);
        }

        public void Dispose()
        {
            Disposed = true;
            _inner.Dispose();
        }
    }
}