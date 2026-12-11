// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json;
using Microsoft.AspNetCore.Components.WebAssembly.Infrastructure;

namespace Microsoft.AspNetCore.Components.WebAssembly.Services;

public class RootComponentOperationTest
{
    [Fact]
    public async Task FailedAdd_PreservesHealthySiblingsAndRemovals()
    {
        var runtime = new DefaultWebAssemblyJSRuntime();
        var missingAssemblyMarker = new ComponentMarker();
        missingAssemblyMarker.WriteWebAssemblyData("MissingRootComponentOperationTestAssembly", "MissingComponent", "[]", "[]");
        RootComponentOperationBatch dispatched = null!;
        runtime.OnUpdateRootComponents += (batch, _) => dispatched = batch;

        await runtime.UpdateRootComponentsAsync(Serialize(
            new RootComponentOperation { Type = RootComponentOperationType.Add, SsrComponentId = 1, Marker = missingAssemblyMarker },
            Operation(RootComponentOperationType.Add, 2),
            Operation(RootComponentOperationType.Update, 3),
            Operation(RootComponentOperationType.Remove, 4)), "state");

        Assert.NotNull(dispatched);
        Assert.Equal([2, 3, 4], dispatched.Operations.Select(operation => operation.SsrComponentId));
        Assert.Equal(typeof(TestComponent), dispatched.Operations[0].Descriptor!.ComponentType);
        Assert.Equal(typeof(TestComponent), dispatched.Operations[1].Descriptor!.ComponentType);
    }

    [Fact]
    public async Task RemoveBeforeDispatch_CancelsPreparedAddAndQueuedUpdate()
    {
        var runtime = new DefaultWebAssemblyJSRuntime();
        var gate = new TaskCompletionSource();
        runtime.PendingRootComponentUpdate = gate.Task;
        var dispatched = new List<(RootComponentOperationBatch Batch, string State)>();
        runtime.OnUpdateRootComponents += (batch, state) => dispatched.Add((batch, state));

        var add = runtime.UpdateRootComponentsAsync(Serialize(Operation(RootComponentOperationType.Add, 1)), "add-state");
        var update = runtime.UpdateRootComponentsAsync(Serialize(Operation(RootComponentOperationType.Update, 1)), "update-state");
        var remove = runtime.UpdateRootComponentsAsync(Serialize(Operation(RootComponentOperationType.Remove, 1)), "remove-state");

        Assert.Empty(dispatched);
        gate.SetResult();
        await Task.WhenAll(add, update, remove).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(["add-state", "update-state", "remove-state"], dispatched.Select(item => item.State));
        Assert.All(dispatched, item => Assert.Empty(item.Batch.Operations));

        await runtime.UpdateRootComponentsAsync(Serialize(Operation(RootComponentOperationType.Add, 1)), "retry-state");
        Assert.Single(dispatched[3].Batch.Operations);
    }

    [Fact]
    public async Task RemoveBeforeDispatch_CancelsPreparedUpdatesWithoutTombstoningLiveRoot()
    {
        var runtime = new DefaultWebAssemblyJSRuntime();
        var dispatched = new List<(RootComponentOperationBatch Batch, string State)>();
        runtime.OnUpdateRootComponents += (batch, state) => dispatched.Add((batch, state));
        await runtime.UpdateRootComponentsAsync(Serialize(Operation(RootComponentOperationType.Add, 1)), "add-state");

        var gate = new TaskCompletionSource();
        runtime.PendingRootComponentUpdate = gate.Task;
        var update = runtime.UpdateRootComponentsAsync(Serialize(Operation(RootComponentOperationType.Update, 1)), "update-state");
        var queuedUpdate = runtime.UpdateRootComponentsAsync(Serialize(Operation(RootComponentOperationType.Update, 1)), "queued-update-state");
        var remove = runtime.UpdateRootComponentsAsync(Serialize(
            Operation(RootComponentOperationType.Remove, 1),
            Operation(RootComponentOperationType.Add, 2)), "remove-state");

        Assert.Single(dispatched);
        gate.SetResult();
        await Task.WhenAll(update, queuedUpdate, remove).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(["add-state", "update-state", "queued-update-state", "remove-state"], dispatched.Select(item => item.State));
        Assert.Empty(dispatched[1].Batch.Operations);
        Assert.Empty(dispatched[2].Batch.Operations);
        Assert.Equal([1, 2], dispatched[3].Batch.Operations.Select(operation => operation.SsrComponentId));
        Assert.Equal(RootComponentOperationType.Remove, dispatched[3].Batch.Operations[0].Type);
        Assert.Equal(RootComponentOperationType.Add, dispatched[3].Batch.Operations[1].Type);

        await runtime.UpdateRootComponentsAsync(Serialize(Operation(RootComponentOperationType.Add, 1)), "readd-state");
        Assert.Equal(RootComponentOperationType.Add, Assert.Single(dispatched[4].Batch.Operations).Type);
    }

