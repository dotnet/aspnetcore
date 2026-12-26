// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Mvc.FunctionalTests;

public class RealServerWithDerivedFactoryIntegrationTests
{
    private static int FindFreePort()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }

    private static int GetServerPort<TEntryPoint>(WebApplicationFactory<TEntryPoint> factory) where TEntryPoint : class
    {
        var server = factory.Services.GetRequiredService<IServer>();
        var addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses;
        Assert.NotNull(addresses);
        Assert.NotEmpty(addresses);
        return new Uri(addresses.First()).Port;
    }

    [Fact]
    public async Task UseKestrel_WithSpecificPort_OnDerivedFactory_AppliesPort()
    {
        var expectedPort = FindFreePort();
        await using var factory = new WebApplicationFactory<SimpleWebSite.Startup>()
            .WithWebHostBuilder(_ => { });
        factory.UseKestrel(expectedPort);

        var actualPort = GetServerPort(factory);

        Assert.Equal(expectedPort, actualPort);

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{expectedPort}") };
        using var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UseKestrel_WithDynamicPort_OnDerivedFactory_BindsToDynamicPort()
    {
        await using var factory = new WebApplicationFactory<SimpleWebSite.Startup>()
            .WithWebHostBuilder(_ => { });
        factory.UseKestrel(0);

        var actualPort = GetServerPort(factory);

        // Dynamic port must not fall back to Kestrel's default port 5000
        Assert.NotEqual(5000, actualPort);
        Assert.True(actualPort > 0);

        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UseKestrel_InheritedFromParentFactory_OnDerivedFactory()
    {
        var expectedPort = FindFreePort();
        await using var parent = new WebApplicationFactory<SimpleWebSite.Startup>();
        parent.UseKestrel(expectedPort);

        await using var derived = parent.WithWebHostBuilder(_ => { });

        var actualPort = GetServerPort(derived);

        Assert.Equal(expectedPort, actualPort);

        using var client = derived.CreateClient();
        using var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UseKestrel_OverridingParentPort_OnDerivedFactory()
    {
        var parentPort = FindFreePort();
        var derivedPort = FindFreePort();
        while (derivedPort == parentPort)
        {
            derivedPort = FindFreePort();
        }

        await using var parent = new WebApplicationFactory<SimpleWebSite.Startup>();
        parent.UseKestrel(parentPort);

        await using var derived = parent.WithWebHostBuilder(_ => { });
        derived.UseKestrel(derivedPort);

        var actualPort = GetServerPort(derived);

        Assert.Equal(derivedPort, actualPort);

        using var client = derived.CreateClient();
        using var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UseKestrel_ChainedDerivedFactories_AppliesPort()
    {
        var expectedPort = FindFreePort();
        await using var factory = new WebApplicationFactory<SimpleWebSite.Startup>()
            .WithWebHostBuilder(_ => { })
            .WithWebHostBuilder(_ => { });
        factory.UseKestrel(expectedPort);

        var actualPort = GetServerPort(factory);

        Assert.Equal(expectedPort, actualPort);

        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UseKestrel_WithMinimalApi_OnDerivedFactory_AppliesPort()
    {
        var expectedPort = FindFreePort();
        await using var factory = new WebApplicationFactory<SimpleWebSiteWithWebApplicationBuilder.Program>()
            .WithWebHostBuilder(_ => { });
        factory.UseKestrel(expectedPort);

        var actualPort = GetServerPort(factory);

        Assert.Equal(expectedPort, actualPort);

        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UseKestrel_ParentStarted_DerivedFactoryUsesOwnPortAndPreservesExplicitAddress()
    {
        await using var parent = new WebApplicationFactory<SimpleWebSite.Startup>();
        parent.UseKestrel(0);
        parent.StartServer();

        await using var derived = parent.WithWebHostBuilder(builder =>
            builder.Configure(app => app.Run(context => context.Response.WriteAsync("child-response"))));

        using var derivedClient = derived.CreateClient();
        var body = await derivedClient.GetStringAsync("/");
        Assert.Equal("child-response", body);
        Assert.NotEqual(GetServerPort(parent), GetServerPort(derived));

        // Explicit client base address on parent is preserved on derived factories
        var explicitAddress = new Uri($"http://127.0.0.1:{FindFreePort()}/custom/");
        await using var explicitParent = new WebApplicationFactory<SimpleWebSite.Startup>();
        explicitParent.ClientOptions.BaseAddress = explicitAddress;
        explicitParent.UseKestrel(0);
        explicitParent.StartServer();

        await using var explicitDerived = explicitParent.WithWebHostBuilder(_ => { });
        Assert.Equal(explicitAddress, explicitDerived.ClientOptions.BaseAddress);
    }

    private sealed class SubpathConfigureClientFactory : WebApplicationFactory<SimpleWebSite.Startup>
    {
        protected override void ConfigureClient(HttpClient client)
        {
            base.ConfigureClient(client);
            client.BaseAddress = new Uri(client.BaseAddress!, "/subpath/");
        }
    }

    [Fact]
    public async Task CreateDefaultClient_OnDerivedFactory_ResolvesChildAddressBeforeConfigureClientOverride()
    {
        await using var parent = new SubpathConfigureClientFactory();
        parent.UseKestrel(0);
        parent.StartServer();

        await using var derived = parent.WithWebHostBuilder(_ => { });
        using var client = derived.CreateDefaultClient();

        var childPort = GetServerPort(derived);
        Assert.NotEqual(GetServerPort(parent), childPort);
        Assert.Equal(new Uri($"http://127.0.0.1:{childPort}/subpath/"), client.BaseAddress);
    }

    [Fact]
    public async Task DisposeAsync_OnDerivedFactoryWithWebHostBuilderApp_ShutsDownChildListener()
    {
        await using var parent = new WebApplicationFactory<BasicWebSite.Program>();
        parent.UseKestrel(0);
        parent.StartServer();

        var derived = parent.WithWebHostBuilder(_ => { });
        var childPort = GetServerPort(derived);

        using (var client = derived.CreateClient())
        {
            var response = await client.GetAsync("/");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await derived.DisposeAsync();

        using var probeClient = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{childPort}") };
        await Assert.ThrowsAsync<HttpRequestException>(() => probeClient.GetAsync("/"));
    }

    [Fact]
    public async Task CreateDefaultClient_OnDerivedChainWithNonKestrelRoot_UsesChildKestrelAddress()
    {
        await using var root = new WebApplicationFactory<SimpleWebSite.Startup>();
        await using var intermediate = root.WithWebHostBuilder(_ => { });
        intermediate.UseKestrel(0);

        await using var child = intermediate.WithWebHostBuilder(builder =>
            builder.Configure(app => app.Run(context => context.Response.WriteAsync("grandchild-kestrel"))));

        using var client = child.CreateDefaultClient();
        var childPort = GetServerPort(child);
        Assert.Equal(new Uri($"http://127.0.0.1:{childPort}/"), client.BaseAddress);
        Assert.Equal("grandchild-kestrel", await client.GetStringAsync("/"));
    }
}
