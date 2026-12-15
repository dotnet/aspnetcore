// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Web.Internal;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.AspNetCore.Components.WebAssembly.Infrastructure;
using Microsoft.JSInterop;
using Microsoft.JSInterop.Infrastructure;
using Microsoft.JSInterop.WebAssembly;
using static Microsoft.AspNetCore.Internal.LinkerFlags;

namespace Microsoft.AspNetCore.Components.WebAssembly.Services;

internal sealed partial class DefaultWebAssemblyJSRuntime : WebAssemblyJSRuntime, IInternalWebJSInProcessRuntime
{
    public static readonly DefaultWebAssemblyJSRuntime Instance = new();

    private readonly RootTypeCache _rootComponentCache = new();
    private readonly LazyAssemblyLoader _lazyAssemblyLoader;
    private readonly HashSet<int> _failedRootComponentIds = new();
    private readonly Dictionary<string, Task> _pendingAssemblyLoads = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<RootComponentOperationBatch, PendingRootComponentBatch> _pendingRootComponentBatches = new();

    private sealed class PendingRootComponentBatch
    {
        public Dictionary<int, CancellationTokenSource> Preloads { get; } = new();
        public HashSet<int> FailedComponentIds { get; } = new();
    }

    internal Task PendingRootComponentUpdate { get; set; } = Task.CompletedTask;

    public ElementReferenceContext ElementReferenceContext { get; }

    public event Action<RootComponentOperationBatch, string>? OnUpdateRootComponents;

    [DynamicDependency(nameof(InvokeDotNet))]
    [DynamicDependency(nameof(EndInvokeJS))]
    [DynamicDependency(nameof(BeginInvokeDotNet))]
    [DynamicDependency(nameof(ReceiveByteArrayFromJS))]
    [DynamicDependency(nameof(UpdateRootComponentsCore))]
    [DynamicDependency(JsonSerialized, typeof(KeyValuePair<,>))]
    internal DefaultWebAssemblyJSRuntime()
    {
        _lazyAssemblyLoader = new LazyAssemblyLoader(this);
        ElementReferenceContext = new WebElementReferenceContext(this);
        JsonSerializerOptions.Converters.Add(new ElementReferenceJsonConverter(ElementReferenceContext));
    }

    public JsonSerializerOptions ReadJsonSerializerOptions() => JsonSerializerOptions;

    [JSExport]
    [SupportedOSPlatform("browser")]
    public static string? InvokeDotNet(
        string? assemblyName,
        string methodIdentifier,
        [JSMarshalAs<JSType.Number>] long dotNetObjectId,
        string argsJson)
    {
        var callInfo = new DotNetInvocationInfo(assemblyName, methodIdentifier, dotNetObjectId, callId: null);
        return DotNetDispatcher.Invoke(Instance, callInfo, argsJson);
    }

    [JSExport]
    [SupportedOSPlatform("browser")]
    public static void EndInvokeJS([StringSyntax(StringSyntaxAttribute.Json)] string argsJson)
    {
        WebAssemblyCallQueue.Schedule(argsJson, static argsJson =>
        {
            // This is not expected to throw, as it takes care of converting any unhandled user code
            // exceptions into a failure on the Task that was returned when calling InvokeAsync.
            DotNetDispatcher.EndInvokeJS(Instance, argsJson);
        });
    }