    [Fact]
    public async Task NewerUpdateBeforeDispatch_SupersedesOlderUpdatesButPreservesAdd()
    {
        var runtime = new DefaultWebAssemblyJSRuntime();
        var gate = new TaskCompletionSource();
        runtime.PendingRootComponentUpdate = gate.Task;
        var dispatched = new List<(RootComponentOperationBatch Batch, string State)>();
        runtime.OnUpdateRootComponents += (batch, state) => dispatched.Add((batch, state));

        var add = runtime.UpdateRootComponentsAsync(Serialize(Operation(RootComponentOperationType.Add, 1)), "add-state");
        var update = runtime.UpdateRootComponentsAsync(Serialize(Operation(RootComponentOperationType.Update, 1)), "update-state");
        var latestUpdate = runtime.UpdateRootComponentsAsync(Serialize(
            Operation(RootComponentOperationType.Update, 1),
            Operation(RootComponentOperationType.Add, 2)), "latest-state");

        Assert.Empty(dispatched);
        gate.SetResult();
        await Task.WhenAll(add, update, latestUpdate).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(["add-state", "update-state", "latest-state"], dispatched.Select(item => item.State));
        Assert.Equal(RootComponentOperationType.Add, Assert.Single(dispatched[0].Batch.Operations).Type);
        Assert.Empty(dispatched[1].Batch.Operations);
        Assert.Equal([1, 2], dispatched[2].Batch.Operations.Select(operation => operation.SsrComponentId));
        Assert.Equal(RootComponentOperationType.Update, dispatched[2].Batch.Operations[0].Type);
        Assert.Equal(RootComponentOperationType.Add, dispatched[2].Batch.Operations[1].Type);
    }

    [Fact]
    public async Task InitialAdd_RemainsCancelableUntilRegistration()
    {
        var runtime = new DefaultWebAssemblyJSRuntime();
        var loader = new LazyAssemblyLoader(runtime);
        var initial = await runtime.PrepareRootComponentBatchAsync(Serialize(
            Operation(RootComponentOperationType.Add, 1),
            Operation(RootComponentOperationType.Add, 2)), loader);
        var removal = await runtime.PrepareRootComponentBatchAsync(
            Serialize(Operation(RootComponentOperationType.Remove, 1)), loader);

        runtime.CompleteRootComponentBatch(initial);
        runtime.CompleteRootComponentBatch(removal);

        Assert.Equal(2, Assert.Single(initial.Operations).SsrComponentId);
        Assert.Empty(removal.Operations);
    }

    [Fact]
    public async Task FailedUpdate_DoesNotTombstoneLiveRoot()
    {
        var runtime = new DefaultWebAssemblyJSRuntime();
        var dispatched = new List<RootComponentOperationBatch>();
        runtime.OnUpdateRootComponents += (batch, _) => dispatched.Add(batch);

        await runtime.UpdateRootComponentsAsync(Serialize(Operation(RootComponentOperationType.Add, 1)), "");
        await runtime.UpdateRootComponentsAsync(Serialize(
            new RootComponentOperation { Type = RootComponentOperationType.Update, SsrComponentId = 1 }), "");
        await runtime.UpdateRootComponentsAsync(Serialize(Operation(RootComponentOperationType.Update, 1)), "");
        await runtime.UpdateRootComponentsAsync(Serialize(Operation(RootComponentOperationType.Remove, 1)), "");

        Assert.Single(dispatched[0].Operations);
        Assert.Empty(dispatched[1].Operations);
        Assert.Equal(RootComponentOperationType.Update, Assert.Single(dispatched[2].Operations).Type);
        Assert.Equal(RootComponentOperationType.Remove, Assert.Single(dispatched[3].Operations).Type);
    }

    [Fact]
    public async Task FailedAdd_SuppressesUpdatesUntilRemoval()
    {
        var runtime = new DefaultWebAssemblyJSRuntime();
        var dispatched = new List<RootComponentOperationBatch>();
        runtime.OnUpdateRootComponents += (batch, _) => dispatched.Add(batch);

        await runtime.UpdateRootComponentsAsync(Serialize(
            new RootComponentOperation { Type = RootComponentOperationType.Add, SsrComponentId = 1 }), "");
        await runtime.UpdateRootComponentsAsync(Serialize(Operation(RootComponentOperationType.Update, 1)), "");
        await runtime.UpdateRootComponentsAsync(Serialize(Operation(RootComponentOperationType.Remove, 1)), "");
        await runtime.UpdateRootComponentsAsync(Serialize(Operation(RootComponentOperationType.Add, 1)), "");

        Assert.All(dispatched.Take(3), batch => Assert.Empty(batch.Operations));
        Assert.Equal(RootComponentOperationType.Add, Assert.Single(dispatched[3].Operations).Type);
    }

    private static RootComponentOperation Operation(RootComponentOperationType type, int id)
    {
        var marker = new ComponentMarker();
        marker.WriteWebAssemblyData(typeof(TestComponent).Assembly.GetName().Name!, typeof(TestComponent).FullName!, "[]", "[]");
        return new() { Type = type, SsrComponentId = id, Marker = type == RootComponentOperationType.Remove ? null : marker };
    }

    private static string Serialize(params RootComponentOperation[] operations)
        => JsonSerializer.Serialize(new RootComponentOperationBatch { BatchId = 42, Operations = operations },
            WebAssemblyJsonSerializerContext.Default.RootComponentOperationBatch);

    private sealed class TestComponent : ComponentBase
    {
    }
}
