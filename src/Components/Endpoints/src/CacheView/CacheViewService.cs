// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Components.HotReload;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.Endpoints;

internal sealed partial class CacheViewService : IDisposable
{
    private static readonly object _inFlightResolutionsItemKey = new();

    private static readonly JsonSerializerOptions _jsonOptions = ServerComponentSerializationSettings.JsonSerializationOptions;
    private static readonly ComponentParametersTypeCache _parametersTypeCache = new();
    private static readonly ConcurrentDictionary<Type, (CacheBehavior? Behavior, CacheVaryBy? Condition)> _liveComponentAttributeByType = new();
    private readonly ICacheViewStore _store;
    private readonly ILogger<CacheView> _logger;

    static CacheViewService()
    {
        if (HotReloadManager.IsSupported)
        {
            HotReloadManager.Default.OnDeltaApplied += _liveComponentAttributeByType.Clear;
        }
    }

    public CacheViewService(ICacheViewStore store, ILoggerFactory loggerFactory)
    {
        _store = store;
        _logger = loggerFactory.CreateLogger<CacheView>();

        if (HotReloadManager.IsSupported)
        {
            HotReloadManager.Default.OnDeltaApplied += _store.Clear;
        }
    }

    public void Dispose()
    {
        if (HotReloadManager.IsSupported)
        {
            HotReloadManager.Default.OnDeltaApplied -= _store.Clear;
        }
    }

    public static bool IsCacheableComponent(Type componentType, CacheVaryBy varyBy)
    {
        var (behavior, condition) = _liveComponentAttributeByType.GetOrAdd(componentType, static type =>
            (type.GetCustomAttribute<CacheBehaviorAttribute>(inherit: true)?.Behavior,
             type.GetCustomAttribute<CacheConditionAttribute>(inherit: true)?.VaryBy));

        if (behavior is null && condition is null)
        {
            return true;
        }

        var conditionVaryBy = condition ?? CacheVaryBy.None;
        var varyByMatches = conditionVaryBy != CacheVaryBy.None && (conditionVaryBy & varyBy) == conditionVaryBy;

        if (behavior == CacheBehavior.Throw && !varyByMatches)
        {
            throw new InvalidOperationException(
                $"Component '{componentType.FullName}' cannot be used inside a CacheView because its output depends on per-request state ([CacheBehavior(CacheBehavior.Throw)]{(conditionVaryBy != CacheVaryBy.None ? $", [CacheCondition({FormatVaryByFlags(conditionVaryBy)})]" : "")}) that cannot be safely cached and replayed. " +
                (conditionVaryBy != CacheVaryBy.None
                    ? $"To fix this, configure the CacheView to vary by {conditionVaryBy}, or move the component outside the CacheView."
                    : "To fix this, move the component outside the CacheView."));
        }

        return varyByMatches;
    }

    private static string FormatVaryByFlags(CacheVaryBy varyBy)
        => "CacheVaryBy." + varyBy.ToString().Replace(", ", " | CacheVaryBy.");

    // HEAD shares GET's cache entries: it renders the identical representation, and the server drops the
    // response body below the capturing writer, so a HEAD-populated entry matches a GET-populated one.
    private static bool IsCacheableRequestMethod(string method)
        => HttpMethods.IsGet(method) || HttpMethods.IsHead(method);

