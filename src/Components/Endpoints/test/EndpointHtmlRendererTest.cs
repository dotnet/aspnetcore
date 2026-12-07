// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Endpoints.Forms;
using Microsoft.AspNetCore.Components.Endpoints.Tests.TestComponents;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Forms.Mapping;
using Microsoft.AspNetCore.Components.Infrastructure;
using Microsoft.AspNetCore.Components.Reflection;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Test.Helpers;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.DotNet.RemoteExecutor;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.JSInterop;
using Moq;

namespace Microsoft.AspNetCore.Components.Endpoints;

public class EndpointHtmlRendererTest
{
    private const string MarkerPrefix = "<!--Blazor:";
    private const string PrerenderedComponentPattern = "^<!--Blazor:(?<preamble>.*?)-->(?<content>.+?)<!--Blazor:(?<epilogue>.*?)-->$";
    private const string BrowserConfigurationPattern = "^<!--Blazor-Configuration:(.*?)-->";
    private const string ComponentPattern = "^<!--Blazor:(.*?)-->$";

    private static readonly IDataProtectionProvider _dataprotectorProvider = new EphemeralDataProtectionProvider();

    private readonly IServiceProvider _services = CreateDefaultServiceCollection().BuildServiceProvider();
    private readonly TestEndpointHtmlRenderer renderer;

    public EndpointHtmlRendererTest()
    {
        renderer = GetEndpointHtmlRenderer();
    }

