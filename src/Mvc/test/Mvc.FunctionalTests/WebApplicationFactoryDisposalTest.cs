// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Microsoft.AspNetCore.Mvc.FunctionalTests;

public class WebApplicationFactoryDisposalTest
{
    [Fact]
    public async Task FailedChildDisposal_StaysTracked_AndParentRetriesIt()
    {
        var parent = new ThrowingFactory();
        var child = parent.WithWebHostBuilder(_ => { });
        _ = child.Server; // forces the child's host to be created

        var childHost = parent.Hosts[0];
        childHost.ThrowOnStop = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => child.DisposeAsync().AsTask());
        Assert.False(childHost.Disposed); // failed, so not cleaned up

        await parent.DisposeAsync(); // retry works because the child stayed attached

        Assert.True(childHost.Disposed);
    }

    [Fact]
    public async Task ParentTeardown_WhenFirstChildThrows_KeepsUnprocessedChildTracked()
    {
        var parent = new ThrowingFactory();
        var first = parent.WithWebHostBuilder(_ => { });
        var second = parent.WithWebHostBuilder(_ => { });
        _ = first.Server;
        _ = second.Server;

        var firstHost = parent.Hosts[0];
        var secondHost = parent.Hosts[1];
        firstHost.ThrowOnStop = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => parent.DisposeAsync().AsTask());
        Assert.False(secondHost.Disposed); // never reached

        await parent.DisposeAsync(); // retry: both children are still tracked

        Assert.True(firstHost.Disposed);
        Assert.True(secondHost.Disposed);
    }

    private class ThrowingFactory : MvcTestFixture<BasicWebSite.Startup>
    {
        public ThrowingFactory() : base(NullLoggerFactory.Instance)
        {
        }

        // Child factories reuse the parent's CreateHost, so every host ends up here.
        public List<ThrowingHost> Hosts { get; } = new();

        protected override IHost CreateHost(IHostBuilder builder)
        {
            var host = new ThrowingHost(base.CreateHost(builder));
            Hosts.Add(host);
            return host;
        }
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
                ThrowOnStop = false; // fail once, succeed on retry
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