    public async Task<CacheViewRenderState?> PrepareAsync(CacheView cacheView, HttpContext httpContext)
    {
        var previousState = cacheView.PreparationState ?? cacheView.RenderState;
        // Rendering inside a streaming render context is not supported yet.
        if (!cacheView.Enabled || !IsCacheableRequestMethod(httpContext.Request.Method) || cacheView.IsInStreamingContext)
        {
            cacheView.PreparationState = null;
            if (previousState is not null)
            {
                AbandonCapture(previousState, httpContext);
            }

            return null;
        }

        var key = CacheViewKeyResolver.ComputeKey(cacheView, httpContext);
        var resolutions = GetInFlightResolutions(httpContext);
        if (previousState is not null && previousState.Key != key)
        {
            // The previous key will no longer reach EndCapture when this state is replaced.
            AbandonCapture(previousState, httpContext);
        }

        if (resolutions.TryGetValue(key, out var existing))
        {
            if (!ReferenceEquals(existing.Owner, cacheView))
            {
                throw new InvalidOperationException(
                    "Multiple CacheView components resolved to the same cache key. " +
                    "A CacheView was rendered more than once at the same position in the component tree (for example, a reusable component used multiple times, or a CacheView in a loop), so its output cannot be cached unambiguously. " +
                    $"Set a unique {nameof(CacheView.CacheKey)} on each CacheView so every CacheView on the page has a distinct cache key.");
            }

            if (previousState is { PreparationTask: { IsCompleted: false } preparationTask } preparingState && preparingState.Key == key)
            {
                if (!preparingState.IsCacheHit)
                {
                    preparingState.Content = cacheView.ChildContent;
                }

                await preparationTask;
                return preparingState;
            }

            if (previousState is { CaptureCompletion: not null } pendingCapture && pendingCapture.Key == key)
            {
                // The creator's capture must survive re-renders until HTML is emitted.
                pendingCapture.Content = cacheView.ChildContent;
                return pendingCapture;
            }
        }

        var state = new CacheViewRenderState(key, GetVaryBy(cacheView))
        {
            Content = cacheView.ChildContent,
        };
        cacheView.PreparationState = state;
        state.PreparationTask = PrepareStateAsync(cacheView, state, existing.Task, existing.AbandonedCapture, httpContext);
        await state.PreparationTask;
        return state;
    }

    private async Task PrepareStateAsync(
        CacheView cacheView,
        CacheViewRenderState state,
        Task<SerializedRenderFragment?>? existingResolution,
        Task? abandonedCapture,
        HttpContext httpContext)
    {
        try
        {
            if (existingResolution is not null)
            {
                if (abandonedCapture is null)
                {
                    await ApplyDuplicateResolutionAsync(state, state.Key, existingResolution);
                    return;
                }

                try
                {
                    // The old store operation must release its key before this component can refill it.
                    await abandonedCapture.WaitAsync(httpContext.RequestAborted);
                }
                catch (OperationCanceledException) when (!httpContext.RequestAborted.IsCancellationRequested)
                {
                    // Cancellation is expected for an abandoned capture, but not for this request.
                }
            }

            if (!ReferenceEquals(cacheView.PreparationState, state))
            {
                return;
            }

            var resolution = new TaskCompletionSource<SerializedRenderFragment?>(TaskCreationOptions.RunContinuationsAsynchronously);
            GetInFlightResolutions(httpContext)[state.Key] = (cacheView, resolution.Task, null);

            await ResolveOrBeginCreateAsync(cacheView, state, resolution, httpContext.RequestAborted);
        }
        finally
        {
            if (!ReferenceEquals(cacheView.PreparationState, state))
            {
                OnCacheViewDisposed(state);
            }
        }
    }

    private void AbandonCapture(CacheViewRenderState state, HttpContext httpContext)
    {
        var abandonedCapture = state.PendingStoreTask;
        OnCacheViewDisposed(state);
        if (abandonedCapture is not null)
        {
            var resolutions = GetInFlightResolutions(httpContext);
            var previousResolution = resolutions[state.Key];
            resolutions[state.Key] = (previousResolution.Owner, previousResolution.Task, abandonedCapture);
        }
    }

    public static void ThrowIfNestedInsideCapturingCacheView(TextWriter output)
    {
        if (output is CacheViewTextWriter { IsCapturing: true })
        {
            throw new InvalidOperationException(
                "A CacheView cannot be nested inside another CacheView. The inner CacheView's output " +
                "would be frozen into the outer cache entry and replayed on later requests, which is unsafe for " +
                "per-request content such as antiforgery tokens, authentication-dependent output, or interactive " +
                "component markers. Move the CacheView so it is not nested inside another one.");
        }
    }

    public static bool TryBeginWrite(CacheViewRenderState? state, CacheView cacheView, TextWriter output, out TextWriter wrappedOutput)
    {
        if (state is { CaptureCompletion: not null })
        {
            var captureWriter = new CacheViewTextWriter(output, state.VaryBy);
            captureWriter.StartCapture();
            state.ActiveWriter = captureWriter;
            wrappedOutput = captureWriter;
            return true;
        }

        if (output is not CacheViewTextWriter)
        {
            var validationWriter = new CacheViewTextWriter(output, GetVaryBy(cacheView));
            validationWriter.StartValidation();
            wrappedOutput = validationWriter;
            return true;
        }

        wrappedOutput = output;
        return false;
    }

