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
    private RenderedFieldRegistry? _registry;
    private Action? _onFieldRegistered;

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

        void RenderRules()
        {
            if (_hasPendingRender)
            {
                return;
            }

            _hasPendingRender = true;
            _handle.Render(builder =>
            {
                _hasPendingRender = false;

                if (registry.Fields.Count == 0)
                {
                    return;
                }

                // Descendant inputs can register after this carrier initializes, so read the
                // current fields when the queued render executes and refresh on later registrations.
                var fragment = provider.RenderClientValidationRules(editContext, registry.Fields);
                if (fragment is not null)
                {
                    fragment(builder);
                }
            });
        }

        _onFieldRegistered = RenderRules;
        registry.OnFieldRegistered += _onFieldRegistered;
        RenderRules();

        return Task.CompletedTask;
    }

    void IDisposable.Dispose()
    {
        _registry?.OnFieldRegistered -= _onFieldRegistered;
    }
}
