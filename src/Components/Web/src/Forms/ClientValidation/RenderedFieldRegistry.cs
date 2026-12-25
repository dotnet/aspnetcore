// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Forms;

/// <summary>
/// Per-form registry of the inputs that rendered under an <see cref="EditContext"/> in static
/// SSR, mapping each <see cref="FieldIdentifier"/> to the HTML <c>name</c> it rendered with.
/// Stored in <see cref="EditContext.Properties"/> keyed by <c>typeof(RenderedFieldRegistry)</c>.
/// Written by <c>InputBase</c> as inputs initialize and read by <see cref="ClientValidationData"/>
/// when it emits the client-validation payload.
/// </summary>
internal sealed class RenderedFieldRegistry
{
    private readonly Dictionary<FieldIdentifier, string> _fields = [];
    private readonly Dictionary<FieldIdentifier, List<Registration>> _registrations = [];

    /// <summary>Gets the registered fields keyed by identifier, valued by rendered HTML name.</summary>
    public IReadOnlyDictionary<FieldIdentifier, string> Fields => _fields;

    /// <summary>Notifies the validation carrier when the live field mapping changes.</summary>
    public event Action? OnFieldRegistered;

    /// <summary>Registers a live input until the returned registration is disposed.</summary>
    public IDisposable Register(in FieldIdentifier fieldIdentifier, string renderedName)
    {
        if (!_registrations.TryGetValue(fieldIdentifier, out var registrations))
        {
            registrations = [];
            _registrations.Add(fieldIdentifier, registrations);
        }

        var registration = new Registration(this, fieldIdentifier, renderedName);
        registrations.Add(registration);
        var changed = !_fields.TryGetValue(fieldIdentifier, out var previousName) || previousName != renderedName;
        _fields[fieldIdentifier] = renderedName;
        if (changed)
        {
            OnFieldRegistered?.Invoke();
        }

        return registration;
    }

    private void Unregister(Registration registration)
    {
        var fieldIdentifier = registration.FieldIdentifier;
        var registrations = _registrations[fieldIdentifier];
        registrations.Remove(registration);
        if (registrations.Count == 0)
        {
            _registrations.Remove(fieldIdentifier);
            _fields.Remove(fieldIdentifier);
            OnFieldRegistered?.Invoke();
        }
        else
        {
            var renderedName = registrations[^1].RenderedName;
            if (_fields[fieldIdentifier] != renderedName)
            {
                _fields[fieldIdentifier] = renderedName;
                OnFieldRegistered?.Invoke();
            }
        }
    }

    private sealed class Registration(
        RenderedFieldRegistry owner,
        FieldIdentifier fieldIdentifier,
        string renderedName) : IDisposable
    {
        private RenderedFieldRegistry? _owner = owner;

        public FieldIdentifier FieldIdentifier { get; } = fieldIdentifier;

        public string RenderedName { get; } = renderedName;

        public void Dispose()
        {
            var owner = _owner;
            _owner = null;
            owner?.Unregister(this);
        }
    }

    /// <summary>Gets the registry for the context, creating and storing one if absent.</summary>
    public static RenderedFieldRegistry GetOrCreate(EditContext editContext)
    {
        if (editContext.Properties.TryGetValue(typeof(RenderedFieldRegistry), out var existing))
        {
            return (RenderedFieldRegistry)existing;
        }

        var registry = new RenderedFieldRegistry();
        editContext.Properties[typeof(RenderedFieldRegistry)] = registry;
        return registry;
    }

    /// <summary>Gets the registry for the context, or <see langword="null"/> if none was created.</summary>
    public static RenderedFieldRegistry? Get(EditContext editContext)
        => editContext.Properties.TryGetValue(typeof(RenderedFieldRegistry), out var existing)
            ? (RenderedFieldRegistry)existing
            : null;
}
