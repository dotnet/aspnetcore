// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Discovery;
using Microsoft.AspNetCore.Components.Endpoints.Infrastructure;
using Microsoft.AspNetCore.Components.Endpoints.Tests;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Microsoft.AspNetCore.Components.Endpoints;

public class RazorComponentEndpointDataSourceTest
{
    [Fact]
    public void RegistersEndpoints()
    {
        var endpointDataSource = CreateDataSource<App>();
        endpointDataSource.ComponentApplicationBuilderActions.Add(builder =>
        {
            var assembly = typeof(App).Assembly;
            IRazorComponentApplication.GetBuilderForAssembly(builder, assembly);
        });

        var endpoints = endpointDataSource.Endpoints;

        Assert.Equal(3, endpoints.Count);
    }

    [Fact]
    public void NoDiscoveredModesDefaultsToStatic()
    {
        var services = CreateServices(typeof(ServerEndpointProvider));
        var endpointDataSource = CreateDataSource<App>(services);

        endpointDataSource.ComponentApplicationBuilderActions.Add(builder =>
        {
            builder.AddLibrary(new AssemblyComponentLibraryDescriptor(
                "TestAssembly",
                Array.Empty<PageComponentBuilder>(), Array.Empty<ComponentBuilder>()));
        });

        var endpoints = endpointDataSource.Endpoints;

        Assert.Single(endpoints);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("true")]
    public async Task BrowserToolsHotReloadSettings_ReturnsDisabledSettings_InDevelopment(string dotNetWatch)
    {
        var services = CreateServices(Environments.Development, dotNetWatch);
        var endpointDataSource = CreateDataSource<App>(services);
        var endpoint = Assert.Single(
            endpointDataSource.Endpoints,
            endpoint => ((RouteEndpoint)endpoint).RoutePattern.RawText == BrowserToolsHotReloadSettings.Path);

        var routeEndpoint = Assert.IsType<RouteEndpoint>(endpoint);
        Assert.Equal(int.MaxValue, routeEndpoint.Order);
        Assert.Equal([HttpMethods.Get], Assert.Single(routeEndpoint.Metadata.GetOrderedMetadata<IHttpMethodMetadata>()).HttpMethods);

        var context = new DefaultHttpContext
        {
            RequestServices = services,
            Response =
            {
                Body = new MemoryStream(),
            },
        };

        await routeEndpoint.RequestDelegate(context);

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.Equal("application/json", context.Response.ContentType);
        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        Assert.False(context.Response.Headers.ContainsKey("Content-Encoding"));
        Assert.Equal(
            Encoding.UTF8.GetBytes("""{ "hotReload": false }"""),
            ((MemoryStream)context.Response.Body).ToArray());
    }

    [Theory]
    [InlineData("Development", "1")]
    [InlineData("Production", null)]
    public void BrowserToolsHotReloadSettings_IsNotMapped_WhenDisabled(string environment, string dotNetWatch)
    {
        var endpointDataSource = CreateDataSource<App>(CreateServices(environment, dotNetWatch));

        Assert.DoesNotContain(
            endpointDataSource.Endpoints,
            endpoint => ((RouteEndpoint)endpoint).RoutePattern.RawText == BrowserToolsHotReloadSettings.Path);
    }