    [JSExport]
    [SupportedOSPlatform("browser")]
    public static void BeginInvokeDotNet(string? callId, string assemblyNameOrDotNetObjectId, string methodIdentifier, [StringSyntax(StringSyntaxAttribute.Json)] string argsJson)
    {
        // Figure out whether 'assemblyNameOrDotNetObjectId' is the assembly name or the instance ID
        // We only need one for any given call. This helps to work around the limitation that we can
        // only pass a maximum of 4 args in a call from JS to Mono WebAssembly.
        string? assemblyName;
        long dotNetObjectId;
        if (char.IsDigit(assemblyNameOrDotNetObjectId[0]))
        {
            dotNetObjectId = long.Parse(assemblyNameOrDotNetObjectId, CultureInfo.InvariantCulture);
            assemblyName = null;
        }
        else
        {
            dotNetObjectId = default;
            assemblyName = assemblyNameOrDotNetObjectId;
        }

        var callInfo = new DotNetInvocationInfo(assemblyName, methodIdentifier, dotNetObjectId, callId);
        WebAssemblyCallQueue.Schedule((callInfo, argsJson), static state =>
        {
            // This is not expected to throw, as it takes care of converting any unhandled user code
            // exceptions into a failure on the JS Promise object.
            DotNetDispatcher.BeginInvokeDotNet(Instance, state.callInfo, state.argsJson);
        });
    }

    [SupportedOSPlatform("browser")]
    [JSExport]
    public static void UpdateRootComponentsCore([StringSyntax(StringSyntaxAttribute.Json)] string operationsJson, string appState)
    {
        _ = Instance.UpdateRootComponentsAsync(operationsJson, appState);
    }

    internal Task UpdateRootComponentsAsync(string operationsJson, string appState)
    {
        var previousUpdate = PendingRootComponentUpdate;
        var completion = new TaskCompletionSource();
        PendingRootComponentUpdate = completion.Task;
        _ = ProcessRootComponentUpdateAsync(previousUpdate, completion, PrepareRootComponentBatchAsync(operationsJson, _lazyAssemblyLoader), appState);

        return completion.Task;
    }

    private async Task ProcessRootComponentUpdateAsync(Task previousUpdate, TaskCompletionSource completion, Task<RootComponentOperationBatch> preparation, string appState)
    {
        try
        {
            var operations = await preparation;
            await previousUpdate;
            CompleteRootComponentBatch(operations);
            OnUpdateRootComponents?.Invoke(operations, appState);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error deserializing root component operations: {ex}");
        }
        finally
        {
            completion.SetResult();
        }
    }

    [DynamicDependency(JsonSerialized, typeof(RootComponentOperation))]
    [DynamicDependency(JsonSerialized, typeof(RootComponentOperationBatch))]
    [DynamicDependency(JsonSerialized, typeof(ComponentMarkerKey))]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Root component and parameter types are preserved by the application.")]
    internal static Task<RootComponentOperationBatch> DeserializeOperationsAsync(string operationsJson, LazyAssemblyLoader loader)
        => Instance.PrepareRootComponentBatchAsync(operationsJson, loader);