    public void EndCapture(CacheViewRenderState? state, bool completed)
    {
        var writer = state?.ActiveWriter;
        if (state is null || writer is null)
        {
            return;
        }

        var completion = state.CaptureCompletion;
        var pending = state.PendingStoreTask;

        try
        {
            if (!completed)
            {
                completion?.TrySetCanceled();
                return;
            }
            writer.StopCapture();
            completion?.TrySetResult(writer.GetSerializedRenderFragment());
        }
        catch (Exception ex)
        {
            completion?.TrySetException(ex);
        }
        finally
        {
            state.ActiveWriter = null;
            state.CaptureCompletion = null;
            state.PendingStoreTask = null;
            if (pending is not null)
            {
                _ = ObserveCacheStorePersistAsync(state.Key, pending);
            }
        }
    }

    public void OnCacheViewDisposed(CacheViewRenderState state)
    {
        var completion = state.CaptureCompletion;
        var pending = state.PendingStoreTask;

        if (completion is not null && !completion.Task.IsCompleted)
        {
            completion.TrySetCanceled();
        }

        state.ActiveWriter = null;
        state.CaptureCompletion = null;
        state.PendingStoreTask = null;

        // Cancelling CaptureCompletion above faults the creator's store factory. Observe the resulting
        // task so it does not surface as an unobserved task exception when the cacheView is disposed
        // before EndCapture runs.
        if (pending is not null)
        {
            _ = ObserveCacheStorePersistAsync(state.Key, pending);
        }
    }

    public static CacheVaryBy GetVaryBy(CacheView cacheView)
    {
        var result = CacheVaryBy.None;

        if (!string.IsNullOrEmpty(cacheView.VaryByQuery))
        {
            result |= CacheVaryBy.Query;
        }

        if (!string.IsNullOrEmpty(cacheView.VaryByRoute))
        {
            result |= CacheVaryBy.Route;
        }

        if (!string.IsNullOrEmpty(cacheView.VaryByHeader))
        {
            result |= CacheVaryBy.Header;
        }

        if (!string.IsNullOrEmpty(cacheView.VaryByCookie))
        {
            result |= CacheVaryBy.Cookie;
        }

        if (cacheView.VaryByUser)
        {
            result |= CacheVaryBy.User;
        }

        if (cacheView.VaryByCulture)
        {
            result |= CacheVaryBy.Culture;
        }

        return result;
    }

    // Reached only when the same CacheView instance re-renders within the request: it reuses the
    // result of its original in-flight resolution rather than creating a second cache entry.
    private async Task ApplyDuplicateResolutionAsync(CacheViewRenderState state, string key, Task<SerializedRenderFragment?> resolution)
    {
        SerializedRenderFragment? cachedPayload;
        try
        {
            cachedPayload = await resolution;
        }
        catch (Exception ex)
        {
            Log.BoundaryReRenderFromFaultedResolution(_logger, key, ex);
            return;
        }

        if (cachedPayload is not null && DeserializeCachedContent(cachedPayload) is { } cachedContent)
        {
            state.IsCacheHit = true;
            state.Content = cachedContent;
        }
        else
        {
            Log.BoundaryReRenderingFresh(_logger, key);
        }
    }