    [Fact]
    public async Task ServiceWorker_MapsAssetsManifestAndAppShellEndpoints()
    {
        var endpointDataSource = CreateDataSource<App>(CreateServices(typeof(WebassemblyEndpointProvider)), [RenderMode.InteractiveWebAssembly]);
        endpointDataSource.Options.ServiceWorker = new ServiceWorkerOptions();

        var endpoints = endpointDataSource.Endpoints.OfType<RouteEndpoint>().ToArray();

        var appShell = Assert.Single(endpoints, endpoint => endpoint.RoutePattern.RawText == "_framework/app-shell");
        Assert.Same(AppShellMetadata.Instance, appShell.Metadata.GetMetadata<AppShellMetadata>());
        Assert.Equal(typeof(App), appShell.Metadata.GetMetadata<RootComponentMetadata>().Type);
        var assetsManifest = Assert.Single(endpoints, endpoint => endpoint.RoutePattern.RawText == "service-worker-assets.js");

        // The app shell response identifies the assets manifest version that it belongs to.
        var assetsManifestContext = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        await assetsManifest.RequestDelegate(assetsManifestContext);
        var appShellContext = await RenderAppShellAsync(appShell, new TestSink(), ServiceWorkerEndpoints.MarkWebAssemblyRootComponent);

        Assert.Equal(
            assetsManifestContext.Response.Headers.ETag.ToString(),
            $"\"{appShellContext.Response.Headers["Blazor-Service-Worker-Version"]}\"");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ServiceWorker_ThrowsWhenWebAssemblyRenderModeIsNotConfigured(bool configureServerRenderMode)
    {
        var endpointDataSource = configureServerRenderMode
            ? CreateDataSource<App>(CreateServices(typeof(ServerEndpointProvider)), [RenderMode.InteractiveServer])
            : CreateDataSource<App>();
        endpointDataSource.Options.ServiceWorker = new ServiceWorkerOptions();

        var exception = Assert.Throws<InvalidOperationException>(() => endpointDataSource.Endpoints);

        Assert.Contains("'WithServiceWorker' requires the interactive WebAssembly render mode", exception.Message);
        Assert.Contains("add a call to 'AddInteractiveWebAssemblyRenderMode'", exception.Message);
    }

    [Fact]
    public async Task ServiceWorker_AppShellLogsWarningOnce_WhenItRendersNoWebAssemblyComponent()
    {
        var endpointDataSource = CreateDataSource<App>(CreateServices(typeof(WebassemblyEndpointProvider)), [RenderMode.InteractiveWebAssembly]);
        endpointDataSource.Options.ServiceWorker = new ServiceWorkerOptions();
        var appShell = endpointDataSource.Endpoints.OfType<RouteEndpoint>().Single(endpoint => endpoint.RoutePattern.RawText == "_framework/app-shell");
        var sink = new TestSink();

        // A WebAssembly component can run the app offline, and a redirect, for example to sign in, isn't an app shell.
        await RenderAppShellAsync(appShell, sink, ServiceWorkerEndpoints.MarkWebAssemblyRootComponent);
        await RenderAppShellAsync(appShell, sink, context => context.Response.StatusCode = StatusCodes.Status302Found);
        Assert.Empty(sink.Writes);

        await RenderAppShellAsync(appShell, sink, context => { });
        await RenderAppShellAsync(appShell, sink, context => { });

        var write = Assert.Single(sink.Writes);
        Assert.Equal(LogLevel.Warning, write.LogLevel);
        Assert.Equal("AppShellWithoutWebAssemblyRootComponent", write.EventId.Name);
    }

    private static async Task<HttpContext> RenderAppShellAsync(RouteEndpoint appShell, TestSink sink, Action<HttpContext> render)
    {
        var invoker = new Mock<IRazorComponentEndpointInvoker>();
        invoker.Setup(i => i.Render(It.IsAny<HttpContext>())).Returns<HttpContext>(context =>
        {
            render(context);
            return Task.CompletedTask;
        });
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddSingleton(invoker.Object)
                .AddSingleton<ILoggerFactory>(new TestLoggerFactory(sink, enabled: true))
                .BuildServiceProvider(),
        };

        await appShell.RequestDelegate(context);

        invoker.Verify(i => i.Render(context), Times.Once);
        return context;
    }