    internal async Task<RootComponentOperationBatch> PrepareRootComponentBatchAsync(string operationsJson, LazyAssemblyLoader loader)
    {
        var batch = JsonSerializer.Deserialize(
            operationsJson,
            WebAssemblyJsonSerializerContext.Default.RootComponentOperationBatch)!;
        var pendingBatch = new PendingRootComponentBatch();
        _pendingRootComponentBatches.Add(batch, pendingBatch);
        foreach (var operation in batch.Operations)
        {
            if (operation.Type is RootComponentOperationType.Add or RootComponentOperationType.Update)
            {
                var cancellation = new CancellationTokenSource();
                pendingBatch.Preloads.Add(operation.SsrComponentId, cancellation);
            }
        }

        KeyValuePair<RootComponentOperationBatch, PendingRootComponentBatch>[]? pendingBatches = null;
        foreach (var operation in batch.Operations)
        {
            if (operation.Type is RootComponentOperationType.Update or RootComponentOperationType.Remove
                && _pendingRootComponentBatches.Count > 1)
            {
                // Cancellation can synchronously complete and remove a pending batch.
                foreach (var pending in pendingBatches ??= _pendingRootComponentBatches.ToArray())
                {
                    if (ReferenceEquals(pending.Key, batch) || !_pendingRootComponentBatches.ContainsKey(pending.Key))
                    {
                        continue;
                    }

                    foreach (var pendingOperation in pending.Key.Operations)
                    {
                        if (pendingOperation.SsrComponentId == operation.SsrComponentId
                            && (operation.Type == RootComponentOperationType.Remove || pendingOperation.Type == RootComponentOperationType.Update)
                            && pending.Value.Preloads.TryGetValue(operation.SsrComponentId, out var cancellation))
                        {
                            cancellation.Cancel();
                            break;
                        }
                    }
                }
            }
        }

        await Task.WhenAll(batch.Operations.Select(operation => PrepareOperationAsync(operation, loader, pendingBatch)));
        return batch;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Root component and parameter types are preserved by the application.")]
    private async Task PrepareOperationAsync(RootComponentOperation operation, LazyAssemblyLoader loader, PendingRootComponentBatch pendingBatch)
    {
        if (operation.Type == RootComponentOperationType.Remove || _failedRootComponentIds.Contains(operation.SsrComponentId))
        {
            return;
        }

        try
        {
            if (operation.Marker is null)
            {
                throw new InvalidOperationException($"The component operation of type '{operation.Type}' requires a '{nameof(operation.Marker)}' to be specified.");
            }

            pendingBatch.Preloads.TryGetValue(operation.SsrComponentId, out var cancellation);
            cancellation?.Token.ThrowIfCancellationRequested();
            var loading = Task.WhenAll(LazyAssemblyLoader.GetRequiredAssemblyNames(operation.Marker.Value)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(assemblyName => LoadMissingAssemblyAsync(assemblyName, loader)));
            if (cancellation is not null)
            {
                // Cancel only this root's wait, and observe faults even if cancellation wins before WaitAsync subscribes.
                _ = loading.ContinueWith(static task =>
                {
                    _ = task.Exception;
                }, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                await loading.WaitAsync(cancellation.Token);
            }
            else
            {
                await loading;
            }

            _rootComponentCache.ClearCache();
            ResolveOperationDescriptorsCore(new RootComponentOperationBatch { Operations = [operation] });
        }
        catch (Exception ex)
        {
            pendingBatch.FailedComponentIds.Add(operation.SsrComponentId);
            if (ex is not OperationCanceledException)
            {
                Console.Error.WriteLine($"Error deserializing root component operations: {ex}");
            }
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Root component and parameter types are preserved by the application.")]
    private async Task LoadMissingAssemblyAsync(string assemblyName, LazyAssemblyLoader loader)
    {
        if (!_pendingAssemblyLoads.TryGetValue(assemblyName, out var loading))
        {
            loading = loader.LoadMissingAssembliesAsync([assemblyName]);
            if (!loading.IsCompleted)
            {
                _pendingAssemblyLoads.Add(assemblyName, loading);
            }
        }

        try
        {
            await loading;
        }
        finally
        {
            if (_pendingAssemblyLoads.TryGetValue(assemblyName, out var pending) && ReferenceEquals(pending, loading))
            {
                _pendingAssemblyLoads.Remove(assemblyName);
            }
        }
    }

    internal void CompleteRootComponentBatch(RootComponentOperationBatch batch)
    {
        var pendingBatch = _pendingRootComponentBatches[batch];
        _pendingRootComponentBatches.Remove(batch);
        var operations = new List<RootComponentOperation>();
        foreach (var operation in batch.Operations)
        {
            var failed = pendingBatch.FailedComponentIds.Contains(operation.SsrComponentId);
            if (pendingBatch.Preloads.TryGetValue(operation.SsrComponentId, out var cancellation))
            {
                failed |= cancellation.IsCancellationRequested;
                cancellation.Dispose();
                if (failed && operation.Type == RootComponentOperationType.Add)
                {
                    _failedRootComponentIds.Add(operation.SsrComponentId);
                }
            }

            if (_failedRootComponentIds.Contains(operation.SsrComponentId))
            {
                if (operation.Type == RootComponentOperationType.Remove)
                {
                    _failedRootComponentIds.Remove(operation.SsrComponentId);
                }

                failed = true;
            }

            if (failed)
            {
                pendingBatch.FailedComponentIds.Add(operation.SsrComponentId);
            }
            else
            {
                operations.Add(operation);
            }
        }

        batch.Operations = operations.ToArray();
        if (pendingBatch.FailedComponentIds.Count > 0 && OperatingSystem.IsBrowser())
        {
            this.InvokeVoid("Blazor._internal.failUpdateRootComponents", batch.BatchId, pendingBatch.FailedComponentIds.ToArray());
        }
    }

    // Resolves component types for all non-Remove operations in a pre-parsed batch.
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Root components are in assemblies that don't get trimmed.")]
    internal static RootComponentOperationBatch ResolveOperationDescriptors(RootComponentOperationBatch batch)
        => Instance.ResolveOperationDescriptorsCore(batch);

    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Root components are in assemblies that don't get trimmed.")]
    private RootComponentOperationBatch ResolveOperationDescriptorsCore(RootComponentOperationBatch batch)
    {
        for (var i = 0; i < batch.Operations.Length; i++)
        {
            var operation = batch.Operations[i];
            if (operation.Type == RootComponentOperationType.Remove)
            {
                continue;
            }

            if (operation.Marker == null)
            {
                throw new InvalidOperationException($"The component operation of type '{operation.Type}' requires a '{nameof(operation.Marker)}' to be specified.");
            }

            var componentType = _rootComponentCache.GetRootType(operation.Marker!.Value.Assembly!, operation.Marker.Value.TypeName!)
                ?? throw new InvalidOperationException($"Root component type '{operation.Marker.Value.TypeName}' could not be found in the assembly '{operation.Marker.Value.Assembly}'.");
            var parameters = DeserializeComponentParameters(operation.Marker.Value);
            operation.Descriptor = new(componentType, parameters);
        }

        return batch;
    }

    static WebRootComponentParameters DeserializeComponentParameters(ComponentMarker marker)
    {
        var definitions = WebAssemblyComponentParameterDeserializer.GetParameterDefinitions(marker.ParameterDefinitions!);
        var values = WebAssemblyComponentParameterDeserializer.GetParameterValues(marker.ParameterValues!);
        var componentDeserializer = WebAssemblyComponentParameterDeserializer.Instance;
        var parameters = componentDeserializer.DeserializeParameters(definitions, values);

        return new(parameters, definitions, values.AsReadOnly());
    }

    [JSExport]
    [SupportedOSPlatform("browser")]
    private static void ReceiveByteArrayFromJS(int id, byte[] data)
    {
        DotNetDispatcher.ReceiveByteArray(Instance, id, data);
    }

    /// <inheritdoc />
    protected override Task<Stream> ReadJSDataAsStreamAsync(IJSStreamReference jsStreamReference, long totalLength, CancellationToken cancellationToken = default)
        => Task.FromResult<Stream>(PullFromJSDataStream.CreateJSDataStream(this, jsStreamReference, totalLength, cancellationToken));

    /// <inheritdoc />
    protected override Task TransmitStreamAsync(long streamId, DotNetStreamReference dotNetStreamReference)
    {
        return TransmitDataStreamToJS.TransmitStreamAsync(this, "Blazor._internal.receiveWebAssemblyDotNetDataStream", streamId, dotNetStreamReference);
    }

    string IInternalWebJSInProcessRuntime.InvokeJS(string identifier, string? argsJson, JSCallResultType resultType, long targetInstanceId)
        => InvokeJS(identifier, argsJson, resultType, targetInstanceId);

    string IInternalWebJSInProcessRuntime.InvokeJS(in JSInvocationInfo invocationInfo)
        => InvokeJS(invocationInfo);
}
