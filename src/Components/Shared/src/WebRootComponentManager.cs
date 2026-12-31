// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.AspNetCore.Components.Rendering;
using static Microsoft.AspNetCore.Internal.LinkerFlags;

#if COMPONENTS_SERVER
using System.IO;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.Server.Circuits;

using Renderer = RemoteRenderer;

internal partial class RemoteRenderer
#elif COMPONENTS_WEBASSEMBLY
namespace Microsoft.AspNetCore.Components.WebAssembly.Rendering;

using Microsoft.JSInterop;
using Renderer = WebAssemblyRenderer;

internal partial class WebAssemblyRenderer
#else
#error WebRootComponentManager cannot be defined in this assembly.
#endif
{
    private WebRootComponentManager? _webRootComponentManager;
#if COMPONENTS_WEBASSEMBLY
    private readonly IJSRuntime _rootComponentJSRuntime;
#else
    internal Task AcknowledgeRootComponentDisposalAsync(int ssrComponentId)
        => Dispatcher.InvokeAsync(() => _webRootComponentManager?.AcknowledgeDisposalNotification(ssrComponentId));
#endif

    public WebRootComponentManager GetOrCreateWebRootComponentManager()
        => _webRootComponentManager ??= new(this);

    internal ValueTask TrackComponentDisposal(ComponentState componentState, ValueTask disposalTask)
        => _webRootComponentManager?.TrackComponentDisposal(componentState, disposalTask) ?? disposalTask;

    private void ObserveRootComponentDisposal(Task disposalTask)
        => disposalTask.ContinueWith(
            static (task, state) => ((Renderer)state!).HandleException(task.Exception!),
            this,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    // Manages components that get added, updated, or removed in Blazor Web scenarios
    // via Blazor endpoint invocations.
    public sealed class WebRootComponentManager(Renderer renderer)
    {
        private readonly Dictionary<int, WebRootComponent> _webRootComponents = new();
        private readonly Dictionary<int, HashSet<Task>> _pendingComponentDisposals = new();
#if COMPONENTS_SERVER
        private readonly HashSet<int> _disposingRootComponents = new();
        private readonly HashSet<int> _pendingDisposalNotifications = new();
        private bool _retryingDisposalNotifications;
#endif
        private Task _currentUpdateTask = Task.CompletedTask;

        public async Task AddRootComponentAsync(
            int ssrComponentId,
            [DynamicallyAccessedMembers(Component)] Type componentType,
            ComponentMarkerKey? key,
            WebRootComponentParameters parameters,
            Action<Exception>? onComponentInitializationFailed = null)
        {
#if COMPONENTS_SERVER
            if (_webRootComponents.Count + 1 > renderer._options.RootComponents.MaxJSRootComponents)
            {
                throw new InvalidOperationException("Exceeded the maximum number of allowed server interactive root components.");
            }
#endif

            if (_webRootComponents.ContainsKey(ssrComponentId))
            {
                throw new InvalidOperationException($"A root component with SSR component ID {ssrComponentId} already exists.");
            }

            if (!key.HasValue)
            {
                throw new InvalidOperationException("An invalid component marker key was provided.");
            }

            WebRootComponent component;
            try
            {
                component = WebRootComponent.Create(renderer, componentType, ssrComponentId, key.Value, parameters);
            }
            catch (Exception ex)
            {
                onComponentInitializationFailed?.Invoke(ex);
                throw;
            }

            _webRootComponents.Add(ssrComponentId, component);
            await _currentUpdateTask;

            try
            {
                await component.RenderAsync(renderer);
            }
            catch (Exception ex)
            {
                onComponentInitializationFailed?.Invoke(ex);
                throw;
            }
        }

        public Task UpdateRootComponentAsync(
            int ssrComponentId,
            [DynamicallyAccessedMembers(Component)] Type newComponentType,
            ComponentMarkerKey? newKey,
            WebRootComponentParameters newParameters)
        {
            var component = GetRequiredWebRootComponent(ssrComponentId);
            return component.UpdateAsync(renderer, newComponentType, newKey, newParameters, _currentUpdateTask);
        }

        public void RemoveRootComponent(int ssrComponentId, bool allowMissing = false)
        {
            if (allowMissing && !_webRootComponents.ContainsKey(ssrComponentId))
            {
#if COMPONENTS_SERVER
                // A failed add leaves no component to dispose, but the client still needs a terminal notification.
                if (!_disposingRootComponents.Contains(ssrComponentId))
                {
                    renderer.ObserveRootComponentDisposal(NotifyRootComponentDisposedAsync(ssrComponentId, Task.CompletedTask));
                }
#endif
                return;
            }

            var component = GetRequiredWebRootComponent(ssrComponentId);
            var (interactiveComponentId, _, _, _) = component;
#if COMPONENTS_SERVER
            _disposingRootComponents.Add(ssrComponentId);
#endif
            component.Remove(renderer);
            _webRootComponents.Remove(ssrComponentId);
            var disposalTask = _pendingComponentDisposals.TryGetValue(interactiveComponentId, out var pendingDisposals)
                ? Task.WhenAll(pendingDisposals)
                : Task.CompletedTask;
            renderer.ObserveRootComponentDisposal(NotifyRootComponentDisposedAsync(ssrComponentId, disposalTask));
        }

        internal ValueTask TrackComponentDisposal(ComponentState componentState, ValueTask disposalTask)
        {
            if (disposalTask.IsCompleted)
            {
                return disposalTask;
            }

            var root = componentState;
            while (root.ParentComponentState is { } parent)
            {
                root = parent;
            }

            if (!_pendingComponentDisposals.TryGetValue(root.ComponentId, out var pendingDisposals))
            {
                pendingDisposals = new();
                _pendingComponentDisposals.Add(root.ComponentId, pendingDisposals);
            }

            var task = disposalTask.AsTask();
            if (pendingDisposals.Add(task))
            {
                renderer.ObserveRootComponentDisposal(RemoveCompletedDisposalAsync(root.ComponentId, pendingDisposals, task));
            }

            return new ValueTask(task);
        }

        private async Task RemoveCompletedDisposalAsync(int rootComponentId, HashSet<Task> pendingDisposals, Task task)
        {
            // The renderer observes and reports disposal failures. This waiter only tracks their lifetime.
            await task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await renderer.Dispatcher.InvokeAsync(() =>
            {
                pendingDisposals.Remove(task);
                if (pendingDisposals.Count == 0)
                {
                    _pendingComponentDisposals.Remove(rootComponentId);
                }
            });
        }

        private async Task NotifyRootComponentDisposedAsync(int ssrComponentId, Task disposalTask)
        {
            // A root's descendants may still be disposing after its render batch and removal acknowledgement.
            await disposalTask.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
#if COMPONENTS_SERVER
            _disposingRootComponents.Remove(ssrComponentId);
            _pendingDisposalNotifications.Add(ssrComponentId);
            if (renderer._disposing || !renderer._client.Connected)
            {
                return;
            }
            await SendDisposalNotificationAsync(ssrComponentId);
            EnsureDisposalNotificationRetries();
#else
            await renderer._rootComponentJSRuntime.InvokeVoidAsync("Blazor._internal.endDisposeRootComponent", ssrComponentId);
#endif
        }

#if COMPONENTS_SERVER
        private async Task SendDisposalNotificationAsync(int ssrComponentId)
        {
            try
            {
                await renderer._client.SendCoreAsync("JS.EndDisposeRootComponent", [ssrComponentId]);
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException or OperationCanceledException)
            {
                renderer._logger.LogDebug(exception, "Sending disposal notification for SSR root component {SsrComponentId} failed.", ssrComponentId);
            }
        }

        private bool CanRetryDisposalNotifications =>
            !renderer._disposing && renderer._client.Connected && _pendingDisposalNotifications.Count > 0;

        private void EnsureDisposalNotificationRetries()
        {
            if (!_retryingDisposalNotifications && CanRetryDisposalNotifications)
            {
                renderer.ObserveRootComponentDisposal(RetryDisposalNotificationsAsync());
            }
        }

        private async Task RetryDisposalNotificationsAsync()
        {
            _retryingDisposalNotifications = true;
            var retryDelayMilliseconds = 1000;
            try
            {
                while (CanRetryDisposalNotifications)
                {
                    await Task.Delay(retryDelayMilliseconds);
                    if (!CanRetryDisposalNotifications)
                    {
                        break;
                    }

                    // A successful write can still be lost without disconnecting the client.
                    int[] pendingNotifications = [.. _pendingDisposalNotifications];
                    foreach (var ssrComponentId in pendingNotifications)
                    {
                        if (!CanRetryDisposalNotifications)
                        {
                            break;
                        }

                        if (_pendingDisposalNotifications.Contains(ssrComponentId))
                        {
                            await SendDisposalNotificationAsync(ssrComponentId);
                        }
                    }
                    retryDelayMilliseconds = Math.Min(retryDelayMilliseconds * 2, 5000);
                }
            }
            finally
            {
                _retryingDisposalNotifications = false;
            }
        }

        internal void AcknowledgeDisposalNotification(int ssrComponentId)
        {
            renderer.Dispatcher.AssertAccess();
            _pendingDisposalNotifications.Remove(ssrComponentId);
        }

        internal void ReplayPendingDisposalNotifications()
        {
            renderer.Dispatcher.AssertAccess();
            if (CanRetryDisposalNotifications)
            {
                // Retain notifications that may have been lost during disconnect until the client acknowledges them.
                int[] pendingNotifications = [.. _pendingDisposalNotifications];
                foreach (var ssrComponentId in pendingNotifications)
                {
                    renderer.ObserveRootComponentDisposal(SendDisposalNotificationAsync(ssrComponentId));
                }
                EnsureDisposalNotificationRetries();
            }
        }
#endif

        private WebRootComponent GetRequiredWebRootComponent(int ssrComponentId)
        {
            if (!_webRootComponents.TryGetValue(ssrComponentId, out var component))
            {
                throw new InvalidOperationException($"No root component exists with SSR component ID {ssrComponentId}.");
            }

            return component;
        }

#if COMPONENTS_SERVER
        internal IEnumerable<(int id, ComponentMarkerKey key, (Type componentType, ParameterView parameters))> GetRootComponents()
        {
            foreach (var (id, (_, key, type, parameters)) in _webRootComponents)
            {
                yield return (id, key, (type, parameters));
            }
        }

#endif
        internal ComponentMarkerKey GetRootComponentKey(int componentId)
        {
            foreach (var (_, candidate) in _webRootComponents)
            {
                var (id, key, _, _) = candidate;
                if (id == componentId)
                {
                    return key;
                }
            }

            return default;
        }

        internal void SetCurrentUpdateTask(Task postStateTask)
        {
            _currentUpdateTask = postStateTask;
        }

        private sealed class WebRootComponent
        {
            [DynamicallyAccessedMembers(Component)]
            private readonly Type _componentType;
            private readonly string _ssrComponentIdString;
            private readonly ComponentMarkerKey _key;

            private WebRootComponentParameters _latestParameters;
            private int _interactiveComponentId;

            public static WebRootComponent Create(
                Renderer renderer,
                [DynamicallyAccessedMembers(Component)] Type componentType,
                int ssrComponentId,
                ComponentMarkerKey key,
                WebRootComponentParameters initialParameters)
            {
                var ssrComponentIdString = ssrComponentId.ToString(CultureInfo.InvariantCulture);
                var interactiveComponentId = renderer.AddRootComponent(componentType, ssrComponentIdString);

                return new(componentType, ssrComponentIdString, key, interactiveComponentId, initialParameters);
            }

            private WebRootComponent(
                [DynamicallyAccessedMembers(Component)] Type componentType,
                string ssrComponentIdString,
                ComponentMarkerKey key,
                int interactiveComponentId,
                in WebRootComponentParameters initialParameters)
            {
                _componentType = componentType;
                _ssrComponentIdString = ssrComponentIdString;
                _key = key;
                _interactiveComponentId = interactiveComponentId;
                _latestParameters = initialParameters;
            }

            public void Deconstruct(
                out int interactiveComponentId,
                out ComponentMarkerKey key,
                out Type componentType,
                out ParameterView parameters)
            {
                interactiveComponentId = _interactiveComponentId;
                key = _key;
                componentType = _componentType;
                parameters = _latestParameters.Parameters;
            }

            public Task UpdateAsync(
                Renderer renderer,
                [DynamicallyAccessedMembers(Component)] Type newComponentType,
                ComponentMarkerKey? newKey,
                WebRootComponentParameters newParameters,
                Task currentUpdateTask)
            {
                if (_componentType != newComponentType)
                {
                    throw new InvalidOperationException("Cannot update components with mismatching types.");
                }

                if (!newKey.HasValue)
                {
                    throw new InvalidOperationException("An invalid component marker key was provided.");
                }

                if (!string.Equals(_key.LocationHash, newKey.Value.LocationHash, StringComparison.Ordinal) ||
                    !string.Equals(_key.FormattedComponentKey, newKey.Value.FormattedComponentKey, StringComparison.Ordinal))
                {
                    // The client should always supply updated parameters to a component with a matching key.
                    throw new InvalidOperationException("Cannot update components with mismatching keys.");
                }

                if (!string.IsNullOrEmpty(_key.FormattedComponentKey))
                {
                    // We can supply new parameters if the key has a @key value, because that means the client
                    // opted in to dynamic parameter updates.
                    _latestParameters = newParameters;
                    return RenderAsync(renderer, currentUpdateTask);
                }
                else
                {
                    if (_latestParameters.DefinitelyEquals(newParameters))
                    {
                        // The parameters haven't changed, so there's no work to do.
                        return Task.CompletedTask;
                    }
                    else
                    {
                        // The component parameters have changed. Rather than update the existing instance, we'll dispose
                        // it and replace it with a new one. This is because it's the client's choice how to
                        // match prerendered components with existing components, and we don't want to allow
                        // clients to maliciously assign parameters to the wrong component.
                        renderer.RemoveRootComponent(_interactiveComponentId);
                        _interactiveComponentId = renderer.AddRootComponent(_componentType, _ssrComponentIdString);
                        _latestParameters = newParameters;
                        return RenderAsync(renderer, currentUpdateTask);
                    }
                }
            }

            public Task RenderAsync(Renderer renderer)
            {
                return renderer.RenderRootComponentAsync(_interactiveComponentId, _latestParameters.Parameters);
            }

            public async Task RenderAsync(Renderer renderer, Task updateTask)
            {
                await updateTask;
                await renderer.RenderRootComponentAsync(_interactiveComponentId, _latestParameters.Parameters);
            }

            public void Remove(Renderer renderer)
            {
                renderer.RemoveRootComponent(_interactiveComponentId);
            }
        }
    }
}
