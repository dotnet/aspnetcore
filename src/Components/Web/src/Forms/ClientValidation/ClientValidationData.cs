// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Components.Forms;

/// <summary>
/// Renders the per-form client-side validation carrier when client-side validation is activated
/// for the surrounding form and the registered <see cref="ClientValidationProvider"/> produces some content.
/// </summary>
internal sealed class ClientValidationData : IComponent, IDisposable
{
    private RenderHandle _handle;
    private bool _hasRendered;
    private bool _hasPendingRender;
    private bool _disposed;
    private RenderedFieldRegistry? _registry;
    private Action? _onFieldRegistered;
    private TaskCompletionSource<Task>? _initialRender;

    [Inject] private IServiceProvider Services { get; set; } = default!;

    [CascadingParameter] private EditContext? CurrentEditContext { get; set; }

    public void Attach(RenderHandle renderHandle) => _handle = renderHandle;

    public Task SetParametersAsync(ParameterView parameters)
    {
        parameters.SetParameterProperties(this);

        if (_hasRendered)
        {
            return Task.CompletedTask;
        }

        _hasRendered = true;

        // No surrounding EditForm, or no validator activated client validation for this form.
        if (CurrentEditContext is null
            || !CurrentEditContext.Properties.TryGetValue(typeof(DataAnnotationsValidator), out _))
        {
            return Task.CompletedTask;
        }

        var provider = Services.GetService<ClientValidationProvider>();
        if (provider is null)
        {
            return Task.CompletedTask;
        }

        // Inputs that rendered under this EditContext registered their field + HTML name into the registry.
        var registry = RenderedFieldRegistry.GetOrCreate(CurrentEditContext);
        var editContext = CurrentEditContext;
        _registry = registry;
        var initialRender = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        _initialRender = initialRender;

        RenderFragment rules = builder =>
        {
            if (_disposed || registry.Fields.Count == 0
                || !editContext.Properties.TryGetValue(typeof(DataAnnotationsValidator), out _))
            {
                return;
            }

            // Read the live fields after the input render batch has finished, so intermediate
            // registrations do not serialize partial payloads or precede the inputs in the stream.
            var fragment = provider.RenderClientValidationRules(editContext, registry.Fields);
            if (fragment is not null)
            {
                fragment(builder);
            }
        };

        void RenderRules()
        {
            if (_disposed || _hasPendingRender)
            {
                return;
            }

            _hasPendingRender = true;
            _handle.Render(builder =>
            {
                _hasPendingRender = false;

                builder.OpenComponent<DeferredRulesRenderer>(0);
                builder.AddComponentParameter(1, nameof(DeferredRulesRenderer.ChildContent), rules);
                builder.AddComponentParameter(2, nameof(DeferredRulesRenderer.RenderPending),
                    (Action<Task>)(task => initialRender.TrySetResult(task)));
                builder.CloseComponent();
            });
        }

        _onFieldRegistered = RenderRules;
        registry.OnFieldRegistered += _onFieldRegistered;
        RenderRules();

        // Initial rules must also be awaited under this component's streaming policy.
        // Later updates remain pending work of the streamable child alone.
        return initialRender.Task.Unwrap();
    }

    void IDisposable.Dispose()
    {
        _disposed = true;
        _initialRender?.TrySetResult(Task.CompletedTask);
        _registry?.OnFieldRegistered -= _onFieldRegistered;
    }

    [StreamRendering]
    private sealed class DeferredRulesRenderer : IComponent
    {
        private RenderHandle _handle;
        private Task? _pendingRender;

        [Parameter] public RenderFragment ChildContent { get; set; } = default!;
        [Parameter] public Action<Task> RenderPending { get; set; } = default!;

        public void Attach(RenderHandle renderHandle) => _handle = renderHandle;

        public Task SetParametersAsync(ParameterView parameters)
        {
            parameters.SetParameterProperties(this);

            // Returning the deferred task lets SSR track it as pending component work.
            var pendingRender = _pendingRender ??= RenderAfterBatchAsync();
            RenderPending(pendingRender);
            return pendingRender;
        }

        private async Task RenderAfterBatchAsync()
        {
            await Task.Yield();
            await _handle.Dispatcher.InvokeAsync(() =>
            {
                _pendingRender = null;
                _handle.Render(ChildContent);
            });
        }
    }
}