    // renderModes, providers, components, expectedEndpoints
    public static TheoryData<IComponentRenderMode[], Type[], Type[], string[]> ConfiguredAndDiscoveredRenderModes =>
        new()
        {
            // Auto component sets up server and wasm when available
            {
                Array.Empty<IComponentRenderMode>(),
                new []  { typeof(ServerEndpointProvider), typeof(WebassemblyEndpointProvider) },
                new []  { typeof(AutoComponent) },
                new []  { "/server", "/webassembly" }
            },
            // Auto component adds webassembly when available
            {
                new []  { RenderMode.InteractiveServer },
                new []  { typeof(ServerEndpointProvider), typeof(WebassemblyEndpointProvider) },
                new []  { typeof(AutoComponent) },
                new []  { "/server", "/webassembly" }
            },
            // Auto component adds server when available
            {
                new []  { RenderMode.InteractiveWebAssembly },
                new []  { typeof(ServerEndpointProvider), typeof(WebassemblyEndpointProvider) },
                new []  { typeof(AutoComponent) },
                new []  { "/server", "/webassembly" }
            },
            // Auto component does nothing because modes are explicitly configured
            {
                new IComponentRenderMode []  { RenderMode.InteractiveServer, RenderMode.InteractiveWebAssembly },
                new []  { typeof(ServerEndpointProvider), typeof(WebassemblyEndpointProvider) },
                new []  { typeof(AutoComponent) },
                new []  { "/server", "/webassembly" }
            },
            // Webassembly component wires up webassembly endpoints
            {
                Array.Empty<IComponentRenderMode>(),
                new []  { typeof(ServerEndpointProvider), typeof(WebassemblyEndpointProvider) },
                new []  { typeof(WebAssemblyComponent) },
                new []  { "/webassembly" }
            },
            // Webassembly component wires up webassembly endpoints in addition to server endpoints
            // as they were explicitly configured.
            {
                new []  { RenderMode.InteractiveServer },
                new []  { typeof(ServerEndpointProvider), typeof(WebassemblyEndpointProvider) },
                new []  { typeof(WebAssemblyComponent) },
                new []  { "/server", "/webassembly" }
            },
            // Webassembly component does nothing as webassembly is already configured explicitly.
            {
                new []  { RenderMode.InteractiveWebAssembly },
                new []  { typeof(ServerEndpointProvider), typeof(WebassemblyEndpointProvider) },
                new []  { typeof(WebAssemblyComponent) },
                new []  { "/webassembly" }
            },
            // Server and webassembly endpoints are added as they were explicitly configured.
            {
                new IComponentRenderMode [] { RenderMode.InteractiveServer, RenderMode.InteractiveWebAssembly },
                new []  { typeof(ServerEndpointProvider), typeof(WebassemblyEndpointProvider) },
                new []  { typeof(WebAssemblyComponent) },
                new []  { "/server", "/webassembly" }
            },
            // Server component wires up server components
            {
                Array.Empty<IComponentRenderMode>(),
                new []  { typeof(ServerEndpointProvider), typeof(WebassemblyEndpointProvider) },
                new []  { typeof(ServerComponent) },
                new []  { "/server" }
            },
            // Server component does nothing as server is already configured.
            {
                new []  { RenderMode.InteractiveServer },
                new []  { typeof(ServerEndpointProvider), typeof(WebassemblyEndpointProvider) },
                new []  { typeof(ServerComponent) },
                new []  { "/server" }
            },
            // Server component wires up server endpoints in addition to webassembly endpoints
            // that were explicitly configured.
            {
                new []  { RenderMode.InteractiveWebAssembly },
                new []  { typeof(ServerEndpointProvider), typeof(WebassemblyEndpointProvider) },
                new []  { typeof(ServerComponent) },
                new []  { "/server", "/webassembly" }
            },
            // Server component does nothing as server and webassembly endpoints were explicitly configured.
            {
                new IComponentRenderMode [] { RenderMode.InteractiveServer, RenderMode.InteractiveWebAssembly },
                new []  { typeof(ServerEndpointProvider), typeof(WebassemblyEndpointProvider) },
                new []  { typeof(ServerComponent) },
                new []  { "/server", "/webassembly" }
            },
        };

    // renderModes, providers, components, expectedEndpoints
    public static TheoryData<IComponentRenderMode[], Type[], Type[]> SetRenderModesFailures =>
        new()
        {
            // Missing server and webassembly, auto requires both.
            {
                Array.Empty<IComponentRenderMode>(),
                Array.Empty<Type>(),
                new []  { typeof(AutoComponent) }
            },
            // Missing webassembly, auto requires it.
            {
                Array.Empty<IComponentRenderMode>(),
                new []  { typeof(ServerEndpointProvider) },
                new []  { typeof(AutoComponent) }
            },
            // Missing server, auto requires it.
            {
                Array.Empty<IComponentRenderMode>(),
                new []  { typeof(WebassemblyEndpointProvider) },
                new []  { typeof(AutoComponent) }
            },

            // Missing server.
            {
                Array.Empty<IComponentRenderMode>(),
                Array.Empty<Type>(),
                new []  { typeof(ServerComponent) }
            },
            // Missing server.
            {
                Array.Empty<IComponentRenderMode>(),
                new []  { typeof(WebassemblyEndpointProvider) },
                new []  { typeof(ServerComponent) }
            },
            // Server explicitly configured and missing
            {
                new IComponentRenderMode[] { RenderMode.InteractiveServer },
                new []  { typeof(WebassemblyEndpointProvider) },
                Array.Empty<Type>()
            },

            // Missing webassembly
            {
                Array.Empty<IComponentRenderMode>(),
                Array.Empty<Type>(),
                new []  { typeof(WebAssemblyComponent) }
            },

            // Missing webassembly
            {
                Array.Empty<IComponentRenderMode>(),
                new []  { typeof(ServerEndpointProvider) },
                new []  { typeof(WebAssemblyComponent) }
            },

            // Webassembly explicitly configured and missing
            {
                new IComponentRenderMode[] { RenderMode.InteractiveWebAssembly },
                new []  { typeof(ServerEndpointProvider) },
                Array.Empty<Type>()
            },
        };

