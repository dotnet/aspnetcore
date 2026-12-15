// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Components.Endpoints;

public class MemoryCacheViewStoreTest
{
    [Fact]
    public async Task GetOrCreateAsync_ConcurrentCallersForSameKey_InvokeFactoryOnce()
    {
        var store = CreateStore();
        var options = new CacheStoreOptions();
        var value = new SerializedRenderFragment { Nodes = [new RenderTreeNode { Type = "markup", Content = "value" }] };

        var factoryInvocations = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async ValueTask<SerializedRenderFragment> Factory(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref factoryInvocations);
            await gate.Task;
            return value;
        }

        const int callers = 16;
        var tasks = new Task<SerializedRenderFragment>[callers];
        for (var i = 0; i < callers; i++)
        {
            tasks[i] = store.GetOrCreateAsync("key", Factory, options, default).AsTask();
        }

        // Release the single elected creator; all other callers observe its result.
        gate.SetResult();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, factoryInvocations);
        Assert.All(results, result => Assert.Equal(value, result));
    }

    [Fact]
    public async Task GetOrCreateAsync_AfterCreatorCompletes_ServesCachedValueWithoutFactory()
    {
        var store = CreateStore();
        var options = new CacheStoreOptions();
        var value = new SerializedRenderFragment { Nodes = [new RenderTreeNode { Type = "markup", Content = "value" }] };

        var factoryInvocations = 0;
        ValueTask<SerializedRenderFragment> Factory(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref factoryInvocations);
            return ValueTask.FromResult(value);
        }

        var first = await store.GetOrCreateAsync("key", Factory, options, default);
        var second = await store.GetOrCreateAsync("key", Factory, options, default);

        Assert.Equal(value, first);
        Assert.Equal(value, second);
        Assert.Equal(1, factoryInvocations);
    }

    [Fact]
    public async Task GetOrCreateAsync_EmptyPayload_IsNotCachedAndReinvokesFactory()
    {
        var store = CreateStore();
        var options = new CacheStoreOptions();
        var empty = new SerializedRenderFragment { Nodes = [] };

        var factoryInvocations = 0;
        ValueTask<SerializedRenderFragment> Factory(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref factoryInvocations);
            return ValueTask.FromResult(empty);
        }

        var first = await store.GetOrCreateAsync("key", Factory, options, default);
        var second = await store.GetOrCreateAsync("key", Factory, options, default);

        Assert.Equal(empty, first);
        Assert.Equal(empty, second);
        Assert.Equal(2, factoryInvocations);
    }

    [Fact]
    public async Task GetOrCreateAsync_LiveCachedComponentParameterExceedsSizeLimit_IsNotCached()
    {
        var store = new MemoryCacheViewStore(
            Options.Create(new RazorComponentsServiceOptions { CacheViewSizeLimit = 1_024 }),
            NullLogger<MemoryCacheViewStore>.Instance);
        var options = new CacheStoreOptions();

        using var builder = new RenderTreeBuilder();
        builder.OpenComponent<LargeParameterLiveComponent>(0);
        builder.AddComponentParameter(1, nameof(LargeParameterLiveComponent.Data), new string('a', 4_096));
        builder.CloseComponent();
        var frames = builder.GetFrames();
        var slice = new RenderTreeFrame[frames.Count];
        Array.Copy(frames.Array, 0, slice, 0, frames.Count);

        var writer = new CacheViewTextWriter(new StringWriter(), CacheVaryBy.None);
        writer.StartCapture();
        writer.CreateLiveCachedComponent(
            typeof(LargeParameterLiveComponent),
            renderMode: null,
            new RenderFragmentCapture(slice),
            NullLogger.Instance);
        writer.StopCapture();
        var oversizedFragment = writer.GetSerializedRenderFragment();

        var factoryInvocations = 0;
        ValueTask<SerializedRenderFragment> Factory(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref factoryInvocations);
            return ValueTask.FromResult(oversizedFragment);
        }

        await store.GetOrCreateAsync("key", Factory, options, default);
        await store.GetOrCreateAsync("key", Factory, options, default);

        Assert.Equal(2, factoryInvocations);
    }

    private static MemoryCacheViewStore CreateStore()
        => new(Options.Create(new RazorComponentsServiceOptions()), NullLogger<MemoryCacheViewStore>.Instance);

    [CacheBehavior(CacheBehavior.Rerender)]
    private sealed class LargeParameterLiveComponent : ComponentBase
    {
        [Parameter] public string? Data { get; set; }
    }
}