    [Fact]
    public async Task CacheView_AsyncParentRerendersBeforeHtmlEmission_PersistsCapturedContent()
    {
        var services = CreateDefaultServiceCollection();
        services.AddLogging();
        services.AddSingleton<ICacheViewStore, MemoryCacheViewStore>();
        services.AddScoped<CacheViewService>();
        services.AddScoped<EndpointHtmlRenderer>(sp => GetEndpointHtmlRenderer(sp));
        services.AddCascadingValue(sp => sp.GetRequiredService<EndpointHtmlRenderer>().HttpContext);
        services.AddScoped<NavigationManager, HttpNavigationManager>();
        services.AddScoped<ComponentStatePersistenceManager>();
        services.AddScoped(sp => sp.GetRequiredService<ComponentStatePersistenceManager>().State);
        await using var provider = services.BuildServiceProvider();

        async Task<string> RenderRequestAsync(string marker)
        {
            await using var scope = provider.CreateAsyncScope();
            var requestRenderer = scope.ServiceProvider.GetRequiredService<EndpointHtmlRenderer>();
            var context = GetHttpContext(new DefaultHttpContext { RequestServices = scope.ServiceProvider });
            context.Request.Method = HttpMethods.Get;
            var firstRender = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var finishInitialization = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(AsyncCacheViewParent.Marker)] = marker,
                [nameof(AsyncCacheViewParent.FirstRender)] = firstRender,
                [nameof(AsyncCacheViewParent.FinishInitialization)] = finishInitialization.Task,
            });

            var rendering = requestRenderer.Dispatcher.InvokeAsync(async () => await requestRenderer.PrerenderComponentAsync(
                context, typeof(AsyncCacheViewParent), null, parameters));
            var started = await Task.WhenAny(firstRender.Task, rendering).WaitAsync(TimeSpan.FromSeconds(10));
            if (started == rendering)
            {
                await rendering;
            }
            await firstRender.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await requestRenderer.Dispatcher.InvokeAsync(() => finishInitialization.SetResult());
            var result = await rendering.WaitAsync(TimeSpan.FromSeconds(10));
            var writer = new StringWriter();
            await requestRenderer.Dispatcher.InvokeAsync(() => result.WriteTo(writer, HtmlEncoder.Default));
            return writer.ToString();
        }

        var firstHtml = await RenderRequestAsync("first-request-marker");
        Assert.Equal("<p>first-request-marker</p>", firstHtml);

        var secondHtml = await RenderRequestAsync("second-request-marker");
        Assert.Equal(firstHtml, secondHtml);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CacheView_AsyncParentChangesKeyBeforeHtmlEmission_ReleasesOriginalCapture(bool varyBy)
    {
        var services = CreateDefaultServiceCollection();
        services.AddLogging();
        services.AddSingleton<ICacheViewStore, MemoryCacheViewStore>();
        services.AddScoped<CacheViewService>();
        services.AddScoped<EndpointHtmlRenderer>(sp => GetEndpointHtmlRenderer(sp));
        services.AddCascadingValue(sp => sp.GetRequiredService<EndpointHtmlRenderer>().HttpContext);
        services.AddScoped<NavigationManager, HttpNavigationManager>();
        services.AddScoped<ComponentStatePersistenceManager>();
        services.AddScoped(sp => sp.GetRequiredService<ComponentStatePersistenceManager>().State);
        await using var provider = services.BuildServiceProvider();

        async Task<string> RenderRequestAsync(string initialKey, string finalKey, string marker)
        {
            await using var scope = provider.CreateAsyncScope();
            var requestRenderer = scope.ServiceProvider.GetRequiredService<EndpointHtmlRenderer>();
            var context = GetHttpContext(new DefaultHttpContext { RequestServices = scope.ServiceProvider });
            context.Request.Method = HttpMethods.Get;
            var firstRender = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var finishInitialization = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<SerializedRenderFragment> originalCapture = null;
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(AsyncCacheViewParent.Marker)] = marker,
                [nameof(AsyncCacheViewParent.FirstRender)] = firstRender,
                [nameof(AsyncCacheViewParent.FinishInitialization)] = finishInitialization.Task,
                [nameof(AsyncCacheViewParent.InitialKey)] = initialKey,
                [nameof(AsyncCacheViewParent.FinalKey)] = finalKey,
                [nameof(AsyncCacheViewParent.UseVaryBy)] = varyBy,
                [nameof(AsyncCacheViewParent.CaptureReference)] = (Action<CacheView>)(view => originalCapture = view.RenderState?.PendingStoreTask),
            });

            var rendering = requestRenderer.Dispatcher.InvokeAsync(async () => await requestRenderer.PrerenderComponentAsync(
                context, typeof(AsyncCacheViewParent), null, parameters));
            var started = await Task.WhenAny(firstRender.Task, rendering).WaitAsync(TimeSpan.FromSeconds(10));
            if (started == rendering)
            {
                await rendering;
            }
            await firstRender.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await requestRenderer.Dispatcher.InvokeAsync(() => finishInitialization.SetResult());
            var result = await rendering.WaitAsync(TimeSpan.FromSeconds(10));
            var writer = new StringWriter();
            await requestRenderer.Dispatcher.InvokeAsync(() => result.WriteTo(writer, HtmlEncoder.Default));
            if (initialKey != finalKey)
            {
                Assert.NotNull(originalCapture);
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => originalCapture.WaitAsync(TimeSpan.FromSeconds(10)));
            }
            else if (originalCapture is not null)
            {
                await originalCapture.WaitAsync(TimeSpan.FromSeconds(10));
            }
            return writer.ToString();
        }

        Assert.Equal("<p>final-marker</p>", await RenderRequestAsync("initial", "final", "final-marker"));
        Assert.Equal("<p>original-key-marker</p>", await RenderRequestAsync("initial", "initial", "original-key-marker"));
        Assert.Equal("<p>final-marker</p>", await RenderRequestAsync("final", "final", "must-not-render"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CacheView_AsyncParentReturnsToOriginalKeyBeforeHtmlEmission_PersistsCapturedContent(bool varyBy)
    {
        var services = CreateDefaultServiceCollection();
        services.AddLogging();
        services.AddSingleton<ICacheViewStore, MemoryCacheViewStore>();
        services.AddScoped<CacheViewService>();
        services.AddScoped<EndpointHtmlRenderer>(sp => GetEndpointHtmlRenderer(sp));
        services.AddCascadingValue(sp => sp.GetRequiredService<EndpointHtmlRenderer>().HttpContext);
        services.AddScoped<NavigationManager, HttpNavigationManager>();
        services.AddScoped<ComponentStatePersistenceManager>();
        services.AddScoped(sp => sp.GetRequiredService<ComponentStatePersistenceManager>().State);
        await using var provider = services.BuildServiceProvider();

        async Task<string> RenderRequestAsync(string marker)
        {
            await using var scope = provider.CreateAsyncScope();
            var requestRenderer = scope.ServiceProvider.GetRequiredService<EndpointHtmlRenderer>();
            var context = GetHttpContext(new DefaultHttpContext { RequestServices = scope.ServiceProvider });
            context.Request.Method = HttpMethods.Get;
            var firstRender = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var middleRender = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var changeKey = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var finishInitialization = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            CacheView cacheView = null;
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(RoundTripCacheViewParent.Marker)] = marker,
                [nameof(RoundTripCacheViewParent.UseVaryBy)] = varyBy,
                [nameof(RoundTripCacheViewParent.FirstRender)] = firstRender,
                [nameof(RoundTripCacheViewParent.MiddleRender)] = middleRender,
                [nameof(RoundTripCacheViewParent.ChangeKey)] = changeKey.Task,
                [nameof(RoundTripCacheViewParent.FinishInitialization)] = finishInitialization.Task,
                [nameof(RoundTripCacheViewParent.CaptureReference)] = (Action<CacheView>)(view => cacheView = view),
            });

            var rendering = requestRenderer.Dispatcher.InvokeAsync(async () => await requestRenderer.PrerenderComponentAsync(
                context, typeof(RoundTripCacheViewParent), null, parameters));
            await firstRender.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var originalKey = await requestRenderer.Dispatcher.InvokeAsync(() => cacheView.RenderState.Key);
            await requestRenderer.Dispatcher.InvokeAsync(() => changeKey.SetResult());
            await middleRender.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await requestRenderer.Dispatcher.InvokeAsync(async () =>
            {
                Assert.NotEqual(originalKey, cacheView.RenderState.Key);
                var duplicate = new CacheView
                {
                    CacheKey = varyBy ? null : "A",
                    VaryBy = varyBy ? "A" : null,
                    TreePositionKeyFactory = () => cacheView.TreePositionKey,
                };
                var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => scope.ServiceProvider.GetRequiredService<CacheViewService>().PrepareAsync(duplicate, context));
                Assert.Contains("distinct cache key", exception.Message);
                finishInitialization.SetResult();
            });
            var result = await rendering.WaitAsync(TimeSpan.FromSeconds(10));
            var writer = new StringWriter();
            await requestRenderer.Dispatcher.InvokeAsync(() =>
            {
                Assert.Equal(originalKey, cacheView.RenderState.Key);
                result.WriteTo(writer, HtmlEncoder.Default);
            });

            return writer.ToString();
        }

        Assert.Equal("<p>final-marker</p>", await RenderRequestAsync("final-marker"));
        Assert.Equal("<p>final-marker</p>", await RenderRequestAsync("must-not-render"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CacheView_AbandonedCapture_RendersWaitingRequestFresh(bool varyBy)
        => AssertAbandonedCaptureAsync(varyBy, abortWaiter: false);

    [Fact]
    public Task CacheView_AbandonedCapture_DoesNotIgnoreWaitingRequestAbort()
        => AssertAbandonedCaptureAsync(varyBy: false, abortWaiter: true);

    private async Task AssertAbandonedCaptureAsync(bool varyBy, bool abortWaiter)
    {
        var services = CreateDefaultServiceCollection();
        services.AddLogging();
        services.AddSingleton<MemoryCacheViewStore>();
        services.AddSingleton<JoiningCacheViewStore>();
        services.AddSingleton<ICacheViewStore>(sp => sp.GetRequiredService<JoiningCacheViewStore>());
        services.AddScoped<CacheViewService>();
        services.AddScoped<EndpointHtmlRenderer>(sp => GetEndpointHtmlRenderer(sp));
        services.AddCascadingValue(sp => sp.GetRequiredService<EndpointHtmlRenderer>().HttpContext);
        services.AddScoped<NavigationManager, HttpNavigationManager>();
        services.AddScoped<ComponentStatePersistenceManager>();
        services.AddScoped(sp => sp.GetRequiredService<ComponentStatePersistenceManager>().State);
        await using var provider = services.BuildServiceProvider();
        var store = provider.GetRequiredService<JoiningCacheViewStore>();
        var finishCreator = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var waiterAbort = new CancellationTokenSource();

        async Task<string> RenderAsync(string initialKey, string finalKey, string marker, Task initialization, CancellationToken cancellationToken = default)
        {
            await using var scope = provider.CreateAsyncScope();
            var requestRenderer = scope.ServiceProvider.GetRequiredService<EndpointHtmlRenderer>();
            var context = GetHttpContext(new DefaultHttpContext { RequestServices = scope.ServiceProvider });
            context.Request.Method = HttpMethods.Get;
            context.RequestAborted = cancellationToken;
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(AsyncCacheViewParent.Marker)] = marker,
                [nameof(AsyncCacheViewParent.FirstRender)] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
                [nameof(AsyncCacheViewParent.FinishInitialization)] = initialization,
                [nameof(AsyncCacheViewParent.InitialKey)] = initialKey,
                [nameof(AsyncCacheViewParent.FinalKey)] = finalKey,
                [nameof(AsyncCacheViewParent.UseVaryBy)] = varyBy,
            });
            return await requestRenderer.Dispatcher.InvokeAsync(async () =>
            {
                var result = await requestRenderer.PrerenderComponentAsync(context, typeof(AsyncCacheViewParent), null, parameters);
                var writer = new StringWriter();
                result.WriteTo(writer, HtmlEncoder.Default);
                return writer.ToString();
            });
        }

        var creator = RenderAsync("original", "final", "creator-final", finishCreator.Task);
        await store.CreatorStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var waiter = RenderAsync("original", "original", "waiter", Task.CompletedTask, waiterAbort.Token);
        await store.WaiterJoined.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(waiter.IsCompleted);
        if (abortWaiter)
        {
            waiterAbort.Cancel();
            await store.WaiterFinished.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finishCreator.SetResult();
        Assert.Equal("<p>creator-final</p>", await creator.WaitAsync(TimeSpan.FromSeconds(10)));
        var waiterHtml = await waiter.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(abortWaiter ? "" : "<p>waiter</p>", waiterHtml);

        await store.CreatorFinished.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("<p>original-fresh</p>", await RenderAsync("original", "original", "original-fresh", Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("<p>original-fresh</p>", await RenderAsync("original", "original", "must-not-render", Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("<p>creator-final</p>", await RenderAsync("final", "final", "must-not-render", Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Theory]
    [InlineData("A")]
    [InlineData("C")]
    public async Task CacheView_OverlappingPreparations_PersistsLatestContent(string finalKey)
    {
        var services = CreateDefaultServiceCollection();
        services.AddLogging();
        services.AddSingleton<MemoryCacheViewStore>();
        services.AddSingleton<DelayedAbandonmentCacheViewStore>();
        services.AddSingleton<ICacheViewStore>(
            sp => sp.GetRequiredService<DelayedAbandonmentCacheViewStore>());
        services.AddScoped<CacheViewService>();
        services.AddScoped<EndpointHtmlRenderer>(sp => GetEndpointHtmlRenderer(sp));
        services.AddCascadingValue(
            sp => sp.GetRequiredService<EndpointHtmlRenderer>().HttpContext);
        services.AddScoped<NavigationManager, HttpNavigationManager>();
        services.AddScoped<ComponentStatePersistenceManager>();
        services.AddScoped(sp => sp.GetRequiredService<ComponentStatePersistenceManager>().State);
        await using var provider = services.BuildServiceProvider();

        var store = provider.GetRequiredService<DelayedAbandonmentCacheViewStore>();
        var finishInitialization =
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRender =
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var scope = provider.CreateAsyncScope();
        var requestRenderer = scope.ServiceProvider.GetRequiredService<EndpointHtmlRenderer>();
        var context = GetHttpContext(
            new DefaultHttpContext { RequestServices = scope.ServiceProvider });
        context.Request.Method = HttpMethods.Get;

        OverlappingCacheViewParent parent = null;
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object>
        {
            [nameof(OverlappingCacheViewParent.Key)] = "A",
            [nameof(OverlappingCacheViewParent.Marker)] = "initial-marker",
            [nameof(OverlappingCacheViewParent.Initialization)] = finishInitialization.Task,
            [nameof(OverlappingCacheViewParent.FirstRender)] = firstRender,
            [nameof(OverlappingCacheViewParent.CaptureParent)] =
                (Action<OverlappingCacheViewParent>)(component => parent = component),
        });

        var rendering = requestRenderer.Dispatcher.InvokeAsync(
            async () => await requestRenderer.PrerenderComponentAsync(
                context, typeof(OverlappingCacheViewParent), null, parameters));

        try
        {
            await firstRender.Task.WaitAsync(TimeSpan.FromSeconds(10));

            await requestRenderer.Dispatcher.InvokeAsync(
                () => parent.Update("B", "middle-marker"));

            await store.CleanupStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

            await requestRenderer.Dispatcher.InvokeAsync(
                () => parent.Update("A", "returning-marker"));

            // Submit another parent render while returning A still awaits cleanup.
            await requestRenderer.Dispatcher.InvokeAsync(
                () => parent.Update(finalKey, "latest-marker"));

            await requestRenderer.Dispatcher.InvokeAsync(() =>
            {
                Assert.Equal(4, parent.RenderCount);
                Assert.False(rendering.IsCompleted);
                finishInitialization.SetResult();
            });

            store.ReleaseCleanup.TrySetResult();

            var result = await rendering.WaitAsync(TimeSpan.FromSeconds(10));
            var writer = new StringWriter();
            await requestRenderer.Dispatcher.InvokeAsync(
                () => result.WriteTo(writer, HtmlEncoder.Default));

            Assert.Equal("<p>latest-marker</p>", writer.ToString());

            await using var replayScope = provider.CreateAsyncScope();
            var replayRenderer =
                replayScope.ServiceProvider.GetRequiredService<EndpointHtmlRenderer>();
            var replayContext = GetHttpContext(
                new DefaultHttpContext { RequestServices = replayScope.ServiceProvider });
            replayContext.Request.Method = HttpMethods.Get;

            var replayParameters = ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(OverlappingCacheViewParent.Key)] = finalKey,
                [nameof(OverlappingCacheViewParent.Marker)] = "must-not-render",
                [nameof(OverlappingCacheViewParent.Initialization)] = Task.CompletedTask,
            });

            var replayHtml = await replayRenderer.Dispatcher.InvokeAsync(async () =>
            {
                var replayResult = await replayRenderer.PrerenderComponentAsync(
                    replayContext, typeof(OverlappingCacheViewParent), null, replayParameters);
                var replayWriter = new StringWriter();
                replayResult.WriteTo(replayWriter, HtmlEncoder.Default);

                return replayWriter.ToString();
            }).WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal("<p>latest-marker</p>", replayHtml);
        }
        finally
        {
            finishInitialization.TrySetResult();
            store.ReleaseCleanup.TrySetResult();
        }
    }

    [Fact]
    public async Task CacheView_ReenabledBeforeFactoryElection_PersistsLatestContent()
    {
        var services = CreateDefaultServiceCollection();
        services.AddLogging();
        services.AddSingleton<MemoryCacheViewStore>();
        services.AddSingleton<DelayedElectionCacheViewStore>();
        services.AddSingleton<ICacheViewStore>(sp => sp.GetRequiredService<DelayedElectionCacheViewStore>());
        services.AddScoped<CacheViewService>();
        services.AddScoped<EndpointHtmlRenderer>(sp => GetEndpointHtmlRenderer(sp));
        services.AddCascadingValue(sp => sp.GetRequiredService<EndpointHtmlRenderer>().HttpContext);
        services.AddScoped<NavigationManager, HttpNavigationManager>();
        services.AddScoped<ComponentStatePersistenceManager>();
        services.AddScoped(sp => sp.GetRequiredService<ComponentStatePersistenceManager>().State);
        await using var provider = services.BuildServiceProvider();
        var store = provider.GetRequiredService<DelayedElectionCacheViewStore>();
        var finishInitialization = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<string> RenderRequestAsync(bool toggleEnabled)
        {
            await using var scope = provider.CreateAsyncScope();
            var requestRenderer = scope.ServiceProvider.GetRequiredService<EndpointHtmlRenderer>();
            var context = GetHttpContext(new DefaultHttpContext { RequestServices = scope.ServiceProvider });
            context.Request.Method = HttpMethods.Get;
            OverlappingCacheViewParent parent = null;
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(OverlappingCacheViewParent.Key)] = "A",
                [nameof(OverlappingCacheViewParent.Marker)] = toggleEnabled ? "initial-marker" : "must-not-render",
                [nameof(OverlappingCacheViewParent.Initialization)] = toggleEnabled ? finishInitialization.Task : Task.CompletedTask,
                [nameof(OverlappingCacheViewParent.CaptureParent)] = (Action<OverlappingCacheViewParent>)(component => parent = component),
            });
            var rendering = requestRenderer.Dispatcher.InvokeAsync(async () => await requestRenderer.PrerenderComponentAsync(
                context, typeof(OverlappingCacheViewParent), null, parameters));
            if (toggleEnabled)
            {
                await store.LookupStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await requestRenderer.Dispatcher.InvokeAsync(() => parent.SetEnabled(false, "disabled-marker"));
                await requestRenderer.Dispatcher.InvokeAsync(() => parent.SetEnabled(true, "latest-marker"));
                Assert.False(rendering.IsCompleted);
                store.ReleaseLookup.TrySetResult();
                await requestRenderer.Dispatcher.InvokeAsync(() => finishInitialization.TrySetResult());
            }

            var result = await rendering.WaitAsync(TimeSpan.FromSeconds(10));
            var writer = new StringWriter();
            await requestRenderer.Dispatcher.InvokeAsync(() => result.WriteTo(writer, HtmlEncoder.Default));

            return writer.ToString();
        }

        try
        {
            Assert.Equal("<p>latest-marker</p>", await RenderRequestAsync(toggleEnabled: true));
            Assert.Equal("<p>latest-marker</p>", await RenderRequestAsync(toggleEnabled: false));
        }
        finally
        {
            store.ReleaseLookup.TrySetResult();
            finishInitialization.TrySetResult();
        }
    }

    private sealed class DelayedElectionCacheViewStore(MemoryCacheViewStore inner) : ICacheViewStore
    {
        private int _calls;

        public TaskCompletionSource LookupStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseLookup { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<SerializedRenderFragment> GetOrCreateAsync(
            string key,
            Func<CancellationToken, ValueTask<SerializedRenderFragment>> factory,
            CacheStoreOptions options,
            CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                LookupStarted.TrySetResult();
                await ReleaseLookup.Task.WaitAsync(cancellationToken);
            }

            return await inner.GetOrCreateAsync(key, factory, options, cancellationToken);
        }

        public void Dispose() { }
    }

    private sealed class DelayedAbandonmentCacheViewStore(MemoryCacheViewStore inner)
        : ICacheViewStore
    {
        private int _calls;

        public TaskCompletionSource CleanupStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource ReleaseCleanup { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<SerializedRenderFragment> GetOrCreateAsync(
            string key,
            Func<CancellationToken, ValueTask<SerializedRenderFragment>> factory,
            CacheStoreOptions options,
            CancellationToken cancellationToken)
        {
            var delayAbandonment = Interlocked.Increment(ref _calls) == 1;

            try
            {
                return await inner.GetOrCreateAsync(
                    key, factory, options, cancellationToken);
            }
            catch (OperationCanceledException) when (
                delayAbandonment && !cancellationToken.IsCancellationRequested)
            {
                // Hold the original creator's returned operation, not a waiter.
                CleanupStarted.TrySetResult();
                await ReleaseCleanup.Task;
                throw;
            }
        }

        public void Dispose() { }
    }

    private sealed class OverlappingCacheViewParent : ComponentBase
    {
        private bool _enabled = true;

        [Parameter] public string Key { get; set; }
        [Parameter] public string Marker { get; set; }
        [Parameter] public Task Initialization { get; set; }
        [Parameter] public TaskCompletionSource FirstRender { get; set; }
        [Parameter] public Action<OverlappingCacheViewParent> CaptureParent { get; set; }

        public int RenderCount { get; private set; }

        protected override async Task OnInitializedAsync()
        {
            await Initialization;
        }

        public void Update(string key, string marker)
        {
            Key = key;
            Marker = marker;
            StateHasChanged();
        }

        public void SetEnabled(bool enabled, string marker)
        {
            _enabled = enabled;
            Marker = marker;
            StateHasChanged();
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            var renderedMarker = Marker;

            builder.OpenComponent<CacheView>(0);
            builder.AddComponentParameter(1, nameof(CacheView.CacheKey), Key);
            builder.AddComponentParameter(
                2, nameof(CacheView.ChildContent), (RenderFragment)(content =>
                {
                    content.OpenElement(0, "p");
                    content.AddContent(1, renderedMarker);
                    content.CloseElement();
                }));
            builder.AddComponentParameter(3, nameof(CacheView.Enabled), _enabled);
            builder.CloseComponent();

            RenderCount++;
            CaptureParent?.Invoke(this);
            FirstRender?.TrySetResult();
        }
    }

    private sealed class JoiningCacheViewStore(MemoryCacheViewStore inner) : ICacheViewStore
    {
        private int _creatorCount;

        public TaskCompletionSource CreatorStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CreatorFinished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource WaiterJoined { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource WaiterFinished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<SerializedRenderFragment> GetOrCreateAsync(string key, Func<CancellationToken, ValueTask<SerializedRenderFragment>> factory, CacheStoreOptions options, CancellationToken cancellationToken)
        {
            var factoryStarted = false;
            var originalCreator = false;
            var pending = inner.GetOrCreateAsync(key, ct =>
            {
                factoryStarted = true;
                originalCreator = Interlocked.Increment(ref _creatorCount) == 1;
                CreatorStarted.TrySetResult();
                return factory(ct);
            }, options, cancellationToken);
            // MemoryCacheViewStore invokes the elected factory synchronously before its first await.
            var joined = !factoryStarted && !pending.IsCompleted;
            if (joined)
            {
                WaiterJoined.TrySetResult();
            }
            try
            {
                return await pending;
            }
            finally
            {
                if (joined)
                {
                    WaiterFinished.TrySetResult();
                }
                else if (originalCreator)
                {
                    CreatorFinished.TrySetResult();
                }
            }
        }

        public void Dispose() { }
    }

    private sealed class RoundTripCacheViewParent : ComponentBase
    {
        private int _stage;

        [Parameter] public string Marker { get; set; }
        [Parameter] public bool UseVaryBy { get; set; }
        [Parameter] public TaskCompletionSource FirstRender { get; set; }
        [Parameter] public TaskCompletionSource MiddleRender { get; set; }
        [Parameter] public Task ChangeKey { get; set; }
        [Parameter] public Task FinishInitialization { get; set; }
        [Parameter] public Action<CacheView> CaptureReference { get; set; }

        protected override async Task OnInitializedAsync()
        {
            await ChangeKey;
            _stage = 1;
            StateHasChanged();
            await FinishInitialization;
            _stage = 2;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<CacheView>(0);
            builder.AddComponentParameter(1, UseVaryBy ? nameof(CacheView.VaryBy) : nameof(CacheView.CacheKey), _stage == 1 ? "B" : "A");
            builder.AddComponentParameter(2, nameof(CacheView.ChildContent), (RenderFragment)(content =>
            {
                content.OpenElement(0, "p");
                content.AddContent(1, _stage == 2 ? Marker : "initializing");
                content.CloseElement();
            }));
            builder.AddComponentReferenceCapture(3, instance => CaptureReference((CacheView)instance));
            builder.CloseComponent();
            if (_stage == 0)
            {
                FirstRender.TrySetResult();
            }
            else if (_stage == 1)
            {
                MiddleRender.TrySetResult();
            }
        }
    }

    private sealed class AsyncCacheViewParent : ComponentBase
    {
        private bool _initialized;

        [Parameter] public string Marker { get; set; }
        [Parameter] public TaskCompletionSource FirstRender { get; set; }
        [Parameter] public Task FinishInitialization { get; set; }
        [Parameter] public string InitialKey { get; set; }
        [Parameter] public string FinalKey { get; set; }
        [Parameter] public bool UseVaryBy { get; set; }
        [Parameter] public Action<CacheView> CaptureReference { get; set; }

        protected override async Task OnInitializedAsync()
        {
            await FinishInitialization;
            _initialized = true;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<CacheView>(0);
            builder.AddComponentParameter(1, nameof(CacheView.ChildContent), (RenderFragment)(content =>
            {
                content.OpenElement(0, "p");
                content.AddContent(1, _initialized ? Marker : "initializing");
                content.CloseElement();
            }));
            builder.AddComponentParameter(2, UseVaryBy ? nameof(CacheView.VaryBy) : nameof(CacheView.CacheKey), _initialized ? FinalKey : InitialKey);
            builder.AddComponentReferenceCapture(3, instance => CaptureReference?.Invoke((CacheView)instance));
            builder.CloseComponent();
            FirstRender.TrySetResult();
        }
    }

    [Fact]
    public async Task DoesNotRenderAfterRendererStopped()
    {
        var httpContext = GetHttpContext();
        var writer = new StringWriter();

        var component = new StoppingRendererComponent();
        var id = renderer.AssignRootComponentId(component);
        var initialRenderOperation = renderer.Dispatcher.InvokeAsync(
            () => renderer.RenderRootComponentAsync(id, ParameterView.Empty));

        renderer.SignalRendererToFinishRendering();
        component.TaskCompletionSource.SetResult(false);
        await initialRenderOperation;
        int initialRenderCount = renderer.RenderCount;

        await renderer.Dispatcher.InvokeAsync(() => renderer.RenderRootComponentAsync(id, ParameterView.Empty));
        Assert.Equal(initialRenderCount, renderer.RenderCount);
    }

    [Fact]
    public async Task CanRender_ParameterlessComponent_ClientMode()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var writer = new StringWriter();

        // Act
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(SimpleComponent), new InteractiveWebAssemblyRenderMode(prerender: false), ParameterView.Empty);
        await renderer.Dispatcher.InvokeAsync(() => result.WriteTo(writer, HtmlEncoder.Default));
        var content = writer.ToString();
        content = AssertAndStripBrowserConfiguration(content);
        var match = Regex.Match(content, ComponentPattern);

        // Assert
        Assert.True(match.Success);
        var marker = JsonSerializer.Deserialize<ComponentMarker>(match.Groups[1].Value, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Null(marker.PrerenderId);
        Assert.Equal("webassembly", marker.Type);
        Assert.Equal(typeof(SimpleComponent).Assembly.GetName().Name, marker.Assembly);
        Assert.Equal(typeof(SimpleComponent).FullName, marker.TypeName);
        Assert.DoesNotContain(httpContext.Items.Values, value => value is InvokedRenderModes);
    }

    [Fact]
    public async Task CanPreload_WebAssembly_ResourceAssets()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var writer = new StringWriter();

        httpContext.SetEndpoint(
            new Endpoint(
                ctx => Task.CompletedTask,
                new EndpointMetadataCollection([
                    new ResourcePreloadCollection(
                        new ResourceAssetCollection([
                            new ResourceAsset("second.js", [
                                new ResourceAssetProperty("preloadrel", "preload"),
                                new ResourceAssetProperty("preloadas", "script"),
                                new ResourceAssetProperty("preloadpriority", "high"),
                                new ResourceAssetProperty("preloadcrossorigin", "anonymous"),
                                new ResourceAssetProperty("integrity", "abcd"),
                                new ResourceAssetProperty("preloadorder", "2"),
                                new ResourceAssetProperty("preloadgroup", "webassembly")
                            ]),
                            new ResourceAsset("first.js", [
                                new ResourceAssetProperty("preloadrel", "preload"),
                                new ResourceAssetProperty("preloadas", "script"),
                                new ResourceAssetProperty("preloadpriority", "high"),
                                new ResourceAssetProperty("preloadcrossorigin", "anonymous"),
                                new ResourceAssetProperty("integrity", "abcd"),
                                new ResourceAssetProperty("preloadorder", "1"),
                                new ResourceAssetProperty("preloadgroup", "webassembly")
                            ]),
                            new ResourceAsset("preload-nowebassembly.js", [
                                new ResourceAssetProperty("preloadrel", "preload"),
                                new ResourceAssetProperty("preloadas", "script"),
                                new ResourceAssetProperty("preloadpriority", "high"),
                                new ResourceAssetProperty("preloadcrossorigin", "anonymous"),
                                new ResourceAssetProperty("integrity", "abcd"),
                                new ResourceAssetProperty("preloadorder", "1"),
                                new ResourceAssetProperty("preloadgroup", "abcd")
                            ]),
                            new ResourceAsset("nopreload.js", [
                                new ResourceAssetProperty("integrity", "abcd")
                            ])
                        ])
                    )
                ]),
                "TestEndpoint"
            )
        );

        // Act
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(WebAssemblyPreloadWrapper), null, ParameterView.Empty);
        await renderer.Dispatcher.InvokeAsync(() => result.WriteTo(writer, HtmlEncoder.Default));

        // Assert
        var output = writer.ToString();

        Assert.Contains("href=\"first.js\"", output);
        Assert.Contains("href=\"second.js\"", output);
        Assert.DoesNotContain("nopreload.js", output);
        Assert.Contains("rel=\"preload\"", output);
        Assert.Contains("as=\"script\"", output);
        Assert.Contains("fetchpriority=\"high\"", output);
        Assert.Contains("integrity=\"abcd\"", output);
    }

    [Fact]
    public async Task CanPrerender_ParameterlessComponent_ClientMode()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var writer = new StringWriter();

        // Act
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(SimpleComponent), RenderMode.InteractiveWebAssembly, ParameterView.Empty);
        await renderer.Dispatcher.InvokeAsync(() => result.WriteTo(writer, HtmlEncoder.Default));
        var content = writer.ToString();
        content = AssertAndStripBrowserConfiguration(content);
        var match = Regex.Match(content, PrerenderedComponentPattern, RegexOptions.Multiline);

        // Assert
        Assert.True(match.Success);
        var preamble = match.Groups["preamble"].Value;
        var preambleMarker = JsonSerializer.Deserialize<ComponentMarker>(preamble, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.NotNull(preambleMarker.PrerenderId);
        Assert.Equal("webassembly", preambleMarker.Type);
        Assert.Equal(typeof(SimpleComponent).Assembly.GetName().Name, preambleMarker.Assembly);
        Assert.Equal(typeof(SimpleComponent).FullName, preambleMarker.TypeName);

        var prerenderedContent = match.Groups["content"].Value;
        Assert.Equal("<h1>Hello from SimpleComponent</h1>", prerenderedContent);

        var epilogue = match.Groups["epilogue"].Value;
        var epilogueMarker = JsonSerializer.Deserialize<ComponentMarker>(epilogue, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(preambleMarker.PrerenderId, epilogueMarker.PrerenderId);
        Assert.Null(epilogueMarker.Assembly);
        Assert.Null(epilogueMarker.TypeName);
        Assert.Null(epilogueMarker.Type);
        Assert.Null(epilogueMarker.ParameterDefinitions);
        Assert.Null(epilogueMarker.ParameterValues);
        var (_, mode) = Assert.Single(httpContext.Items, (kvp) => kvp.Value is InvokedRenderModes);
        var invoked = Assert.IsType<InvokedRenderModes>(mode);
        Assert.Equal(InvokedRenderModes.Mode.WebAssembly, invoked.Value);
    }

    [Fact]
    public async Task CanRender_ComponentWithParameters_ClientMode()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var writer = new StringWriter();

        // Act
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(GreetingComponent),
            new InteractiveWebAssemblyRenderMode(prerender: false),
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                { "Name", "Daniel" }
            }));
        await renderer.Dispatcher.InvokeAsync(() => result.WriteTo(writer, HtmlEncoder.Default));
        var content = writer.ToString();
        content = AssertAndStripBrowserConfiguration(content);
        var match = Regex.Match(content, ComponentPattern);

        // Assert
        Assert.True(match.Success);
        var marker = JsonSerializer.Deserialize<ComponentMarker>(match.Groups[1].Value, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Null(marker.PrerenderId);
        Assert.Equal("webassembly", marker.Type);
        Assert.Equal(typeof(GreetingComponent).Assembly.GetName().Name, marker.Assembly);
        Assert.Equal(typeof(GreetingComponent).FullName, marker.TypeName);

        var parameterDefinition = Assert.Single(
            JsonSerializer.Deserialize<ComponentParameter[]>(Convert.FromBase64String(marker.ParameterDefinitions), WebAssemblyComponentSerializationSettings.JsonSerializationOptions));
        Assert.Equal("Name", parameterDefinition.Name);
        Assert.Equal("System.String", parameterDefinition.TypeName);
        Assert.Equal("System.Private.CoreLib", parameterDefinition.Assembly);

        var value = Assert.Single(JsonSerializer.Deserialize<object[]>(Convert.FromBase64String(marker.ParameterValues), WebAssemblyComponentSerializationSettings.JsonSerializationOptions));
        var rawValue = Assert.IsType<JsonElement>(value);
        Assert.Equal("Daniel", rawValue.GetString());
    }

    [Fact]
    public async Task CanRender_ComponentWithNullParameters_ClientMode()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var writer = new StringWriter();

        // Act
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(GreetingComponent),
            new InteractiveWebAssemblyRenderMode(prerender: false),
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                { "Name", null }
            }));
        await renderer.Dispatcher.InvokeAsync(() => result.WriteTo(writer, HtmlEncoder.Default));
        var content = writer.ToString();
        content = AssertAndStripBrowserConfiguration(content);
        var match = Regex.Match(content, ComponentPattern);

        // Assert
        Assert.True(match.Success);
        var marker = JsonSerializer.Deserialize<ComponentMarker>(match.Groups[1].Value, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Null(marker.PrerenderId);
        Assert.Equal("webassembly", marker.Type);
        Assert.Equal(typeof(GreetingComponent).Assembly.GetName().Name, marker.Assembly);
        Assert.Equal(typeof(GreetingComponent).FullName, marker.TypeName);

        var parameterDefinition = Assert.Single(JsonSerializer.Deserialize<ComponentParameter[]>(Convert.FromBase64String(marker.ParameterDefinitions), WebAssemblyComponentSerializationSettings.JsonSerializationOptions));
        Assert.Equal("Name", parameterDefinition.Name);
        Assert.Null(parameterDefinition.TypeName);
        Assert.Null(parameterDefinition.Assembly);

        var value = Assert.Single(JsonSerializer.Deserialize<object[]>(Convert.FromBase64String(marker.ParameterValues), WebAssemblyComponentSerializationSettings.JsonSerializationOptions));
        Assert.Null(value);
    }

    [Fact]
    public async Task CanPrerender_ComponentWithParameters_ClientMode()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var writer = new StringWriter();

        // Act
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(GreetingComponent),
            RenderMode.InteractiveWebAssembly,
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                { "Name", "Daniel" }
            }));
        await renderer.Dispatcher.InvokeAsync(() => result.WriteTo(writer, HtmlEncoder.Default));
        var content = writer.ToString();
        content = AssertAndStripBrowserConfiguration(content);
        var match = Regex.Match(content, PrerenderedComponentPattern, RegexOptions.Multiline);

        // Assert
        Assert.True(match.Success);
        var preamble = match.Groups["preamble"].Value;
        var preambleMarker = JsonSerializer.Deserialize<ComponentMarker>(preamble, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.NotNull(preambleMarker.PrerenderId);
        Assert.Equal("webassembly", preambleMarker.Type);
        Assert.Equal(typeof(GreetingComponent).Assembly.GetName().Name, preambleMarker.Assembly);
        Assert.Equal(typeof(GreetingComponent).FullName, preambleMarker.TypeName);

        var parameterDefinition = Assert.Single(JsonSerializer.Deserialize<ComponentParameter[]>(Convert.FromBase64String(preambleMarker.ParameterDefinitions), WebAssemblyComponentSerializationSettings.JsonSerializationOptions));
        Assert.Equal("Name", parameterDefinition.Name);
        Assert.Equal("System.String", parameterDefinition.TypeName);
        Assert.Equal("System.Private.CoreLib", parameterDefinition.Assembly);

        var value = Assert.Single(JsonSerializer.Deserialize<object[]>(Convert.FromBase64String(preambleMarker.ParameterValues), WebAssemblyComponentSerializationSettings.JsonSerializationOptions));
        var rawValue = Assert.IsType<JsonElement>(value);
        Assert.Equal("Daniel", rawValue.GetString());

        var prerenderedContent = match.Groups["content"].Value;
        Assert.Equal("<p>Hello Daniel!</p>", prerenderedContent);

        var epilogue = match.Groups["epilogue"].Value;
        var epilogueMarker = JsonSerializer.Deserialize<ComponentMarker>(epilogue, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(preambleMarker.PrerenderId, epilogueMarker.PrerenderId);
        Assert.Null(epilogueMarker.Assembly);
        Assert.Null(epilogueMarker.TypeName);
        Assert.Null(epilogueMarker.Type);
        Assert.Null(epilogueMarker.ParameterDefinitions);
        Assert.Null(epilogueMarker.ParameterValues);
    }

    [Fact]
    public async Task CanPrerender_ComponentWithNullParameters_ClientMode()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var writer = new StringWriter();

        // Act
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(GreetingComponent),
            RenderMode.InteractiveWebAssembly,
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                { "Name", null }
            }));
        await renderer.Dispatcher.InvokeAsync(() => result.WriteTo(writer, HtmlEncoder.Default));
        var content = writer.ToString();
        content = AssertAndStripBrowserConfiguration(content);
        var match = Regex.Match(content, PrerenderedComponentPattern, RegexOptions.Multiline);

        // Assert
        Assert.True(match.Success);
        var preamble = match.Groups["preamble"].Value;
        var preambleMarker = JsonSerializer.Deserialize<ComponentMarker>(preamble, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.NotNull(preambleMarker.PrerenderId);
        Assert.Equal("webassembly", preambleMarker.Type);
        Assert.Equal(typeof(GreetingComponent).Assembly.GetName().Name, preambleMarker.Assembly);
        Assert.Equal(typeof(GreetingComponent).FullName, preambleMarker.TypeName);

        var parameterDefinition = Assert.Single(JsonSerializer.Deserialize<ComponentParameter[]>(Convert.FromBase64String(preambleMarker.ParameterDefinitions), WebAssemblyComponentSerializationSettings.JsonSerializationOptions));
        Assert.Equal("Name", parameterDefinition.Name);
        Assert.Null(parameterDefinition.TypeName);
        Assert.Null(parameterDefinition.Assembly);

        var value = Assert.Single(JsonSerializer.Deserialize<object[]>(Convert.FromBase64String(preambleMarker.ParameterValues), WebAssemblyComponentSerializationSettings.JsonSerializationOptions));
        Assert.Null(value);

        var prerenderedContent = match.Groups["content"].Value;
        Assert.Equal("<p>Hello (null)!</p>", prerenderedContent);

        var epilogue = match.Groups["epilogue"].Value;
        var epilogueMarker = JsonSerializer.Deserialize<ComponentMarker>(epilogue, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(preambleMarker.PrerenderId, epilogueMarker.PrerenderId);
        Assert.Null(epilogueMarker.Assembly);
        Assert.Null(epilogueMarker.TypeName);
        Assert.Null(epilogueMarker.Type);
        Assert.Null(epilogueMarker.ParameterDefinitions);
        Assert.Null(epilogueMarker.ParameterValues);
    }

    [Fact]
    public async Task CanRender_ParameterlessComponent()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var writer = new StringWriter();

        // Act
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(SimpleComponent), null, ParameterView.Empty);
        await renderer.Dispatcher.InvokeAsync(() => result.WriteTo(writer, HtmlEncoder.Default));
        var content = writer.ToString();

        // Assert
        Assert.Equal("<h1>Hello from SimpleComponent</h1>", content);
    }

    [Fact]
    public async Task CanRender_ParameterlessComponent_ServerMode()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var protector = _dataprotectorProvider.CreateProtector(ServerComponentSerializationSettings.DataProtectionProviderPurpose)
            .ToTimeLimitedDataProtector();

        // Act
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(SimpleComponent), new InteractiveServerRenderMode(false), ParameterView.Empty);
        var content = await renderer.Dispatcher.InvokeAsync(() => HtmlContentToString(result));
        content = AssertAndStripBrowserConfiguration(content);
        var match = Regex.Match(content, ComponentPattern);

        // Assert
        Assert.True(match.Success);
        var marker = JsonSerializer.Deserialize<ComponentMarker>(match.Groups[1].Value, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(0, marker.Sequence);
        Assert.Null(marker.PrerenderId);
        Assert.NotNull(marker.Descriptor);
        Assert.Equal("server", marker.Type);

        var unprotectedServerComponent = protector.Unprotect(marker.Descriptor);
        var serverComponent = JsonSerializer.Deserialize<ServerComponent>(unprotectedServerComponent, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(0, serverComponent.Sequence);
        Assert.Equal(typeof(SimpleComponent).Assembly.GetName().Name, serverComponent.AssemblyName);
        Assert.Equal(typeof(SimpleComponent).FullName, serverComponent.TypeName);
        Assert.NotEqual(Guid.Empty, serverComponent.InvocationId);

        Assert.Equal("no-cache, no-store, max-age=0", httpContext.Response.Headers.CacheControl);
        Assert.DoesNotContain(httpContext.Items.Values, value => value is InvokedRenderModes);
    }

    [Fact]
    public async Task CanPrerender_ParameterlessComponent_ServerMode()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var protector = _dataprotectorProvider.CreateProtector(ServerComponentSerializationSettings.DataProtectionProviderPurpose)
            .ToTimeLimitedDataProtector();

        // Act
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(SimpleComponent), RenderMode.InteractiveServer, ParameterView.Empty);
        var content = await renderer.Dispatcher.InvokeAsync(() => HtmlContentToString(result));
        content = AssertAndStripBrowserConfiguration(content);
        var match = Regex.Match(content, PrerenderedComponentPattern, RegexOptions.Multiline);

        // Assert
        Assert.True(match.Success);
        var preamble = match.Groups["preamble"].Value;
        var preambleMarker = JsonSerializer.Deserialize<ComponentMarker>(preamble, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(0, preambleMarker.Sequence);
        Assert.NotNull(preambleMarker.PrerenderId);
        Assert.NotNull(preambleMarker.Descriptor);
        Assert.Equal("server", preambleMarker.Type);

        var unprotectedServerComponent = protector.Unprotect(preambleMarker.Descriptor);
        var serverComponent = JsonSerializer.Deserialize<ServerComponent>(unprotectedServerComponent, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.NotEqual(default, serverComponent);
        Assert.Equal(0, serverComponent.Sequence);
        Assert.Equal(typeof(SimpleComponent).Assembly.GetName().Name, serverComponent.AssemblyName);
        Assert.Equal(typeof(SimpleComponent).FullName, serverComponent.TypeName);
        Assert.NotEqual(Guid.Empty, serverComponent.InvocationId);

        var prerenderedContent = match.Groups["content"].Value;
        Assert.Equal("<h1>Hello from SimpleComponent</h1>", prerenderedContent);

        var epilogue = match.Groups["epilogue"].Value;
        var epilogueMarker = JsonSerializer.Deserialize<ComponentMarker>(epilogue, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(preambleMarker.PrerenderId, epilogueMarker.PrerenderId);
        Assert.Null(epilogueMarker.Sequence);
        Assert.Null(epilogueMarker.Descriptor);
        Assert.Null(epilogueMarker.Type);

        Assert.Equal("no-cache, no-store, max-age=0", httpContext.Response.Headers.CacheControl);
        var (_, mode) = Assert.Single(httpContext.Items, (kvp) => kvp.Value is InvokedRenderModes);
        Assert.Equal(InvokedRenderModes.Mode.Server, ((InvokedRenderModes)mode).Value);
    }

    [Fact]
    public async Task Prerender_ServerAndClientComponentUpdatesInvokedPrerenderModes()
    {
        // Arrange
        var httpContext = GetHttpContext();

        // Act
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object> { { "Name", "SomeName" } });
        var server = await renderer.PrerenderComponentAsync(httpContext, typeof(GreetingComponent), RenderMode.InteractiveServer, parameters);
        var client = await renderer.PrerenderComponentAsync(httpContext, typeof(GreetingComponent), RenderMode.InteractiveWebAssembly, parameters);

        // Assert
        var (_, mode) = Assert.Single(httpContext.Items, (kvp) => kvp.Value is InvokedRenderModes);
        Assert.Equal(InvokedRenderModes.Mode.ServerAndWebAssembly, ((InvokedRenderModes)mode).Value);
    }

    [Fact]
    public async Task CanRenderMultipleServerComponents()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var protector = _dataprotectorProvider.CreateProtector(ServerComponentSerializationSettings.DataProtectionProviderPurpose)
            .ToTimeLimitedDataProtector();

        // Act
        var firstResult = await renderer.PrerenderComponentAsync(httpContext, typeof(SimpleComponent), new InteractiveServerRenderMode(true), ParameterView.Empty);
        var firstComponent = await renderer.Dispatcher.InvokeAsync(() => HtmlContentToString(firstResult));
        firstComponent = AssertAndStripBrowserConfiguration(firstComponent);
        var firstMatch = Regex.Match(firstComponent, PrerenderedComponentPattern, RegexOptions.Multiline);

        var secondResult = await renderer.PrerenderComponentAsync(httpContext, typeof(SimpleComponent), new InteractiveServerRenderMode(false), ParameterView.Empty);
        var secondComponent = await renderer.Dispatcher.InvokeAsync(() => HtmlContentToString(secondResult));
        var secondMatch = Regex.Match(secondComponent, ComponentPattern);

        // Assert
        Assert.True(firstMatch.Success);
        var preamble = firstMatch.Groups["preamble"].Value;
        var preambleMarker = JsonSerializer.Deserialize<ComponentMarker>(preamble, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(0, preambleMarker.Sequence);
        Assert.NotNull(preambleMarker.Descriptor);

        var unprotectedFirstServerComponent = protector.Unprotect(preambleMarker.Descriptor);
        var firstServerComponent = JsonSerializer.Deserialize<ServerComponent>(unprotectedFirstServerComponent, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(0, firstServerComponent.Sequence);
        Assert.NotEqual(Guid.Empty, firstServerComponent.InvocationId);

        Assert.True(secondMatch.Success);
        var marker = secondMatch.Groups[1].Value;
        var markerMarker = JsonSerializer.Deserialize<ComponentMarker>(marker, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(1, markerMarker.Sequence);
        Assert.NotNull(markerMarker.Descriptor);

        var unprotectedSecondServerComponent = protector.Unprotect(markerMarker.Descriptor);
        var secondServerComponent = JsonSerializer.Deserialize<ServerComponent>(unprotectedSecondServerComponent, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(1, secondServerComponent.Sequence);

        Assert.Equal(firstServerComponent.InvocationId, secondServerComponent.InvocationId);
    }

    [Fact]
    public async Task CanRender_ComponentWithParametersObject()
    {
        // Arrange
        var httpContext = GetHttpContext();

        // Act
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object> { { "Name", "SomeName" } });
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(GreetingComponent), null, parameters);

        // Assert
        var content = await renderer.Dispatcher.InvokeAsync(() => HtmlContentToString(result));
        Assert.Equal("<p>Hello SomeName!</p>", content);
    }

    [Fact]
    public async Task CanRender_ComponentWithParameters_ServerMode()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var protector = _dataprotectorProvider.CreateProtector(ServerComponentSerializationSettings.DataProtectionProviderPurpose)
            .ToTimeLimitedDataProtector();

        // Act
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object> { { "Name", "SomeName" } });
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(GreetingComponent), new InteractiveServerRenderMode(false), parameters);
        var content = await renderer.Dispatcher.InvokeAsync(() => HtmlContentToString(result));
        content = AssertAndStripBrowserConfiguration(content);
        var match = Regex.Match(content, ComponentPattern);

        // Assert
        Assert.True(match.Success);
        var marker = JsonSerializer.Deserialize<ComponentMarker>(match.Groups[1].Value, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(0, marker.Sequence);
        Assert.Null(marker.PrerenderId);
        Assert.NotNull(marker.Descriptor);
        Assert.Equal("server", marker.Type);

        var unprotectedServerComponent = protector.Unprotect(marker.Descriptor);
        var serverComponent = JsonSerializer.Deserialize<ServerComponent>(unprotectedServerComponent, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(0, serverComponent.Sequence);
        Assert.Equal(typeof(GreetingComponent).Assembly.GetName().Name, serverComponent.AssemblyName);
        Assert.Equal(typeof(GreetingComponent).FullName, serverComponent.TypeName);
        Assert.NotEqual(Guid.Empty, serverComponent.InvocationId);

        var parameterDefinition = Assert.Single(serverComponent.ParameterDefinitions);
        Assert.Equal("Name", parameterDefinition.Name);
        Assert.Equal("System.String", parameterDefinition.TypeName);
        Assert.Equal("System.Private.CoreLib", parameterDefinition.Assembly);

        var value = Assert.Single(serverComponent.ParameterValues);
        var rawValue = Assert.IsType<JsonElement>(value);
        Assert.Equal("SomeName", rawValue.GetString());
    }

    [Fact]
    public async Task CanRender_ComponentWithNullParameters_ServerMode()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var protector = _dataprotectorProvider.CreateProtector(ServerComponentSerializationSettings.DataProtectionProviderPurpose)
            .ToTimeLimitedDataProtector();

        // Act
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object> { { "Name", null } });
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(GreetingComponent), new InteractiveServerRenderMode(false), parameters);
        var content = await renderer.Dispatcher.InvokeAsync(() => HtmlContentToString(result));
        content = AssertAndStripBrowserConfiguration(content);
        var match = Regex.Match(content, ComponentPattern);

        // Assert
        Assert.True(match.Success);
        var marker = JsonSerializer.Deserialize<ComponentMarker>(match.Groups[1].Value, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(0, marker.Sequence);
        Assert.Null(marker.PrerenderId);
        Assert.NotNull(marker.Descriptor);
        Assert.Equal("server", marker.Type);

        var unprotectedServerComponent = protector.Unprotect(marker.Descriptor);
        var serverComponent = JsonSerializer.Deserialize<ServerComponent>(unprotectedServerComponent, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(0, serverComponent.Sequence);
        Assert.Equal(typeof(GreetingComponent).Assembly.GetName().Name, serverComponent.AssemblyName);
        Assert.Equal(typeof(GreetingComponent).FullName, serverComponent.TypeName);
        Assert.NotEqual(Guid.Empty, serverComponent.InvocationId);

        Assert.NotNull(serverComponent.ParameterDefinitions);
        var parameterDefinition = Assert.Single(serverComponent.ParameterDefinitions);
        Assert.Equal("Name", parameterDefinition.Name);
        Assert.Null(parameterDefinition.TypeName);
        Assert.Null(parameterDefinition.Assembly);

        var value = Assert.Single(serverComponent.ParameterValues);
        Assert.Null(value);
    }

    [Fact]
    public async Task CanPrerender_ComponentWithParameters_ServerPrerenderedMode()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var protector = _dataprotectorProvider.CreateProtector(ServerComponentSerializationSettings.DataProtectionProviderPurpose)
            .ToTimeLimitedDataProtector();

        // Act
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object> { { "Name", "SomeName" } });
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(GreetingComponent), RenderMode.InteractiveServer, parameters);
        var content = await renderer.Dispatcher.InvokeAsync(() => HtmlContentToString(result));
        content = AssertAndStripBrowserConfiguration(content);
        var match = Regex.Match(content, PrerenderedComponentPattern, RegexOptions.Multiline);

        // Assert
        Assert.True(match.Success);
        var preamble = match.Groups["preamble"].Value;
        var preambleMarker = JsonSerializer.Deserialize<ComponentMarker>(preamble, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(0, preambleMarker.Sequence);
        Assert.NotNull(preambleMarker.PrerenderId);
        Assert.NotNull(preambleMarker.Descriptor);
        Assert.Equal("server", preambleMarker.Type);

        var unprotectedServerComponent = protector.Unprotect(preambleMarker.Descriptor);
        var serverComponent = JsonSerializer.Deserialize<ServerComponent>(unprotectedServerComponent, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.NotEqual(default, serverComponent);
        Assert.Equal(0, serverComponent.Sequence);
        Assert.Equal(typeof(GreetingComponent).Assembly.GetName().Name, serverComponent.AssemblyName);
        Assert.Equal(typeof(GreetingComponent).FullName, serverComponent.TypeName);
        Assert.NotEqual(Guid.Empty, serverComponent.InvocationId);

        var parameterDefinition = Assert.Single(serverComponent.ParameterDefinitions);
        Assert.Equal("Name", parameterDefinition.Name);
        Assert.Equal("System.String", parameterDefinition.TypeName);
        Assert.Equal("System.Private.CoreLib", parameterDefinition.Assembly);

        var value = Assert.Single(serverComponent.ParameterValues);
        var rawValue = Assert.IsType<JsonElement>(value);
        Assert.Equal("SomeName", rawValue.GetString());

        var prerenderedContent = match.Groups["content"].Value;
        Assert.Equal("<p>Hello SomeName!</p>", prerenderedContent);

        var epilogue = match.Groups["epilogue"].Value;
        var epilogueMarker = JsonSerializer.Deserialize<ComponentMarker>(epilogue, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(preambleMarker.PrerenderId, epilogueMarker.PrerenderId);
        Assert.Null(epilogueMarker.Sequence);
        Assert.Null(epilogueMarker.Descriptor);
        Assert.Null(epilogueMarker.Type);
    }

    [Fact]
    public async Task CanPrerender_ComponentWithNullParameters_ServerPrerenderedMode()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var protector = _dataprotectorProvider.CreateProtector(ServerComponentSerializationSettings.DataProtectionProviderPurpose)
            .ToTimeLimitedDataProtector();

        // Act
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object> { { "Name", null } });
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(GreetingComponent), RenderMode.InteractiveServer, parameters);
        var content = await renderer.Dispatcher.InvokeAsync(() => HtmlContentToString(result));
        content = AssertAndStripBrowserConfiguration(content);
        var match = Regex.Match(content, PrerenderedComponentPattern, RegexOptions.Multiline);

        // Assert
        Assert.True(match.Success);
        var preamble = match.Groups["preamble"].Value;
        var preambleMarker = JsonSerializer.Deserialize<ComponentMarker>(preamble, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(0, preambleMarker.Sequence);
        Assert.NotNull(preambleMarker.PrerenderId);
        Assert.NotNull(preambleMarker.Descriptor);
        Assert.Equal("server", preambleMarker.Type);

        var unprotectedServerComponent = protector.Unprotect(preambleMarker.Descriptor);
        var serverComponent = JsonSerializer.Deserialize<ServerComponent>(unprotectedServerComponent, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.NotEqual(default, serverComponent);
        Assert.Equal(0, serverComponent.Sequence);
        Assert.Equal(typeof(GreetingComponent).Assembly.GetName().Name, serverComponent.AssemblyName);
        Assert.Equal(typeof(GreetingComponent).FullName, serverComponent.TypeName);
        Assert.NotEqual(Guid.Empty, serverComponent.InvocationId);

        Assert.NotNull(serverComponent.ParameterDefinitions);
        var parameterDefinition = Assert.Single(serverComponent.ParameterDefinitions);
        Assert.Equal("Name", parameterDefinition.Name);
        Assert.Null(parameterDefinition.TypeName);
        Assert.Null(parameterDefinition.Assembly);

        var value = Assert.Single(serverComponent.ParameterValues);
        Assert.Null(value);

        var prerenderedContent = match.Groups["content"].Value;
        Assert.Equal("<p>Hello (null)!</p>", prerenderedContent);

        var epilogue = match.Groups["epilogue"].Value;
        var epilogueMarker = JsonSerializer.Deserialize<ComponentMarker>(epilogue, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(preambleMarker.PrerenderId, epilogueMarker.PrerenderId);
        Assert.Null(epilogueMarker.Sequence);
        Assert.Null(epilogueMarker.Descriptor);
        Assert.Null(epilogueMarker.Type);
    }

    [Fact]
    public async Task CanRender_ClosedGenericComponent()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var writer = new StringWriter();

        // Act
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object> { { "Value", 42 } });
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(GenericComponent<int>), null, parameters);
        await renderer.Dispatcher.InvokeAsync(() => result.WriteTo(writer, HtmlEncoder.Default));
        var content = writer.ToString();

        // Assert
        Assert.Equal("<p>Generic value: 42</p>", content);
    }

    [Fact]
    public async Task CanRender_ClosedGenericComponent_ServerMode()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var protector = _dataprotectorProvider.CreateProtector(ServerComponentSerializationSettings.DataProtectionProviderPurpose)
            .ToTimeLimitedDataProtector();

        // Act
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object> { { "Value", "TestString" } });
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(GenericComponent<string>), new InteractiveServerRenderMode(false), parameters);
        var content = await renderer.Dispatcher.InvokeAsync(() => HtmlContentToString(result));
        content = AssertAndStripBrowserConfiguration(content);
        var match = Regex.Match(content, ComponentPattern);

        // Assert
        Assert.True(match.Success);
        var marker = JsonSerializer.Deserialize<ComponentMarker>(match.Groups[1].Value, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(0, marker.Sequence);
        Assert.Null(marker.PrerenderId);
        Assert.NotNull(marker.Descriptor);
        Assert.Equal("server", marker.Type);

        var unprotectedServerComponent = protector.Unprotect(marker.Descriptor);
        var serverComponent = JsonSerializer.Deserialize<ServerComponent>(unprotectedServerComponent, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(0, serverComponent.Sequence);
        Assert.Equal(typeof(GenericComponent<string>).Assembly.GetName().Name, serverComponent.AssemblyName);
        Assert.Equal(typeof(GenericComponent<string>).FullName, serverComponent.TypeName);
        Assert.NotEqual(Guid.Empty, serverComponent.InvocationId);

        var parameterDefinition = Assert.Single(serverComponent.ParameterDefinitions);
        Assert.Equal("Value", parameterDefinition.Name);
        Assert.Equal("System.String", parameterDefinition.TypeName);
        Assert.Equal("System.Private.CoreLib", parameterDefinition.Assembly);

        var value = Assert.Single(serverComponent.ParameterValues);
        var rawValue = Assert.IsType<JsonElement>(value);
        Assert.Equal("TestString", rawValue.GetString());
    }

    [Fact]
    public async Task CanPrerender_ClosedGenericComponent_ServerMode()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var protector = _dataprotectorProvider.CreateProtector(ServerComponentSerializationSettings.DataProtectionProviderPurpose)
            .ToTimeLimitedDataProtector();

        // Act
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object> { { "Value", 123 } });
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(GenericComponent<int>), RenderMode.InteractiveServer, parameters);
        var content = await renderer.Dispatcher.InvokeAsync(() => HtmlContentToString(result));
        content = AssertAndStripBrowserConfiguration(content);
        var match = Regex.Match(content, PrerenderedComponentPattern, RegexOptions.Multiline);

        // Assert
        Assert.True(match.Success);
        var preamble = match.Groups["preamble"].Value;
        var preambleMarker = JsonSerializer.Deserialize<ComponentMarker>(preamble, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(0, preambleMarker.Sequence);
        Assert.NotNull(preambleMarker.PrerenderId);
        Assert.NotNull(preambleMarker.Descriptor);
        Assert.Equal("server", preambleMarker.Type);

        var unprotectedServerComponent = protector.Unprotect(preambleMarker.Descriptor);
        var serverComponent = JsonSerializer.Deserialize<ServerComponent>(unprotectedServerComponent, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.NotEqual(default, serverComponent);
        Assert.Equal(0, serverComponent.Sequence);
        Assert.Equal(typeof(GenericComponent<int>).Assembly.GetName().Name, serverComponent.AssemblyName);
        Assert.Equal(typeof(GenericComponent<int>).FullName, serverComponent.TypeName);
        Assert.NotEqual(Guid.Empty, serverComponent.InvocationId);

        var prerenderedContent = match.Groups["content"].Value;
        Assert.Equal("<p>Generic value: 123</p>", prerenderedContent);

        var epilogue = match.Groups["epilogue"].Value;
        var epilogueMarker = JsonSerializer.Deserialize<ComponentMarker>(epilogue, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(preambleMarker.PrerenderId, epilogueMarker.PrerenderId);
    }

    [Fact]
    public async Task CanPrerender_ClosedGenericComponent_ClientMode()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var writer = new StringWriter();

        // Act
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object> { { "Value", 456 } });
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(GenericComponent<int>), RenderMode.InteractiveWebAssembly, parameters);
        await renderer.Dispatcher.InvokeAsync(() => result.WriteTo(writer, HtmlEncoder.Default));
        var content = writer.ToString();
        content = AssertAndStripBrowserConfiguration(content);
        var match = Regex.Match(content, PrerenderedComponentPattern, RegexOptions.Multiline);

        // Assert
        Assert.True(match.Success);
        var preamble = match.Groups["preamble"].Value;
        var preambleMarker = JsonSerializer.Deserialize<ComponentMarker>(preamble, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.NotNull(preambleMarker.PrerenderId);
        Assert.Equal("webassembly", preambleMarker.Type);
        Assert.Equal(typeof(GenericComponent<int>).Assembly.GetName().Name, preambleMarker.Assembly);
        Assert.Equal(typeof(GenericComponent<int>).FullName, preambleMarker.TypeName);

        var prerenderedContent = match.Groups["content"].Value;
        Assert.Equal("<p>Generic value: 456</p>", prerenderedContent);

        var epilogue = match.Groups["epilogue"].Value;
        var epilogueMarker = JsonSerializer.Deserialize<ComponentMarker>(epilogue, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.Equal(preambleMarker.PrerenderId, epilogueMarker.PrerenderId);
    }

    [Fact]
    public async Task ComponentWithInvalidRenderMode_Throws()
    {
        // Arrange
        var httpContext = GetHttpContext();

        // Act & Assert
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object> { { "Name", "SomeName" } });
        var ex = await ExceptionAssert.ThrowsArgumentAsync(
            async () => await renderer.PrerenderComponentAsync(httpContext, typeof(GreetingComponent), new NonexistentRenderMode(), parameters),
            "renderMode",
            $"Server-side rendering does not support the render mode '{typeof(NonexistentRenderMode)}'.");
    }

    class NonexistentRenderMode : IComponentRenderMode { }

    [Fact]
    public async Task RenderComponent_DoesNotInvokeOnAfterRenderInComponent()
    {
        // Arrange
        var httpContext = GetHttpContext();

        // Act
        var state = new OnAfterRenderState();
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object> { { "state", state } });
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(OnAfterRenderComponent), null, parameters);

        // Assert
        var content = await renderer.Dispatcher.InvokeAsync(() => HtmlContentToString(result));
        Assert.Equal("<p>Hello</p>", content);
        Assert.False(state.OnAfterRenderRan);
    }

    [Fact]
    public async Task DisposableComponents_GetDisposedAfterScopeCompletes()
    {
        // Arrange
        var collection = CreateDefaultServiceCollection();
        collection.TryAddScoped<EndpointHtmlRenderer>();
        collection.TryAddSingleton(HtmlEncoder.Default);
        collection.TryAddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        collection.TryAddSingleton<ServerComponentSerializer>();
        collection.TryAddSingleton(_dataprotectorProvider);
        collection.TryAddSingleton<WebAssemblyComponentSerializer>();

        var provider = collection.BuildServiceProvider();
        var scope = provider.GetRequiredService<IServiceScopeFactory>().CreateScope();
        var scopedProvider = scope.ServiceProvider;
        var context = new DefaultHttpContext() { RequestServices = scopedProvider };
        var httpContext = GetHttpContext(context);
        var renderer = scopedProvider.GetRequiredService<EndpointHtmlRenderer>();

        // Act
        var state = new AsyncDisposableState();
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object> { { "state", state } });
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(AsyncDisposableComponent), null, parameters);

        // Assert
        var content = await renderer.Dispatcher.InvokeAsync(() => HtmlContentToString(result));
        Assert.Equal("<p>Hello</p>", content);
        await ((IAsyncDisposable)scope).DisposeAsync();

        Assert.True(state.AsyncDisposableRan);
    }

    [Fact]
    public async Task CanCatch_ComponentWithSynchronousException()
    {
        // Arrange
        var httpContext = GetHttpContext();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () => await renderer.PrerenderComponentAsync(
            httpContext,
            typeof(ExceptionComponent),
            null,
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                { "IsAsync", false }
            })));

        // Assert
        Assert.Equal("Threw an exception synchronously", exception.Message);
    }

    [Fact]
    public async Task CanCatch_ComponentWithAsynchronousException()
    {
        // Arrange
        var httpContext = GetHttpContext();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () => await renderer.PrerenderComponentAsync(
            httpContext,
            typeof(ExceptionComponent),
            null,
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                { "IsAsync", true }
            })));

        // Assert
        Assert.Equal("Threw an exception asynchronously", exception.Message);
    }

    [Fact]
    public async Task Rendering_ComponentWithJsInteropThrows()
    {
        // Arrange
        var httpContext = GetHttpContext();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () => await renderer.PrerenderComponentAsync(
            httpContext,
            typeof(ExceptionComponent),
            null,
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                { "JsInterop", true }
            })));

        // Assert
        Assert.Equal("JavaScript interop calls cannot be issued during server-side static rendering, because the page "
            + "has not yet loaded in the browser. Statically-rendered components must wrap any JavaScript interop calls "
            + "in conditional logic to ensure those interop calls are not attempted during static rendering.",
            exception.Message);
    }

    [ConditionalTheory]
    [RemoteExecutionSupported]
    [InlineData(true)]
    [InlineData(false)]
    public void UriHelperRedirect_ThrowsInvalidOperationException_WhenResponseHasAlreadyStarted(bool allowException)
    {
        var options = new RemoteInvokeOptions();
        options.RuntimeConfigurationOptions.Add(
            "Microsoft.AspNetCore.Components.Endpoints.NavigationManager.DisableThrowNavigationException",
            (!allowException).ToString().ToLowerInvariant());

        using var remoteHandle = RemoteExecutor.Invoke(static async (allowExceptionStr) =>
        {
            var allowException = bool.Parse(allowExceptionStr);
            var services = CreateDefaultServiceCollection().BuildServiceProvider();
            var renderer = new TestEndpointHtmlRenderer(services, NullLoggerFactory.Instance);

            var ctx = new DefaultHttpContext();
            ctx.Request.Scheme = "http";
            ctx.Request.Host = new HostString("localhost");
            ctx.Request.PathBase = "/base";
            ctx.Request.Path = "/path";
            ctx.Request.QueryString = new QueryString("?query=value");
            ctx.Response.Body = new MemoryStream();
            ctx.RequestServices = services;
            var responseMock = new Mock<IHttpResponseFeature>();
            responseMock.Setup(r => r.HasStarted).Returns(true);
            ctx.Features.Set(responseMock.Object);
            string redirectUri = "http://localhost/redirect";

            if (allowException)
            {
                var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () => await renderer.PrerenderComponentAsync(
                    ctx,
                    typeof(RedirectComponent),
                    null,
                    ParameterView.FromDictionary(new Dictionary<string, object>
                    {
                        { "RedirectUri", redirectUri }
                    })));

                Assert.Equal("A navigation command was attempted during prerendering after the server already started sending the response. " +
                                "Navigation commands can not be issued during server-side prerendering after the response from the server has started. Applications must buffer the" +
                                "response and avoid using features like FlushAsync() before all components on the page have been rendered to prevent failed navigation commands.",
                    exception.Message);
            }
            else
            {
                await renderer.PrerenderComponentAsync(
                    ctx,
                    typeof(RedirectComponent),
                    null,
                    ParameterView.FromDictionary(new Dictionary<string, object>
                    {
                        { "RedirectUri", redirectUri }
                    }));
                // read the custom element from the response body
                ctx.Response.Body.Position = 0;
                var reader = new StreamReader(ctx.Response.Body);
                var output = await reader.ReadToEndAsync();

                // Assert that the output contains expected navigation instructions.
                var pattern = "^<blazor-ssr><template type=\"redirection\".*>.*<\\/template><blazor-ssr-end><\\/blazor-ssr-end><\\/blazor-ssr>$";
                Assert.Matches(pattern, output);
            }
        }, allowException.ToString(), options);
    }

    [Fact]
    public async Task HtmlHelper_Redirects_WhenComponentNavigates()
    {
        // Arrange
        var ctx = new DefaultHttpContext();
        ctx.Request.Scheme = "http";
        ctx.Request.Host = new HostString("localhost");
        ctx.Request.PathBase = "/base";
        ctx.Request.Path = "/path";
        ctx.Request.QueryString = new QueryString("?query=value");
        var httpContext = GetHttpContext(ctx);

        // Act
        await renderer.PrerenderComponentAsync(
            httpContext,
            typeof(RedirectComponent),
            null,
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                { "RedirectUri", "http://localhost/redirect" }
            }));

        // Assert
        Assert.Equal(302, ctx.Response.StatusCode);
        Assert.Equal("http://localhost/redirect", ctx.Response.Headers.Location);
    }

    [Fact]
    public async Task Renderer_WhenNoNotFoundPathProvided_Throws()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var responseMock = new Mock<IHttpResponseFeature>();
        responseMock.Setup(r => r.HasStarted).Returns(true);
        responseMock.Setup(r => r.Headers).Returns(new HeaderDictionary());
        httpContext.Features.Set(responseMock.Object);
        var renderer = GetEndpointHtmlRenderer();
        httpContext.Items[nameof(StatusCodePagesOptions)] = null; // simulate missing re-execution route

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await renderer.SetNotFoundResponseAsync(httpContext, new NotFoundEventArgs())
        );
        string expectedError = $"The {nameof(Router.NotFoundPage)} route must be specified or re-execution middleware has to be set to render not found content.";

        Assert.Equal(expectedError, exception.Message);
    }

    [Fact]
    public async Task CanRender_AsyncComponent()
    {
        // Arrange
        var httpContext = GetHttpContext();

        // Act
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(AsyncComponent), null, ParameterView.Empty);
        var content = await renderer.Dispatcher.InvokeAsync(() => HtmlContentToString(result));

        // Assert
        Assert.Equal("Loaded", content);
    }

    [Fact]
    public async Task Duplicate_NamedEventHandlers_AcrossComponents_ThowsOnDispatch()
    {
        // Arrange
        var expectedError = @"There is more than one named submit event with the name 'default'. Ensure named submit events have unique names, or are in scopes with distinct names. The following components use this name:
 - TestComponent > NamedEventHandlerComponent
 - TestComponent > OtherNamedEventHandlerComponent";

        var renderer = GetEndpointHtmlRenderer();
        var component = new TestComponent(builder =>
        {
            builder.OpenComponent<NamedEventHandlerComponent>(0);
            builder.CloseComponent();
            builder.OpenComponent<OtherNamedEventHandlerComponent>(1);
            builder.CloseComponent();
        });

        await renderer.Dispatcher.InvokeAsync(() => renderer.BeginRenderingComponent(component, ParameterView.Empty).QuiescenceTask);

        // Act/Assert
        bool isBadRequest;
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => renderer.DispatchSubmitEventAsync("default", out isBadRequest));
        Assert.Equal(expectedError.ReplaceLineEndings(), exception.Message.ReplaceLineEndings());
    }

    [Fact]
    public async Task CanDispatchNamedEvent_ToComponent()
    {
        // Arrange
        var renderer = GetEndpointHtmlRenderer();
        var invoked = false;
        var handler = () => { invoked = true; };
        var isBadRequest = false;
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = renderer.BeginRenderingComponent(
                typeof(NamedEventHandlerComponent),
                ParameterView.FromDictionary(new Dictionary<string, object>
                {
                    [nameof(NamedEventHandlerComponent.Handler)] = handler
                }));

            await result.QuiescenceTask;

            // Act
            await renderer.DispatchSubmitEventAsync("default", out isBadRequest);
        });

        // Assert
        Assert.True(invoked);
        Assert.False(isBadRequest);
    }

    [Fact]
    public async Task Dispatching_WhenNoHandlerIsSpecified_Throws()
    {
        // Arrange
        var renderer = GetEndpointHtmlRenderer();
        var isBadRequest = false;
        var httpContext = new DefaultHttpContext();
        var bodyStream = new MemoryStream();
        httpContext.Response.Body = bodyStream;
        httpContext.RequestServices = new ServiceCollection()
            .AddSingleton<IHostEnvironment>(new TestEnvironment(Environments.Development))
            .BuildServiceProvider();

        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            await renderer.RenderEndpointComponent(httpContext, typeof(NamedEventHandlerComponent), ParameterView.Empty, true);

            // Act
            await renderer.DispatchSubmitEventAsync(null, out isBadRequest);
        });

        httpContext.Response.Body.Position = 0;

        Assert.True(isBadRequest);
        Assert.Equal(400, httpContext.Response.StatusCode);
        Assert.StartsWith("The POST request does not specify which form is being submitted.",
            await new StreamReader(bodyStream).ReadToEndAsync());
    }

    [Fact]
    public async Task Dispatching_WhenNamedEventDoesNotExist_Throws()
    {
        // Arrange
        var renderer = GetEndpointHtmlRenderer();
        var isBadRequest = false;
        var httpContext = new DefaultHttpContext();
        var bodyStream = new MemoryStream();
        httpContext.Response.Body = bodyStream;
        httpContext.RequestServices = new ServiceCollection()
            .AddSingleton<IHostEnvironment>(new TestEnvironment(Environments.Development))
            .BuildServiceProvider();

        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            await renderer.RenderEndpointComponent(httpContext, typeof(NamedEventHandlerComponent), ParameterView.Empty, true);

            // Act
            await renderer.DispatchSubmitEventAsync("other", out isBadRequest);
        });

        httpContext.Response.Body.Position = 0;

        Assert.True(isBadRequest);
        Assert.Equal(400, httpContext.Response.StatusCode);
        Assert.StartsWith("Cannot submit the form 'other' because",
            await new StreamReader(bodyStream).ReadToEndAsync());
    }

    [Fact]
    public async Task Dispatching_WhenComponentHasRerendered_UsesCurrentDelegate()
    {
        // Arrange
        var renderer = GetEndpointHtmlRenderer();
        var continuationTcs = new TaskCompletionSource();
        var isBadRequest = false;

        // Act
        var component = new MultiAsyncRenderNamedEventHandlerComponent { Continue = continuationTcs.Task };
        var result = await renderer.Dispatcher.InvokeAsync(() => renderer.BeginRenderingComponent(component, ParameterView.Empty));

        // Assert: it won't complete until we allow it
        await Task.Delay(500);
        Assert.False(result.QuiescenceTask.IsCompleted);
        continuationTcs.SetResult();
        await result.QuiescenceTask;

        // Act/Assert: Dispatching the event uses the final delegate, not the intermediate one
        Assert.Null(component.Message);
        await renderer.Dispatcher.InvokeAsync(() => renderer.DispatchSubmitEventAsync("default", out isBadRequest));
        Assert.Equal("Received call to updated handler", component.Message);
        Assert.False(isBadRequest);
    }

    [Fact]
    public async Task Dispatching_WhenComponentReRendersNamedEventAtSameLocation()
    {
        // Arrange
        var renderer = GetEndpointHtmlRenderer();
        var continuationTcs = new TaskCompletionSource();
        var firstRender = true;
        var isBadRequest = false;
        var eventReceivedCount = 0;

        // Act
        TestComponent component = null;
        component = new TestComponent(builder =>
        {
            // Since the key will change, the diffing system will process what follows as new
            // content. It happens to deal with the "add" side of that before the "remove"
            // side of that, which means the resulting batch will try to add a second copy
            // of the named event before it removes the old copy. This test just needs to
            // observe it doesn't lead to a problem. At one point in development this was a bug.
            builder.OpenElement(0, "form");
            builder.SetKey(firstRender);

            builder.AddAttribute(1, "onsubmit", () => { eventReceivedCount++; component.TriggerRender(); });
            builder.AddNamedEvent("onsubmit", "my-name");
            builder.CloseElement();

            firstRender = false;
        });
        var result = await renderer.Dispatcher.InvokeAsync(() => renderer.BeginRenderingComponent(component, ParameterView.Empty));

        // Act/Assert
        await renderer.Dispatcher.InvokeAsync(() => renderer.DispatchSubmitEventAsync("my-name", out isBadRequest));
        Assert.False(isBadRequest);
        Assert.Equal(1, eventReceivedCount);
    }

    [Fact]
    public async Task Dispatching_WhenNamedEventChangesName()
    {
        // Arrange
        var renderer = GetEndpointHtmlRenderer();
        var continuationTcs = new TaskCompletionSource();
        var firstRender = true;
        var isBadRequest = false;
        var eventReceivedCount = 0;
        var httpContext = new DefaultHttpContext();
        var bodyStream = new MemoryStream();
        httpContext.Response.Body = bodyStream;
        httpContext.RequestServices = new ServiceCollection()
            .AddSingleton<IHostEnvironment>(new TestEnvironment(Environments.Development))
            .BuildServiceProvider();

        TestComponent component = null;
        component = new TestComponent(builder =>
        {
            builder.OpenElement(0, "form");
            builder.AddAttribute(1, "onsubmit", () => { eventReceivedCount++; });
            builder.AddNamedEvent("onsubmit", firstRender ? "my-name-1" : "my-name-2");
            builder.CloseElement();
            firstRender = false;
        });

        // Act
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            await renderer.RenderEndpointComponent(httpContext, typeof(EmptyComponent), ParameterView.Empty, true);
            await renderer.BeginRenderingComponent(component, ParameterView.Empty).QuiescenceTask;
        });

        // Cause the name to change
        component.TriggerRender();

        // Act/Assert: Can dispatch with new name
        await renderer.Dispatcher.InvokeAsync(() => renderer.DispatchSubmitEventAsync("my-name-2", out isBadRequest));
        Assert.False(isBadRequest);
        Assert.Equal(1, eventReceivedCount);

        // Act/Assert: Cannot dispatch with old name
        await renderer.Dispatcher.InvokeAsync(() => renderer.DispatchSubmitEventAsync("my-name-1", out isBadRequest));
        Assert.Equal(1, eventReceivedCount);
        Assert.True(isBadRequest);
        Assert.Equal(400, httpContext.Response.StatusCode);
        httpContext.Response.Body.Position = 0;
        Assert.StartsWith("Cannot submit the form 'my-name-1' because",
            await new StreamReader(bodyStream).ReadToEndAsync());
    }

    [Fact]
    public async Task RenderMode_CanRenderInteractiveComponents()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var writer = new StringWriter();
        var protector = _dataprotectorProvider.CreateProtector(ServerComponentSerializationSettings.DataProtectionProviderPurpose)
            .ToTimeLimitedDataProtector();

        // Act
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(ComponentWithInteractiveChildren), null, ParameterView.Empty);
        await renderer.Dispatcher.InvokeAsync(() => result.WriteTo(writer, HtmlEncoder.Default));
        var content = writer.ToString();

        // Assert
        var lines = content.Replace("\r\n", "\n").Split('\n');
        lines[0] = AssertAndStripBrowserConfiguration(lines[0]);
        var serverMarkerMatch = Regex.Match(lines[0], PrerenderedComponentPattern);
        var serverNonPrerenderedMarkerMatch = Regex.Match(lines[1], ComponentPattern);

        var webAssemblyMarkerMatch = Regex.Match(lines[2], PrerenderedComponentPattern);
        var webAssemblyNonPrerenderedMarkerMatch = Regex.Match(lines[3], ComponentPattern);

        // Server
        {
            var markerText = serverMarkerMatch.Groups[1].Value;
            var innerHtml = serverMarkerMatch.Groups[2].Value;

            var marker = JsonSerializer.Deserialize<ComponentMarker>(markerText, ServerComponentSerializationSettings.JsonSerializationOptions);
            Assert.Equal(0, marker.Sequence);
            Assert.NotNull(marker.PrerenderId);
            Assert.NotNull(marker.Descriptor);
            Assert.Equal("server", marker.Type);

            var unprotectedServerComponent = protector.Unprotect(marker.Descriptor);
            var serverComponent = JsonSerializer.Deserialize<ServerComponent>(unprotectedServerComponent, ServerComponentSerializationSettings.JsonSerializationOptions);
            Assert.Equal(0, serverComponent.Sequence);
            Assert.Equal(typeof(InteractiveGreetingServer).Assembly.GetName().Name, serverComponent.AssemblyName);
            Assert.Equal(typeof(InteractiveGreetingServer).FullName, serverComponent.TypeName);
            Assert.NotEqual(Guid.Empty, serverComponent.InvocationId);

            var parameterDefinition = Assert.Single(serverComponent.ParameterDefinitions);
            Assert.Equal("Name", parameterDefinition.Name);
            Assert.Equal("System.String", parameterDefinition.TypeName);
            Assert.Equal("System.Private.CoreLib", parameterDefinition.Assembly);

            var value = Assert.Single(serverComponent.ParameterValues);
            var rawValue = Assert.IsType<JsonElement>(value);
            Assert.Equal("ServerPrerendered", rawValue.GetString());

            Assert.Equal("<p>Hello ServerPrerendered!</p>", innerHtml);
        }

        // ServerNonPrerendered
        {
            var markerText = serverNonPrerenderedMarkerMatch.Groups[1].Value;

            var marker = JsonSerializer.Deserialize<ComponentMarker>(markerText, ServerComponentSerializationSettings.JsonSerializationOptions);
            Assert.Equal(1, marker.Sequence);
            Assert.Null(marker.PrerenderId);
            Assert.NotNull(marker.Descriptor);
            Assert.Equal("server", marker.Type);

            var unprotectedServerComponent = protector.Unprotect(marker.Descriptor);
            var serverComponent = JsonSerializer.Deserialize<ServerComponent>(unprotectedServerComponent, ServerComponentSerializationSettings.JsonSerializationOptions);
            Assert.Equal(1, serverComponent.Sequence);
            Assert.Equal(typeof(InteractiveGreetingServer).Assembly.GetName().Name, serverComponent.AssemblyName);
            Assert.Equal(typeof(InteractiveGreetingServerNonPrerendered).FullName, serverComponent.TypeName);
            Assert.NotEqual(Guid.Empty, serverComponent.InvocationId);

            var parameterDefinition = Assert.Single(serverComponent.ParameterDefinitions);
            Assert.Equal("Name", parameterDefinition.Name);
            Assert.Equal("System.String", parameterDefinition.TypeName);
            Assert.Equal("System.Private.CoreLib", parameterDefinition.Assembly);

            var value = Assert.Single(serverComponent.ParameterValues);
            var rawValue = Assert.IsType<JsonElement>(value);
            Assert.Equal("Server", rawValue.GetString());
        }

        // WebAssembly
        {
            var markerText = webAssemblyMarkerMatch.Groups[1].Value;
            var innerHtml = webAssemblyMarkerMatch.Groups[2].Value;

            var marker = JsonSerializer.Deserialize<ComponentMarker>(markerText, ServerComponentSerializationSettings.JsonSerializationOptions);
            Assert.Equal(typeof(InteractiveGreetingWebAssembly).FullName, marker.TypeName);

            var parameterValues = JsonSerializer.Deserialize<object[]>(Convert.FromBase64String(marker.ParameterValues), WebAssemblyComponentSerializationSettings.JsonSerializationOptions);
            Assert.Equal("WebAssemblyPrerendered", parameterValues.Single().ToString());

            Assert.Equal("<p>Hello WebAssemblyPrerendered!</p>", innerHtml);
        }

        // WebAssemblyNonPrerendered
        {
            var markerText = webAssemblyNonPrerenderedMarkerMatch.Groups[1].Value;

            var marker = JsonSerializer.Deserialize<ComponentMarker>(markerText, ServerComponentSerializationSettings.JsonSerializationOptions);
            Assert.Equal(typeof(InteractiveGreetingWebAssemblyNonPrerendered).FullName, marker.TypeName);

            var parameterValues = JsonSerializer.Deserialize<object[]>(Convert.FromBase64String(marker.ParameterValues), WebAssemblyComponentSerializationSettings.JsonSerializationOptions);
            Assert.Equal("WebAssembly", parameterValues.Single().ToString());
        }
    }

    [Fact]
    public async Task SectionOutletAndContentInDifferentRenderModes_LogsWarningDuringPrerendering()
    {
        // Arrange
        var sink = new TestSink();
        var renderer = GetEndpointHtmlRenderer(loggerFactory: new TestLoggerFactory(sink, enabled: true));
        var httpContext = GetHttpContext();

        // Act
        var result = await renderer.PrerenderComponentAsync(
            httpContext,
            typeof(SectionOutletAndContentWithDifferentRenderModes),
            null,
            ParameterView.Empty);
        await renderer.Dispatcher.InvokeAsync(() => HtmlContentToString(result));

        // Assert
        Assert.Contains(sink.Writes, w => w.EventId.Name == "SectionRenderModeMismatch" && w.LogLevel == LogLevel.Warning);
    }

    [Fact]
    public async Task DoesNotEmitNestedRenderModeBoundaries()
    {
        // Arrange
        var httpContext = GetHttpContext();
        var writer = new StringWriter();

        // Act
        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(InteractiveWithInteractiveChild),
            null,
            ParameterView.Empty);
        await renderer.Dispatcher.InvokeAsync(() => result.WriteTo(writer, HtmlEncoder.Default));
        var content = writer.ToString();

        // Assert
        var numMarkers = Regex.Matches(content, MarkerPrefix).Count;
        Assert.Equal(2, numMarkers); // A start and an end marker

        content = AssertAndStripBrowserConfiguration(content);

        var match = Regex.Match(content, PrerenderedComponentPattern, RegexOptions.Singleline);
        Assert.True(match.Success);
        var preamble = match.Groups["preamble"].Value;
        var preambleMarker = JsonSerializer.Deserialize<ComponentMarker>(preamble, ServerComponentSerializationSettings.JsonSerializationOptions);
        Assert.NotNull(preambleMarker.PrerenderId);
        Assert.Equal("webassembly", preambleMarker.Type);

        var prerenderedContent = match.Groups["content"].Value;
        Assert.Equal("<h1>This is InteractiveWithInteractiveChild</h1>\n\n<p>Hello from InteractiveGreetingServer!</p>", prerenderedContent.Replace("\r\n", "\n"));
    }

    [Fact]
    public async Task PrerenderedState_EmptyWhenNoDeclaredRenderModes()
    {
        var declaredRenderModesMetadata = new ConfiguredRenderModesMetadata([]);
        var endpoint = new Endpoint((context) => Task.CompletedTask, new EndpointMetadataCollection(declaredRenderModesMetadata),
            "TestEndpoint");

        var httpContext = GetHttpContext();
        httpContext.SetEndpoint(endpoint);
        var content = await renderer.PrerenderPersistedStateAsync(httpContext);

        Assert.Equal(EndpointHtmlRenderer.ComponentStateHtmlContent.Empty, content);
    }

    public static TheoryData<IComponentRenderMode> SingleComponentRenderModeData => new TheoryData<IComponentRenderMode>
    {
        RenderMode.InteractiveServer,
        RenderMode.InteractiveWebAssembly
    };

    [Theory]
    [MemberData(nameof(SingleComponentRenderModeData))]
    public async Task PrerenderedState_SelectsSingleStoreCorrectly(IComponentRenderMode renderMode)
    {
        var declaredRenderModesMetadata = new ConfiguredRenderModesMetadata([renderMode]);
        var endpoint = new Endpoint((context) => Task.CompletedTask, new EndpointMetadataCollection(declaredRenderModesMetadata),
            "TestEndpoint");

        var httpContext = GetHttpContext();
        httpContext.SetEndpoint(endpoint);
        var content = await renderer.PrerenderPersistedStateAsync(httpContext);

        Assert.NotNull(content);
        var stateContent = Assert.IsType<EndpointHtmlRenderer.ComponentStateHtmlContent>(content);
        switch (renderMode)
        {
            case InteractiveServerRenderMode:
                Assert.NotNull(stateContent.ServerStore);
                Assert.Null(stateContent.ServerStore.PersistedState);
                Assert.Null(stateContent.WebAssemblyStore);
                break;
            case InteractiveWebAssemblyRenderMode:
                Assert.NotNull(stateContent.WebAssemblyStore);
                Assert.Null(stateContent.WebAssemblyStore.PersistedState);
                Assert.Null(stateContent.ServerStore);
                break;
            default:
                throw new InvalidOperationException($"Unexpected render mode: {renderMode}");
        }
    }

    [Fact]
    public async Task PrerenderedState_MultipleStoresCorrectly()
    {
        var declaredRenderModesMetadata = new ConfiguredRenderModesMetadata([RenderMode.InteractiveServer, RenderMode.InteractiveWebAssembly]);
        var endpoint = new Endpoint((context) => Task.CompletedTask, new EndpointMetadataCollection(declaredRenderModesMetadata),
            "TestEndpoint");

        var httpContext = GetHttpContext();
        httpContext.SetEndpoint(endpoint);
        var content = await renderer.PrerenderPersistedStateAsync(httpContext);

        Assert.NotNull(content);
        var stateContent = Assert.IsType<EndpointHtmlRenderer.ComponentStateHtmlContent>(content);
        Assert.Null(stateContent.ServerStore);
        Assert.Null(stateContent.WebAssemblyStore);
    }

    [Theory]
    [InlineData("server")]
    [InlineData("wasm")]
    [InlineData("auto")]
    public async Task PrerenderedState_PersistToStores_OnlyWhenContentIsAvailable(string renderMode)
    {
        IComponentRenderMode persistenceMode = renderMode switch
        {
            "server" => RenderMode.InteractiveServer,
            "wasm" => RenderMode.InteractiveWebAssembly,
            "auto" => RenderMode.InteractiveAuto,
            _ => throw new InvalidOperationException($"Unexpected render mode: {renderMode}"),
        };

        var declaredRenderModesMetadata = new ConfiguredRenderModesMetadata([RenderMode.InteractiveServer, RenderMode.InteractiveWebAssembly]);
        var endpoint = new Endpoint((context) => Task.CompletedTask, new EndpointMetadataCollection(declaredRenderModesMetadata),
            "TestEndpoint");

        var httpContext = GetHttpContext();
        httpContext.SetEndpoint(endpoint);
        var state = httpContext.RequestServices.GetRequiredService<PersistentComponentState>();

        state.RegisterOnPersisting(() =>
        {
            state.PersistAsJson(renderMode, "persisted");
            return Task.CompletedTask;
        }, persistenceMode);

        var content = await renderer.PrerenderPersistedStateAsync(httpContext);

        Assert.NotNull(content);
        var stateContent = Assert.IsType<EndpointHtmlRenderer.ComponentStateHtmlContent>(content);
        switch (persistenceMode)
        {
            case InteractiveServerRenderMode:
                Assert.NotNull(stateContent.ServerStore);
                Assert.NotNull(stateContent.ServerStore.PersistedState);
                Assert.Null(stateContent.WebAssemblyStore);
                break;
            case InteractiveWebAssemblyRenderMode:
                Assert.NotNull(stateContent.WebAssemblyStore);
                Assert.NotNull(stateContent.WebAssemblyStore.PersistedState);
                Assert.Null(stateContent.ServerStore);
                break;
            case InteractiveAutoRenderMode:
                Assert.NotNull(stateContent.ServerStore);
                Assert.NotNull(stateContent.ServerStore.PersistedState);
                Assert.NotNull(stateContent.WebAssemblyStore);
                Assert.NotNull(stateContent.WebAssemblyStore.PersistedState);
                break;
            default:
                break;
        }
    }

    [Theory]
    [InlineData("server")]
    [InlineData("wasm")]
    public async Task PrerenderedState_PersistToStores_DoesNotNeedToInferRenderMode_ForSingleRenderMode(string declaredRenderMode)
    {
        IComponentRenderMode configuredMode = declaredRenderMode switch
        {
            "server" => RenderMode.InteractiveServer,
            "wasm" => RenderMode.InteractiveWebAssembly,
            "auto" => RenderMode.InteractiveAuto,
            _ => throw new InvalidOperationException($"Unexpected render mode: {declaredRenderMode}"),
        };

        var declaredRenderModesMetadata = new ConfiguredRenderModesMetadata([configuredMode]);
        var endpoint = new Endpoint((context) => Task.CompletedTask, new EndpointMetadataCollection(declaredRenderModesMetadata),
            "TestEndpoint");

        var httpContext = GetHttpContext();
        httpContext.SetEndpoint(endpoint);
        var state = httpContext.RequestServices.GetRequiredService<PersistentComponentState>();

        state.RegisterOnPersisting(() =>
        {
            state.PersistAsJson("key", "persisted");
            return Task.CompletedTask;
        });

        var content = await renderer.PrerenderPersistedStateAsync(httpContext);

        Assert.NotNull(content);
        var stateContent = Assert.IsType<EndpointHtmlRenderer.ComponentStateHtmlContent>(content);
        switch (configuredMode)
        {
            case InteractiveServerRenderMode:
                Assert.NotNull(stateContent.ServerStore);
                Assert.NotNull(stateContent.ServerStore.PersistedState);
                Assert.Null(stateContent.WebAssemblyStore);
                break;
            case InteractiveWebAssemblyRenderMode:
                Assert.NotNull(stateContent.WebAssemblyStore);
                Assert.NotNull(stateContent.WebAssemblyStore.PersistedState);
                Assert.Null(stateContent.ServerStore);
                break;
            default:
                break;
        }
    }

    [Fact]
    public async Task PrerenderedState_Throws_WhenItCanInfer_CallbackRenderMode_ForMultipleRenderModes()
    {
        var declaredRenderModesMetadata = new ConfiguredRenderModesMetadata([RenderMode.InteractiveServer, RenderMode.InteractiveWebAssembly]);
        var endpoint = new Endpoint((context) => Task.CompletedTask, new EndpointMetadataCollection(declaredRenderModesMetadata),
            "TestEndpoint");

        var httpContext = GetHttpContext();
        httpContext.SetEndpoint(endpoint);
        var state = httpContext.RequestServices.GetRequiredService<PersistentComponentState>();

        state.RegisterOnPersisting(() =>
        {
            state.PersistAsJson("key", "persisted");
            return Task.CompletedTask;
        });

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await renderer.PrerenderPersistedStateAsync(httpContext));
    }

    [Theory]
    [InlineData("server")]
    [InlineData("auto")]
    [InlineData("wasm")]
    public async Task PrerenderedState_InfersCallbackRenderMode_ForMultipleRenderModes(string renderMode)
    {
        IComponentRenderMode persistenceMode = renderMode switch
        {
            "server" => RenderMode.InteractiveServer,
            "wasm" => RenderMode.InteractiveWebAssembly,
            "auto" => RenderMode.InteractiveAuto,
            _ => throw new InvalidOperationException($"Unexpected render mode: {renderMode}"),
        };
        var declaredRenderModesMetadata = new ConfiguredRenderModesMetadata([RenderMode.InteractiveServer, RenderMode.InteractiveWebAssembly]);
        var endpoint = new Endpoint((context) => Task.CompletedTask, new EndpointMetadataCollection(declaredRenderModesMetadata),
            "TestEndpoint");

        var httpContext = GetHttpContext();
        httpContext.SetEndpoint(endpoint);
        var state = httpContext.RequestServices.GetRequiredService<PersistentComponentState>();

        var ssrBoundary = new SSRRenderModeBoundary(httpContext, typeof(PersistenceComponent), persistenceMode);
        var id = renderer.AssignRootComponentId(ssrBoundary);

        await renderer.Dispatcher.InvokeAsync(() => renderer.RenderRootComponentAsync(id, ParameterView.Empty));

        var content = await renderer.PrerenderPersistedStateAsync(httpContext);
        Assert.NotNull(content);
        var stateContent = Assert.IsType<EndpointHtmlRenderer.ComponentStateHtmlContent>(content);
        switch (persistenceMode)
        {
            case InteractiveServerRenderMode:
                Assert.NotNull(stateContent.ServerStore);
                Assert.NotNull(stateContent.ServerStore.PersistedState);
                Assert.Null(stateContent.WebAssemblyStore);
                break;
            case InteractiveWebAssemblyRenderMode:
                Assert.NotNull(stateContent.WebAssemblyStore);
                Assert.NotNull(stateContent.WebAssemblyStore.PersistedState);
                Assert.Null(stateContent.ServerStore);
                break;
            case InteractiveAutoRenderMode:
                Assert.NotNull(stateContent.ServerStore);
                Assert.NotNull(stateContent.ServerStore.PersistedState);
                Assert.NotNull(stateContent.WebAssemblyStore);
                Assert.NotNull(stateContent.WebAssemblyStore.PersistedState);
                break;
            default:
                break;
        }
    }

    [Theory]
    [InlineData("server", "server", true)]
    [InlineData("auto", "server", true)]
    [InlineData("auto", "wasm", true)]
    [InlineData("wasm", "wasm", true)]
    // Note that when an incompatible explicit render mode is specified we don't serialize the data.
    [InlineData("server", "wasm", false)]
    [InlineData("wasm", "server", false)]
    public async Task PrerenderedState_ExplicitRenderModes_AreRespected(string renderMode, string declared, bool persisted)
    {
        IComponentRenderMode persistenceMode = renderMode switch
        {
            "server" => RenderMode.InteractiveServer,
            "wasm" => RenderMode.InteractiveWebAssembly,
            "auto" => RenderMode.InteractiveAuto,
            _ => throw new InvalidOperationException($"Unexpected render mode: {renderMode}"),
        };

        IComponentRenderMode configuredMode = declared switch
        {
            "server" => RenderMode.InteractiveServer,
            "wasm" => RenderMode.InteractiveWebAssembly,
            "auto" => RenderMode.InteractiveAuto,
            _ => throw new InvalidOperationException($"Unexpected render mode: {declared}"),
        };

        var declaredRenderModesMetadata = new ConfiguredRenderModesMetadata([configuredMode]);
        var endpoint = new Endpoint((context) => Task.CompletedTask, new EndpointMetadataCollection(declaredRenderModesMetadata),
            "TestEndpoint");

        var httpContext = GetHttpContext();
        httpContext.SetEndpoint(endpoint);
        var state = httpContext.RequestServices.GetRequiredService<PersistentComponentState>();

        var ssrBoundary = new SSRRenderModeBoundary(httpContext, typeof(PersistenceComponent), configuredMode);
        var id = renderer.AssignRootComponentId(ssrBoundary);
        await renderer.Dispatcher.InvokeAsync(() => renderer.RenderRootComponentAsync(
            id,
            ParameterView.FromDictionary(new Dictionary<string, object>
            {
                ["Mode"] = renderMode,
            })));

        var content = await renderer.PrerenderPersistedStateAsync(httpContext);
        Assert.NotNull(content);
        var stateContent = Assert.IsType<EndpointHtmlRenderer.ComponentStateHtmlContent>(content);
        switch (configuredMode)
        {
            case InteractiveServerRenderMode:
                if (persisted)
                {
                    Assert.NotNull(stateContent.ServerStore);
                    Assert.NotNull(stateContent.ServerStore.PersistedState);
                }
                else
                {
                    Assert.Null(stateContent.ServerStore.PersistedState);
                }
                Assert.Null(stateContent.WebAssemblyStore);
                break;
            case InteractiveWebAssemblyRenderMode:
                if (persisted)
                {
                    Assert.NotNull(stateContent.WebAssemblyStore);
                    Assert.NotNull(stateContent.WebAssemblyStore.PersistedState);
                }
                else
                {
                    Assert.Null(stateContent.WebAssemblyStore.PersistedState);
                }
                Assert.Null(stateContent.ServerStore);
                break;
            default:
                break;
        }
    }

    private string AssertAndStripBrowserConfiguration(string content)
    {
        var wasmOptionsMatch = Regex.Match(content, BrowserConfigurationPattern);
        Assert.True(wasmOptionsMatch.Success);
        content = content.Substring(wasmOptionsMatch.Groups[0].Length);
        return content;
    }

    private class NamedEventHandlerComponent : ComponentBase
    {
        [Parameter]
        public Action Handler { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "form");
            builder.AddAttribute(1, "onsubmit", Handler ?? (() => { }));
            builder.AddNamedEvent("onsubmit", "default");
            builder.CloseElement();
        }
    }

    private class MultiRenderNamedEventHandlerComponent : ComponentBase
    {
        private bool hasRendered;

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "form");
            if (!hasRendered)
            {
                builder.AddAttribute(1, "onsubmit", () => { });
                builder.AddNamedEvent("onsubmit", "default");
            }
            else
            {
                builder.AddAttribute(1, "onsubmit", () => { GC.KeepAlive(new object()); });
                builder.AddNamedEvent("onsubmit", "default");
            }
            builder.CloseElement();
            if (!hasRendered)
            {
                hasRendered = true;
                StateHasChanged();
            }
        }
    }

    private class MultiAsyncRenderNamedEventHandlerComponent : ComponentBase
    {
        private bool hasRendered;

        public string Message { get; private set; }

        [Parameter] public Task Continue { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "form");
            builder.AddAttribute(1, "onsubmit", !hasRendered
                ? () => { Message = "Received call to original handler"; }
            : () => { Message = "Received call to updated handler"; });
            builder.AddNamedEvent("onsubmit", "default");
            builder.CloseElement();
        }

        protected override async Task OnInitializedAsync()
        {
            await Continue;
            hasRendered = true;
        }
    }

    private class OtherNamedEventHandlerComponent : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "form");
            builder.AddAttribute(1, "onsubmit", () => { });
            builder.AddNamedEvent("onsubmit", "default");
            builder.CloseElement();
        }
    }

    class TestComponent : AutoRenderComponent
    {
        private readonly RenderFragment _renderFragment;

        public TestComponent(RenderFragment renderFragment)
        {
            _renderFragment = renderFragment;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
            => _renderFragment(builder);
    }

    class PersistenceComponent : IComponent
    {
        [Inject] public PersistentComponentState State { get; set; }

        [Parameter] public string Mode { get; set; }

        private Task PersistState()
        {
            State.PersistAsJson("key", "value");
            return Task.CompletedTask;
        }

        public void Attach(RenderHandle renderHandle)
        {
        }

        public Task SetParametersAsync(ParameterView parameters)
        {
            ComponentProperties.SetProperties(parameters, this);
            switch (Mode)
            {
                case "server":
                    State.RegisterOnPersisting(PersistState, RenderMode.InteractiveServer);
                    break;
                case "wasm":
                    State.RegisterOnPersisting(PersistState, RenderMode.InteractiveWebAssembly);
                    break;
                case "auto":
                    State.RegisterOnPersisting(PersistState, RenderMode.InteractiveAuto);
                    break;
                default:
                    State.RegisterOnPersisting(PersistState);
                    break;
            }
            return Task.CompletedTask;
        }
    }

    private static string HtmlContentToString(IHtmlAsyncContent result)
    {
        var writer = new StringWriter();
        result.WriteTo(writer, HtmlEncoder.Default);
        return writer.ToString();
    }

    private TestEndpointHtmlRenderer GetEndpointHtmlRenderer(IServiceProvider services = null, ILoggerFactory loggerFactory = null)
    {
        var effectiveServices = services ?? _services;
        return new TestEndpointHtmlRenderer(effectiveServices, loggerFactory ?? NullLoggerFactory.Instance);
    }

    private class TestEndpointHtmlRenderer : EndpointHtmlRenderer
    {
        private bool _rendererIsStopped = false;
        private int _renderCount;

        public TestEndpointHtmlRenderer(IServiceProvider serviceProvider, ILoggerFactory loggerFactory) : base(serviceProvider, loggerFactory)
        {
        }

        protected override void ProcessPendingRender()
        {
            if (_rendererIsStopped)
            {
                return;
            }
            base.ProcessPendingRender();

            _renderCount++;
        }

        public int RenderCount => _renderCount;

        public new void SignalRendererToFinishRendering()
        {
            _rendererIsStopped = true;
            base.SignalRendererToFinishRendering();
        }

        public async Task SetNotFoundResponseAsync(HttpContext httpContext, NotFoundEventArgs args)
        {
            SetHttpContext(httpContext);
            await SetNotFoundWhenResponseHasStarted();
        }
    }

    private HttpContext GetHttpContext(HttpContext context = null)
    {
        context ??= new DefaultHttpContext();
        context.RequestServices ??= _services;
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("localhost");
        context.Request.PathBase = "/base";
        context.Request.Path = "/path";
        context.Request.QueryString = QueryString.FromUriComponent("?query=value");

        return context;
    }

    private static ServiceCollection CreateDefaultServiceCollection()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_dataprotectorProvider);
        services.AddSingleton<IJSRuntime, UnsupportedJavaScriptRuntime>();
        services.AddSingleton<NavigationManager, HttpNavigationManager>();
        services.AddSingleton<ILoggerFactory, NullLoggerFactory>();
        services.AddSingleton<ILogger<ComponentStatePersistenceManager>, NullLogger<ComponentStatePersistenceManager>>();
        services.AddSingleton<ComponentStatePersistenceManager>();
        services.AddSingleton(sp => sp.GetRequiredService<ComponentStatePersistenceManager>().State);
        services.AddSingleton<ServerComponentSerializer>();
        services.AddSingleton<HttpContextFormDataProvider>();
        services.AddAntiforgery();
        services.AddSingleton<ComponentStatePersistenceManager>();
        services.AddSingleton<PersistentComponentState>(sp => sp.GetRequiredService<ComponentStatePersistenceManager>().State);
        services.AddSingleton<AntiforgeryStateProvider, EndpointAntiforgeryStateProvider>();
        services.AddSingleton<ICascadingValueSupplier>(_ => new SupplyParameterFromFormValueProvider(null, ""));
        services.AddScoped<ResourceCollectionProvider>();
        services.AddScoped<ResourcePreloadService>();
        services.AddSingleton<IHostEnvironment>(new TestEnvironment(Environments.Development));
        return services;
    }

    private class RedirectComponent : ComponentBase
    {
        [Inject] NavigationManager NavigationManager { get; set; }

        [Parameter] public string RedirectUri { get; set; }

        [Parameter] public bool Force { get; set; }

        protected override void OnInitialized()
        {
            NavigationManager.NavigateTo(RedirectUri, Force);
        }
    }

    private class ExceptionComponent : ComponentBase
    {
        [Parameter] public bool IsAsync { get; set; }

        [Parameter] public bool JsInterop { get; set; }

        [Inject] IJSRuntime JsRuntime { get; set; }

        protected override async Task OnParametersSetAsync()
        {
            if (JsInterop)
            {
                await JsRuntime.InvokeAsync<int>("window.alert", "Interop!");
            }

            if (!IsAsync)
            {
                throw new InvalidOperationException("Threw an exception synchronously");
            }
            else
            {
                await Task.Yield();
                throw new InvalidOperationException("Threw an exception asynchronously");
            }
        }
    }

    private class OnAfterRenderComponent : ComponentBase
    {
        [Parameter] public OnAfterRenderState State { get; set; }

        protected override void OnAfterRender(bool firstRender)
        {
            State.OnAfterRenderRan = true;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.AddMarkupContent(0, "<p>Hello</p>");
        }
    }

    private class OnAfterRenderState
    {
        public bool OnAfterRenderRan { get; set; }
    }

    private class AsyncDisposableComponent : ComponentBase, IAsyncDisposable
    {
        [Parameter] public AsyncDisposableState State { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.AddMarkupContent(0, "<p>Hello</p>");
        }

        public ValueTask DisposeAsync()
        {
            State.AsyncDisposableRan = true;
            return default;
        }
    }

    class EmptyComponent : ComponentBase { }

    private class AsyncDisposableState
    {
        public bool AsyncDisposableRan { get; set; }
    }

    private class TestEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get => environmentName; set => throw new NotImplementedException(); }
        public string ApplicationName { get => "TestApp"; set => throw new NotImplementedException(); }
        public string ContentRootPath { get => AppContext.BaseDirectory; set => throw new NotImplementedException(); }
        public IFileProvider ContentRootFileProvider { get => throw new NotImplementedException(); set => throw new NotImplementedException(); }
    }
}