    private async Task ResolveOrBeginCreateAsync(CacheView cacheView, CacheViewRenderState state, TaskCompletionSource<SerializedRenderFragment?> resolution, CancellationToken cancellationToken)
    {
        var captureCompletion = new TaskCompletionSource<SerializedRenderFragment>(TaskCreationOptions.RunContinuationsAsynchronously);
        var factoryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        state.CaptureCompletion = captureCompletion;

        var options = new CacheStoreOptions
        {
            ExpiresAfter = cacheView.ExpiresAfter,
            ExpiresOn = cacheView.ExpiresOn,
            ExpiresSliding = cacheView.ExpiresSliding,
        };

        try
        {
            var inflight = _store.GetOrCreateAsync(
                state.Key,
                async ct =>
                {
                    factoryStarted.TrySetResult();
                    return await captureCompletion.Task.WaitAsync(ct);
                },
                options,
                cancellationToken).AsTask();

            // Abandonment must retain the operation even before the store elects a creator.
            state.PendingStoreTask = inflight;

            // Wait for whichever happens first: the cached value is available or our factory got invoked (we're the creator).
            var firstFinished = await Task.WhenAny(inflight, factoryStarted.Task);
            if (firstFinished == inflight)
            {
                // Cache hit: we are not the creator, so clear the capture reservation so TryBeginWrite does
                // not capture this cacheView's output.
                state.CaptureCompletion = null;
                state.PendingStoreTask = null;
                SerializedRenderFragment cachedPayload;
                try
                {
                    cachedPayload = await inflight;
                }
                catch (OperationCanceledException) when (!factoryStarted.Task.IsCompleted && !cancellationToken.IsCancellationRequested)
                {
                    // Another request may abandon its capture (for example, after changing keys).
                    // Render fresh without reserving a replacement capture or cancelling this request.
                    cancellationToken.ThrowIfCancellationRequested();
                    resolution.TrySetResult(null);
                    return;
                }
                state.IsCacheHit = true;
                // Successfully restored content replaces the original ChildContent.
                // Checks in the original fragment and components restored as cached markup do not run again.
                // Live components rerender and rerun their checks, but receive cached parameter values.
                // Include values that affect the output in the cache key, or run the checks outside the cached subtree.
                state.Content = DeserializeCachedContent(cachedPayload) ?? cacheView.ChildContent;
                resolution.TrySetResult(cachedPayload);
            }
            else
            {
                // We are the creator: re-renders reuse the pending capture.
                resolution.TrySetResult(null);
            }
        }
        catch (Exception ex)
        {
            resolution.TrySetException(ex);
            throw;
        }
    }

    private RenderFragment? DeserializeCachedContent(SerializedRenderFragment? payload)
    {
        if (payload is null || payload.Nodes.Count == 0)
        {
            return null;
        }

        try
        {
            return RenderFragmentSerializer.Deserialize(payload.Nodes, _jsonOptions, _parametersTypeCache);
        }
        catch (Exception ex)
        {
            Log.RestoreFromCacheFailed(_logger, ex);
            return null;
        }
    }

    private async Task ObserveCacheStorePersistAsync(string key, Task<SerializedRenderFragment> pending)
    {
        try
        {
            await pending;
        }
        catch (OperationCanceledException)
        {
            // Request aborted while persisting; nothing to log.
        }
        catch (Exception ex)
        {
            Log.PersistFailed(_logger, key, ex);
        }
    }

    private static Dictionary<string, (CacheView Owner, Task<SerializedRenderFragment?> Task, Task? AbandonedCapture)> GetInFlightResolutions(HttpContext httpContext)
    {
        if (httpContext.Items[_inFlightResolutionsItemKey] is not Dictionary<string, (CacheView Owner, Task<SerializedRenderFragment?> Task, Task? AbandonedCapture)> resolutions)
        {
            resolutions = new Dictionary<string, (CacheView, Task<SerializedRenderFragment?>, Task?)>(StringComparer.Ordinal);
            httpContext.Items[_inFlightResolutionsItemKey] = resolutions;
        }

        return resolutions;
    }

    private static partial class Log
    {
        [LoggerMessage(1, LogLevel.Debug, "CacheView with cache key '{Key}' re-rendered within the same request but no cached content was available; rendering its child content fresh.", EventName = "BoundaryReRenderingFresh")]
        public static partial void BoundaryReRenderingFresh(ILogger logger, string key);

        [LoggerMessage(4, LogLevel.Debug, "CacheView with cache key '{Key}' re-rendered within the same request but its original resolution faulted; rendering its child content fresh.", EventName = "BoundaryReRenderFromFaultedResolution")]
        public static partial void BoundaryReRenderFromFaultedResolution(ILogger logger, string key, Exception exception);

        [LoggerMessage(2, LogLevel.Warning, "Failed to restore CacheView from cached data. Falling back to fresh render.", EventName = "RestoreFromCacheFailed")]
        public static partial void RestoreFromCacheFailed(ILogger logger, Exception exception);

        [LoggerMessage(3, LogLevel.Warning, "Failed to persist CacheView entry for key '{Key}'.", EventName = "PersistFailed")]
        public static partial void PersistFailed(ILogger logger, string key, Exception exception);
    }
}
