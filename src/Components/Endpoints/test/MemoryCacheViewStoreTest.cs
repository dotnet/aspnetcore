// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Components.Endpoints;

public class MemoryCacheViewStoreTest
{
    [Fact]
    public async Task GetOrCreateAsync_CanceledFactory_CancelsSharedTaskAndAllowsRefill()
    {
        using var store = CreateStore();
        var options = new CacheStoreOptions();
        var capture = new TaskCompletionSource<SerializedRenderFragment>(TaskCreationOptions.RunContinuationsAsynchronously);
        var creator = store.GetOrCreateAsync("key", _ => new ValueTask<SerializedRenderFragment>(capture.Task), options, default).AsTask();

        // The creator's returned task is distinct from the task published to waiters.
        var pendingField = typeof(MemoryCacheViewStore).GetField("_pending", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var pending = (System.Collections.Concurrent.ConcurrentDictionary<string, Task<SerializedRenderFragment>>)pendingField.GetValue(store)!;
        var sharedTask = pending["key"];
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        capture.SetCanceled(cancellation.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => creator.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(sharedTask.IsCanceled);
        Assert.False(pending.ContainsKey("key"));

        var value = new SerializedRenderFragment { Nodes = [new RenderTreeNode { Type = "markup", Content = "refilled" }] };
        Assert.Same(value, await store.GetOrCreateAsync("key", _ => ValueTask.FromResult(value), options, default));
        Assert.Same(value, await store.GetOrCreateAsync("key", _ => throw new InvalidOperationException("Must replay cached content."), options, default));
    }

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

    private static MemoryCacheViewStore CreateStore()
        => new(Options.Create(new RazorComponentsServiceOptions()), NullLogger<MemoryCacheViewStore>.Instance);
}
