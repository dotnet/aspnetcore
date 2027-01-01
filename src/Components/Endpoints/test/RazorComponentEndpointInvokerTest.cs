// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Endpoints.Tests.TestComponents;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.DotNet.RemoteExecutor;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Microsoft.AspNetCore.Components.Endpoints.Tests;
public class RazorComponentEndpointInvokerTest
{
    [ConditionalTheory]
    [RemoteExecutionSupported]
    [InlineData("navigate", false, true)]
    [InlineData("navigate", true, true)]
    [InlineData("throw", true, true)]
    [InlineData("not-found", false, false)]
    public void Invoker_StreamingResponseDuringFlush_WritesTerminalTemplateAfterHtml(string operation, bool enhanced, bool isPost)
    {
        var options = new RemoteInvokeOptions();
        options.RuntimeConfigurationOptions.Add(
            "Microsoft.AspNetCore.Components.Endpoints.NavigationManager.DisableThrowNavigationException",
            (operation != "throw").ToString().ToLowerInvariant());

        using var remoteHandle = RemoteExecutor.Invoke(static async (operation, enhancedString, isPostString) =>
        {
            var enhanced = bool.Parse(enhancedString);
            var state = new StreamingNavigationState(operation, bool.Parse(isPostString));
            await using var services = new ServiceCollection().AddRazorComponents()
                .Services.AddAntiforgery()
                .AddSingleton(state)
                .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
                .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment())
                .AddSingleton<IHostEnvironment>(sp => sp.GetRequiredService<IWebHostEnvironment>())
                .AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider())
                .BuildServiceProvider();
            await using var renderer = new EndpointHtmlRenderer(services, NullLoggerFactory.Instance);
            var invoker = new RazorComponentEndpointInvoker(renderer, NullLogger<RazorComponentEndpointInvoker>.Instance);
            var context = CreateRedirectingPageContext(services, typeof(StreamingNavigationPage));
            context.Request.Method = state.IsPost ? "POST" : "GET";
            if (enhanced)
            {
                context.Request.Headers.Accept = "text/html; blazor-enhanced-nav=on";
            }
            if (state.IsPost)
            {
                context.Request.ContentType = "application/x-www-form-urlencoded";
                var form = Encoding.UTF8.GetBytes("_handler=submit-form");
                context.Request.Body = new MemoryStream(form);
                context.Request.ContentLength = form.Length;
            }
            context.Items[nameof(StatusCodePagesOptions)] = "/not-found";

            await using var responseStream = new GatedResponseStream(state);
            context.Response.Body = responseStream;
            var responseFeature = new Mock<IHttpResponseFeature>();
            responseFeature.SetupProperty(feature => feature.StatusCode, StatusCodes.Status200OK);
            responseFeature.Setup(feature => feature.Headers).Returns(context.Response.Headers);
            responseFeature.Setup(feature => feature.HasStarted).Returns(() => responseStream.HasStarted);
            context.Features.Set(responseFeature.Object);

            var renderTask = invoker.Render(context);
            try
            {
                await state.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
                Assert.True(context.Response.HasStarted);
                await renderer.Dispatcher.InvokeAsync(() => state.ContinueRendering.SetResult());
                await state.NavigationRequested.Task.WaitAsync(TimeSpan.FromSeconds(30));
            }
            finally
            {
                state.ReleaseWrite.TrySetResult();
            }
            await renderTask.WaitAsync(TimeSpan.FromSeconds(30));

            var body = Encoding.UTF8.GetString(responseStream.ToArray());
            Assert.Contains($"<p>{state.Content}</p>", body);
            var templateType = operation == "not-found" ? "not-found" : "redirection";
            var template = $"<blazor-ssr><template type=\"{templateType}\"";
            var templateIndex = body.IndexOf(template, StringComparison.Ordinal);
            Assert.True(templateIndex > body.LastIndexOf("</html>", StringComparison.Ordinal),
                "The terminal template must follow the complete HTML document.");
            Assert.Equal(templateIndex, body.LastIndexOf(template, StringComparison.Ordinal));
            var attributes = (state.IsPost ? " from=\"form-post\"" : "")
                + (enhanced || operation == "not-found" ? " enhanced=\"true\"" : "");
            Assert.Contains($"{template}{attributes}>_framework/opaque-redirect?url=", body);
            Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
            if (enhanced)
            {
                var framing = $"<!--{context.Response.Headers["ssr-framing"]}-->";
                Assert.True(body.LastIndexOf(framing, StringComparison.Ordinal) < templateIndex);
            }
        }, operation, enhanced.ToString(), isPost.ToString(), options);
    }

    private sealed class StreamingNavigationState(string operation, bool isPost)
    {
        public string Operation { get; } = operation;
        public bool IsPost { get; } = isPost;
        public string Content { get; } = new('x', 70000);
        public TaskCompletionSource WriteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ContinueRendering { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource NavigationRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseWrite { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    [StreamRendering]
    private sealed class StreamingNavigationPage : ComponentBase
    {
        [Inject] public NavigationManager Navigation { get; set; } = default!;
        [Inject] public StreamingNavigationState State { get; set; } = default!;

        protected override Task OnInitializedAsync()
            => State.IsPost ? Task.CompletedTask : NavigateAsync();

        private async Task NavigateAsync()
        {
            await State.ContinueRendering.Task;
            try
            {
                if (State.Operation == "not-found")
                {
                    Navigation.NotFound();
                }
                else
                {
                    Navigation.NavigateTo("/redirected");
                }
            }
            finally
            {
                State.NavigationRequested.SetResult();
            }
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "html");
            builder.OpenElement(1, "form");
            builder.AddAttribute(2, "method", "post");
            builder.AddAttribute(3, "onsubmit", EventCallback.Factory.Create(this, NavigateAsync));
            builder.AddNamedEvent("onsubmit", "submit-form");
            builder.CloseElement();
            builder.OpenElement(4, "p");
            builder.AddContent(5, State.Content);
            builder.CloseElement();
            builder.CloseElement();
        }
    }

    private sealed class GatedResponseStream(StreamingNavigationState state) : MemoryStream
    {
        public bool HasStarted { get; private set; }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var firstWrite = !HasStarted;
            HasStarted = true;
            await base.WriteAsync(buffer, cancellationToken);
            if (firstWrite)
            {
                state.WriteStarted.SetResult();
                await state.ReleaseWrite.Task;
            }
        }
    }

    [Fact]
    public async Task Invoker_RedirectWhileInitializingChildren_DoesNotWriteUninitializedComponentFrames()
    {
        var services = CreateRedirectingPageServices();
        await using var renderer = new EndpointHtmlRenderer(services, NullLoggerFactory.Instance);
        var invoker = new RazorComponentEndpointInvoker(renderer, NullLogger<RazorComponentEndpointInvoker>.Instance);

        var context = CreateRedirectingPageContext(services, typeof(RedirectingPage));
        context.Request.Method = "GET";

        await invoker.Render(context);

        // The redirect abandons the diff after the new render tree was already swapped in, leaving the sibling
        // that follows the redirecting child uninitialized. The abandoned output must be discarded rather than
        // written, because that sibling still carries the default component id and walking it re-enters the root.
        Assert.Equal(StatusCodes.Status302Found, context.Response.StatusCode);
        Assert.Equal("https://localhost/redirected", context.Response.Headers.Location);
        Assert.Empty(await ReadBody(context));
    }

    [Fact]
    public async Task Invoker_RedirectWhileHandlingFormPost_DoesNotWriteUninitializedComponentFrames()
    {
        var services = CreateRedirectingPageServices();
        await using var renderer = new EndpointHtmlRenderer(services, NullLoggerFactory.Instance);
        var invoker = new RazorComponentEndpointInvoker(renderer, NullLogger<RazorComponentEndpointInvoker>.Instance);

        var context = CreateRedirectingPageContext(services, typeof(RedirectingFormPage));
        context.Request.Method = "POST";
        context.Request.ContentType = "application/x-www-form-urlencoded";
        var form = Encoding.UTF8.GetBytes($"_handler={RedirectingFormPage.FormName}");
        context.Request.Body = new MemoryStream(form);
        context.Request.ContentLength = form.Length;

        await invoker.Render(context);

        // Post/Redirect/Get: handling the submit event re-renders the page, and a child added by that render
        // redirects while initializing, so the same abandoned tree has to be discarded on the form post path.
        Assert.Equal(StatusCodes.Status302Found, context.Response.StatusCode);
        Assert.Equal("https://localhost/redirected", context.Response.Headers.Location);
        Assert.Empty(await ReadBody(context));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Invoker_OverlappingCacheViewFills_CompleteBothResponses(bool useHybridCache)
    {
        await using var services = CreateRedirectingPageServices(useHybridCache, trackPersistence: true);
        using var requestAbort = new CancellationTokenSource();
        var firstPage = new CacheViewPageState("first");
        var secondPage = new CacheViewPageState("second");
        secondPage.AllowSecondBoundary.SetResult();

        var firstResponse = RenderCacheViewPageAsync(firstPage);
        Task<string>? secondResponse = null;
        try
        {
            await firstPage.FirstBoundaryRendered.Task.DefaultTimeout();

            secondResponse = RenderCacheViewPageAsync(secondPage);
            await secondPage.SecondBoundaryRendered.Task.DefaultTimeout();
            firstPage.AllowSecondBoundary.SetResult();
            await firstPage.ReachedEnd.Task.DefaultTimeout();
            secondPage.AllowResponse.SetResult();

            var html = await Task.WhenAll(firstResponse, secondResponse).DefaultTimeout();
            Assert.Contains("A:first", html[0]);
            Assert.Contains("B:first", html[0]);
            Assert.Contains("A:second", html[1]);
            Assert.Contains("B:second", html[1]);

            var store = (PersistenceTrackingCacheViewStore)services.GetRequiredService<ICacheViewStore>();
            await store.TwoEntriesPersisted.Task.DefaultTimeout();

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            string warmHtml;
            do
            {
                var warmPage = new CacheViewPageState("warm");
                warmPage.AllowSecondBoundary.SetResult();
                warmHtml = await RenderCacheViewPageAsync(warmPage).DefaultTimeout();
                await Task.Yield();
            }
            while (!timeout.IsCancellationRequested &&
                   (!warmHtml.Contains("A:first", StringComparison.Ordinal) ||
                    !warmHtml.Contains("B:second", StringComparison.Ordinal)));

            Assert.Contains("A:first", warmHtml);
            Assert.Contains("B:second", warmHtml);
            Assert.DoesNotContain("A:warm", warmHtml);
            Assert.DoesNotContain("B:warm", warmHtml);
        }
        finally
        {
            firstPage.AllowSecondBoundary.TrySetResult();
            secondPage.AllowResponse.TrySetResult();
            await requestAbort.CancelAsync();
            try
            {
                await Task.WhenAll(firstResponse, (Task?)secondResponse ?? Task.CompletedTask).DefaultTimeout();
            }
            catch (OperationCanceledException) when (requestAbort.IsCancellationRequested)
            {
            }
        }

        async Task<string> RenderCacheViewPageAsync(CacheViewPageState page)
        {
            await using var scope = services.CreateAsyncScope();
            var invoker = scope.ServiceProvider.GetRequiredService<IRazorComponentEndpointInvoker>();
            var context = CreateRedirectingPageContext(scope.ServiceProvider, typeof(OverlappingCacheViewPage));
            context.Request.Method = HttpMethods.Get;
            context.RequestAborted = requestAbort.Token;
            context.Items[typeof(CacheViewPageState)] = page;
            await invoker.Render(context);
            return await ReadBody(context);
        }
    }

    [Fact]
    public async Task Invoker_OverlappingHybridCacheViewFill_WithSlidingExpiration_Throws()
    {
        await using var services = CreateRedirectingPageServices(useHybridCache: true);
        using var requestAbort = new CancellationTokenSource();
        var firstPage = new CacheViewPageState("first");
        var secondPage = new CacheViewPageState("second") { ExpiresSliding = TimeSpan.FromMinutes(1) };
        secondPage.AllowSecondBoundary.SetResult();
        secondPage.AllowResponse.SetResult();

        var firstResponse = RenderCacheViewPageAsync(firstPage);
        try
        {
            await firstPage.FirstBoundaryRendered.Task.DefaultTimeout();

            var exception = await Assert.ThrowsAsync<NotSupportedException>(
                () => RenderCacheViewPageAsync(secondPage).DefaultTimeout());
            Assert.Contains(nameof(CacheView.ExpiresSliding), exception.Message);
        }
        finally
        {
            firstPage.AllowSecondBoundary.TrySetResult();
            await requestAbort.CancelAsync();
            try
            {
                await firstResponse.DefaultTimeout();
            }
            catch (OperationCanceledException) when (requestAbort.IsCancellationRequested)
            {
            }
        }

        async Task RenderCacheViewPageAsync(CacheViewPageState page)
        {
            await using var scope = services.CreateAsyncScope();
            var invoker = scope.ServiceProvider.GetRequiredService<IRazorComponentEndpointInvoker>();
            var context = CreateRedirectingPageContext(scope.ServiceProvider, typeof(OverlappingCacheViewPage));
            context.Request.Method = HttpMethods.Get;
            context.RequestAborted = requestAbort.Token;
            context.Items[typeof(CacheViewPageState)] = page;
            await invoker.Render(context);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Invoker_CacheViewRerenderBeforeResponse_ReplaysFinalContent(bool useHybridCache)
    {
        await using var services = CreateRedirectingPageServices(useHybridCache);
        using var requestAbort = new CancellationTokenSource();
        try
        {
            var firstHtml = await RenderAsync(isFirstRequest: true).DefaultTimeout();
            Assert.Contains("first-final", firstHtml);
            Assert.DoesNotContain("initializing", firstHtml);

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var poll = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
            string warmHtml;
            do
            {
                warmHtml = await RenderAsync(isFirstRequest: false).DefaultTimeout();
            }
            while (!timeout.IsCancellationRequested &&
                !warmHtml.Contains("first-final", StringComparison.Ordinal) &&
                await poll.WaitForNextTickAsync());

            Assert.Contains("first-final", warmHtml);
            Assert.DoesNotContain("later-fresh", warmHtml);
        }
        finally
        {
            await requestAbort.CancelAsync();
        }

        async Task<string> RenderAsync(bool isFirstRequest)
        {
            await using var scope = services.CreateAsyncScope();
            var invoker = scope.ServiceProvider.GetRequiredService<IRazorComponentEndpointInvoker>();
            var context = CreateRedirectingPageContext(scope.ServiceProvider, typeof(RerenderingCacheViewPage));
            context.Request.Method = HttpMethods.Get;
            context.RequestAborted = requestAbort.Token;
            context.Items[typeof(RerenderingCacheViewPage)] = isFirstRequest;
            await invoker.Render(context);
            return await ReadBody(context);
        }
    }

    private sealed class RerenderingCacheViewPage : ComponentBase
    {
        private readonly TaskCompletionSource _initialContentRendered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _isFirstRequest;
        private bool _initialized;

        [CascadingParameter] private HttpContext HttpContext { get; set; } = default!;

        protected override async Task OnInitializedAsync()
        {
            _isFirstRequest = HttpContext.Items[typeof(RerenderingCacheViewPage)] is true;
            if (_isFirstRequest)
            {
                await _initialContentRendered.Task.WaitAsync(HttpContext.RequestAborted);
            }
            _initialized = true;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            var content = _isFirstRequest ? (_initialized ? "first-final" : "initializing") : "later-fresh";
            builder.OpenComponent<CacheView>(0);
            builder.AddComponentParameter(1, nameof(CacheView.CacheKey), "rerender");
            builder.AddComponentParameter(2, nameof(CacheView.ChildContent), (RenderFragment)(child =>
            {
                child.AddContent(0, content);
                _initialContentRendered.TrySetResult();
            }));
            builder.CloseComponent();
        }
    }

    private sealed class CacheViewPageState(string requestId)
    {
        public string RequestId { get; } = requestId;
        public TimeSpan? ExpiresSliding { get; init; }
        public TaskCompletionSource FirstBoundaryRendered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondBoundaryRendered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AllowSecondBoundary { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReachedEnd { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AllowResponse { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class OverlappingCacheViewPage : ComponentBase
    {
        [CascadingParameter] private HttpContext HttpContext { get; set; } = default!;

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            var page = (CacheViewPageState)HttpContext.Items[typeof(CacheViewPageState)]!;
            builder.OpenComponent<CacheView>(0);
            builder.AddComponentParameter(1, nameof(CacheView.CacheKey), "A");
            builder.AddComponentParameter(2, nameof(CacheView.ExpiresSliding), page.ExpiresSliding);
            builder.AddComponentParameter(3, nameof(CacheView.ChildContent), (RenderFragment)(child =>
            {
                child.AddContent(0, $"A:{page.RequestId}");
                page.FirstBoundaryRendered.TrySetResult();
            }));
            builder.CloseComponent();
            builder.OpenComponent<SecondCacheViewBoundary>(4);
            builder.AddComponentParameter(5, nameof(SecondCacheViewBoundary.Page), page);
            builder.CloseComponent();
        }
    }

    private sealed class SecondCacheViewBoundary : ComponentBase
    {
        [Parameter] public CacheViewPageState Page { get; set; } = default!;
        private bool _ready;

        protected override async Task OnInitializedAsync()
        {
            await Page.AllowSecondBoundary.Task;
            _ready = true;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (!_ready)
            {
                return;
            }

            builder.OpenComponent<CacheView>(0);
            builder.AddComponentParameter(1, nameof(CacheView.CacheKey), "B");
            builder.AddComponentParameter(2, nameof(CacheView.ChildContent), (RenderFragment)(child =>
            {
                child.AddContent(0, $"B:{Page.RequestId}");
                Page.SecondBoundaryRendered.TrySetResult();
            }));
            builder.CloseComponent();
            builder.OpenComponent<AfterCacheViewBoundary>(3);
            builder.AddComponentParameter(4, nameof(AfterCacheViewBoundary.Page), Page);
            builder.CloseComponent();
        }
    }

    private sealed class AfterCacheViewBoundary : ComponentBase
    {
        [Parameter] public CacheViewPageState Page { get; set; } = default!;

        protected override Task OnInitializedAsync()
        {
            Page.ReachedEnd.TrySetResult();
            return Page.RequestId == "second" ? Page.AllowResponse.Task : Task.CompletedTask;
        }
    }

    private static ServiceProvider CreateRedirectingPageServices(bool useHybridCache = false, bool trackPersistence = false)
    {
        var services = new ServiceCollection();
        if (useHybridCache)
        {
            services.AddHybridCache();
        }

        var razorComponents = services.AddRazorComponents();
        if (trackPersistence)
        {
            var descriptor = services.Single(service => service.ServiceType == typeof(ICacheViewStore));
            services.AddSingleton<ICacheViewStore>(sp =>
                new PersistenceTrackingCacheViewStore((ICacheViewStore)descriptor.ImplementationFactory!(sp)));
        }

        return razorComponents
            .Services.AddAntiforgery()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment())
            .AddSingleton<IHostEnvironment>(sp => sp.GetRequiredService<IWebHostEnvironment>())
            .AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider())
            .BuildServiceProvider();
    }

    private sealed class PersistenceTrackingCacheViewStore(ICacheViewStore inner) : ICacheViewStore
    {
        private int _completed;

        public TaskCompletionSource TwoEntriesPersisted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ValidateOptions(CacheStoreOptions options) => inner.ValidateOptions(options);

        public async ValueTask<SerializedRenderFragment> GetOrCreateAsync(
            string key,
            Func<CancellationToken, ValueTask<SerializedRenderFragment>> factory,
            CacheStoreOptions options,
            CancellationToken cancellationToken)
        {
            var result = await inner.GetOrCreateAsync(key, factory, options, cancellationToken);
            if (Interlocked.Increment(ref _completed) == 2)
            {
                TwoEntriesPersisted.TrySetResult();
            }

            return result;
        }

        public void Clear() => inner.Clear();

        public void Dispose() => inner.Dispose();
    }

    private static DefaultHttpContext CreateRedirectingPageContext(
        IServiceProvider services,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] Type pageType)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.SetEndpoint(new RouteEndpoint(
            _ => Task.CompletedTask,
            RoutePatternFactory.Parse("/"),
            0,
            new EndpointMetadataCollection(
                new ComponentTypeMetadata(pageType),
                new RootComponentMetadata(pageType),
                new ConfiguredRenderModesMetadata([])),
            "redirecting-page"));
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost");
        context.Request.Path = "/";
        context.Response.Body = new MemoryStream();
        return context;
    }

    private sealed class RedirectingPage : ComponentBase
    {
        private bool _loaded;

        protected override async Task OnInitializedAsync()
        {
            // Yield so the children below are added by a later re-render. A redirect during the initial
            // synchronous render propagates out of BeginRenderingComponent instead of abandoning a diff.
            await Task.Yield();
            _loaded = true;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (_loaded)
            {
                AddRedirectingChildren(builder, sequence: 0);
            }
        }
    }

    private sealed class RedirectingFormPage : ComponentBase
    {
        public const string FormName = "submit-form";

        private bool _submitted;

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "form");
            builder.AddAttribute(1, "method", "post");
            builder.AddAttribute(2, "onsubmit", EventCallback.Factory.Create(this, () => { _submitted = true; }));
            builder.AddNamedEvent("onsubmit", FormName);
            builder.CloseElement();

            if (_submitted)
            {
                AddRedirectingChildren(builder, sequence: 3);
            }
        }
    }

    private static void AddRedirectingChildren(RenderTreeBuilder builder, int sequence)
    {
        builder.OpenComponent<RedirectingChild>(sequence);
        builder.CloseComponent();
        builder.OpenComponent<UninitializedSibling>(sequence + 1);
        builder.CloseComponent();
    }

    private sealed class RedirectingChild : ComponentBase
    {
        [Inject] public NavigationManager Navigation { get; set; } = default!;

        protected override void OnInitialized()
            => Navigation.NavigateTo("/redirected");
    }

    // Never gets initialized: the preceding sibling redirects while the parent's children are being created.
    private sealed class UninitializedSibling : ComponentBase;

    [Fact]
    public async Task Invoker_RejectsPostRequestsWithNonFormDataContentTypesAsync()
    {
        // Arrange
        var services = new ServiceCollection().AddRazorComponents()
                        .Services.AddAntiforgery()
                        .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
                        .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment())
                        .BuildServiceProvider();

        var invoker = new RazorComponentEndpointInvoker(
            new EndpointHtmlRenderer(
                services,
                NullLoggerFactory.Instance),
            NullLogger<RazorComponentEndpointInvoker>.Instance);

        var context = new DefaultHttpContext();
        context.SetEndpoint(new RouteEndpoint(
            ctx => Task.CompletedTask,
            RoutePatternFactory.Parse("/"),
            0,
            new EndpointMetadataCollection(
                // These don't matter
                new ComponentTypeMetadata(typeof(AuthorizeView)),
                new RootComponentMetadata(typeof(AuthorizeView))),
            "test"));
        context.Request.Method = "POST";
        context.Request.ContentType = "application/json";
        context.RequestServices = services;

        // Act
        await invoker.Render(context);

        // Assert
        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
    }

    [Fact]
    public async Task Invoker_HandlesHeadRequestAsync()
    {
        // Arrange
        var services = new ServiceCollection().AddRazorComponents()
                        .Services.AddAntiforgery()
                        .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
                        .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment())
                        .AddSingleton<IHostEnvironment>(sp => sp.GetRequiredService<IWebHostEnvironment>())
                        .BuildServiceProvider();

        var invoker = new RazorComponentEndpointInvoker(
            new EndpointHtmlRenderer(
                services,
                NullLoggerFactory.Instance),
            NullLogger<RazorComponentEndpointInvoker>.Instance);

        var context = new DefaultHttpContext();
        context.SetEndpoint(new RouteEndpoint(
            ctx => Task.CompletedTask,
            RoutePatternFactory.Parse("/"),
            0,
            new EndpointMetadataCollection(
                new ComponentTypeMetadata(typeof(SimpleComponent)),
                new RootComponentMetadata(typeof(SimpleComponent)),
                new ConfiguredRenderModesMetadata(Array.Empty<IComponentRenderMode>())),
            "test"));
        context.Request.Method = "HEAD";
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost");
        context.Request.Path = "/";
        context.Response.Body = new MemoryStream();
        context.RequestServices = services;

        // Act
        await invoker.Render(context);

        // Assert
        // HEAD requests should execute the full request like GET, returning 200 OK with headers.
        // The HTTP server (Kestrel) handles suppressing the response body for HEAD requests.
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.Equal("text/html; charset=utf-8", context.Response.ContentType);
    }

    [Fact]
    public async Task Invoker_PostReturns400_WhenAntiforgeryValidationFeatureIsInvalid()
    {
        var services = new ServiceCollection().AddRazorComponents()
                        .Services.AddAntiforgery()
                        .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
                        .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment())
                        .BuildServiceProvider();

        var invoker = new RazorComponentEndpointInvoker(
            new EndpointHtmlRenderer(services, NullLoggerFactory.Instance),
            NullLogger<RazorComponentEndpointInvoker>.Instance);

        var context = BuildPostContext(services, "name=alice");
        context.Features.Set<IAntiforgeryValidationFeature>(new InvalidAntiforgeryValidationFeature());

        await invoker.Render(context);

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        Assert.Contains("antiforgery token", await ReadBody(context), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Invoker_PostDoesNotFailAntiforgery_WhenAntiforgeryValidationFeatureIsValid()
    {
        var services = new ServiceCollection().AddRazorComponents()
                        .Services.AddAntiforgery()
                        .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
                        .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment())
                        .BuildServiceProvider();

        var invoker = new RazorComponentEndpointInvoker(
            new EndpointHtmlRenderer(services, NullLoggerFactory.Instance),
            NullLogger<RazorComponentEndpointInvoker>.Instance);

        var context = BuildPostContext(services, "name=alice");
        context.Features.Set<IAntiforgeryValidationFeature>(new ValidAntiforgeryValidationFeature());

        await invoker.Render(context);

        Assert.DoesNotContain("antiforgery token", await ReadBody(context), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Invoker_PostDoesNotFailAntiforgery_WhenNoAntiforgeryValidationFeatureIsSet()
    {
        var services = new ServiceCollection().AddRazorComponents()
                        .Services.AddAntiforgery()
                        .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
                        .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment())
                        .BuildServiceProvider();

        var invoker = new RazorComponentEndpointInvoker(
            new EndpointHtmlRenderer(services, NullLoggerFactory.Instance),
            NullLogger<RazorComponentEndpointInvoker>.Instance);

        var context = BuildPostContext(services, "name=alice");

        await invoker.Render(context);

        Assert.DoesNotContain("antiforgery token", await ReadBody(context), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string> ReadBody(HttpContext context)
    {
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);
        return await reader.ReadToEndAsync();
    }

    private static DefaultHttpContext BuildPostContext(IServiceProvider services, string formBody)
    {
        var context = new DefaultHttpContext();
        context.SetEndpoint(new RouteEndpoint(
            ctx => Task.CompletedTask,
            RoutePatternFactory.Parse("/"),
            0,
            new EndpointMetadataCollection(
                new ComponentTypeMetadata(typeof(SimpleComponent)),
                new RootComponentMetadata(typeof(SimpleComponent)),
                new ConfiguredRenderModesMetadata(Array.Empty<IComponentRenderMode>())),
            "test"));
        context.Request.Method = "POST";
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost");
        context.Request.Path = "/";
        context.Request.ContentType = "application/x-www-form-urlencoded";
        var body = Encoding.UTF8.GetBytes(formBody);
        context.Request.Body = new MemoryStream(body);
        context.Request.ContentLength = body.Length;
        context.Response.Body = new MemoryStream();
        context.RequestServices = services;
        return context;
    }

    private sealed class InvalidAntiforgeryValidationFeature : IAntiforgeryValidationFeature
    {
        public bool IsValid => false;
        public Exception? Error { get; } = new AntiforgeryValidationException("invalid");
    }

    private sealed class ValidAntiforgeryValidationFeature : IAntiforgeryValidationFeature
    {
        public bool IsValid => true;
        public Exception? Error => null;
    }

    private class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string WebRootPath { get => throw new NotImplementedException(); set => throw new NotImplementedException(); }
        public IFileProvider WebRootFileProvider { get => new NullFileProvider(); set => throw new NotImplementedException(); }
        public string EnvironmentName { get => "Development"; set => throw new NotImplementedException(); }
        public string ApplicationName { get => "Test"; set => throw new NotImplementedException(); }
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get => throw new NotImplementedException(); set => throw new NotImplementedException(); }
    }
}
