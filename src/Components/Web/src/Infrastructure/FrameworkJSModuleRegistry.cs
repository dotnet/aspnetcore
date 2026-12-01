// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Microsoft.JSInterop;

namespace Microsoft.AspNetCore.Components.Web.Infrastructure;

internal sealed class FrameworkJSModuleRegistry(IJSInProcessRuntime jsRuntime) : IDisposable
{
    private readonly Dictionary<string, IJSInProcessObjectReference> _modules = new(StringComparer.Ordinal);
    private bool _disposed;

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "JS interop has a built-in converter for IJSInProcessObjectReference.")]
    public IJSInProcessObjectReference GetModule(string name)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_modules.TryGetValue(name, out var module))
        {
            module = jsRuntime.GetValue<IJSInProcessObjectReference>($"Blazor._internal.{name}");
            _modules.Add(name, module);
        }

        return module;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var module in _modules.Values)
        {
            module.Dispose();
        }

        _modules.Clear();
    }
}