    private IServiceProvider CreateServices(params Type[] types)
        => CreateServices("TestEnvironment", dotNetWatch: null, types);

    private IServiceProvider CreateServices(string environment, string dotNetWatch, params Type[] types)
    {
        var services = new ServiceCollection();
        foreach (var type in types)
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(RenderModeEndpointProvider), type));
        }

        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string>
            {
                ["DOTNET_WATCH"] = dotNetWatch,
            })
            .Build());
        services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment
        {
            EnvironmentName = environment,
        });
        services.AddLogging();

        return services.BuildServiceProvider();
    }

    private RazorComponentEndpointDataSource<TComponent> CreateDataSource<TComponent>(
        IServiceProvider services = null,
        IComponentRenderMode[] renderModes = null)
    {
        var result = new RazorComponentEndpointDataSource<TComponent>(
            services?.GetService<IEnumerable<RenderModeEndpointProvider>>() ?? Enumerable.Empty<RenderModeEndpointProvider>(),
            new TestEndpointRouteBuilder(services ?? CreateServices()),
            new RazorComponentEndpointFactory(),
            new HotReloadService() { MetadataUpdateSupported = true });

        if (renderModes != null)
        {
            foreach (var mode in renderModes)
            {
                result.Options.ConfiguredRenderModes.Add(mode);
            }
        }

        return result;
    }

    [TestRenderMode<InteractiveServerRenderMode>]
    private class ServerComponent : ComponentBase { }

    [TestRenderMode<InteractiveAutoRenderMode>]
    private class AutoComponent : ComponentBase { }

    [TestRenderMode<InteractiveWebAssemblyRenderMode>]
    private class WebAssemblyComponent : ComponentBase { }

    private class ServerEndpointProvider : RenderModeEndpointProvider
    {
        public override IEnumerable<RouteEndpointBuilder> GetEndpointBuilders(IComponentRenderMode renderMode, IApplicationBuilder applicationBuilder)
        {
            yield return new RouteEndpointBuilder(
                (context) => Task.CompletedTask,
                RoutePatternFactory.Parse("/server"),
                0);
        }

        public override bool Supports(IComponentRenderMode renderMode) => renderMode is InteractiveServerRenderMode or InteractiveAutoRenderMode;
    }

    private class WebassemblyEndpointProvider : RenderModeEndpointProvider
    {
        public override IEnumerable<RouteEndpointBuilder> GetEndpointBuilders(IComponentRenderMode renderMode, IApplicationBuilder applicationBuilder)
        {
            yield return new RouteEndpointBuilder(
                (context) => Task.CompletedTask,
                RoutePatternFactory.Parse("/webassembly"),
                0);
        }

        public override bool Supports(IComponentRenderMode renderMode) => renderMode is InteractiveWebAssemblyRenderMode or InteractiveAutoRenderMode;
    }

    private class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "TestApplication";
        public string EnvironmentName { get; set; } = "TestEnvironment";
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get => ContentRootFileProvider; set { } }
        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
        public IFileProvider ContentRootFileProvider { get; set; } = CreateTestFileProvider();

        private static TestFileProvider CreateTestFileProvider()
        {
            var provider = new TestFileProvider();
            provider.AddFile("site.css", "body { color: red; }");
            return provider;
        }
    }

    private class TestEndpointRouteBuilder : IEndpointRouteBuilder
    {
        private IServiceProvider _serviceProvider;
        private List<EndpointDataSource> _dataSources = new();

        public TestEndpointRouteBuilder(IServiceProvider serviceProvider) => _serviceProvider = serviceProvider;

        public IServiceProvider ServiceProvider => _serviceProvider;

        public ICollection<EndpointDataSource> DataSources => _dataSources;

        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(_serviceProvider);
    }
}

public class App : IComponent
{
    public void Attach(RenderHandle renderHandle)
    {
        throw new NotImplementedException();
    }

    public Task SetParametersAsync(ParameterView parameters)
    {
        throw new NotImplementedException();
    }
}

[Route("/")]
public class Index : IComponent
{
    public void Attach(RenderHandle renderHandle)
    {
        throw new NotImplementedException();
    }

    public Task SetParametersAsync(ParameterView parameters)
    {
        throw new NotImplementedException();
    }
}

[Route("/counter")]
public class Counter : IComponent
{
    public void Attach(RenderHandle renderHandle)
    {
        throw new NotImplementedException();
    }

    public Task SetParametersAsync(ParameterView parameters)
    {
        throw new NotImplementedException();
    }
}
