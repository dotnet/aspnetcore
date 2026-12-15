// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Http;

namespace Microsoft.AspNetCore.Components.WebAssembly.Server;

/// <summary>
/// Class for the target picker ui.
/// </summary>
/// <remarks>
/// Browser debugging of Blazor WebAssembly applications through this type is no longer supported.
/// The methods of this type do nothing.
/// </remarks>
public class TargetPickerUi
{
    /// <summary>
    /// Initialize a new instance of <see cref="TargetPickerUi"/>.
    /// </summary>
    /// <param name="debugProxyUrl">The debug proxy url.</param>
    /// <param name="devToolsHost">The dev tools host.</param>
    public TargetPickerUi([StringSyntax(StringSyntaxAttribute.Uri)] string debugProxyUrl, string devToolsHost)
    {
    }

    /// <summary>
    /// Does nothing. Browser debugging is no longer supported.
    /// </summary>
    /// <param name="context">The <see cref="HttpContext"/>.</param>
    /// <returns>A completed <see cref="Task"/>.</returns>
    public Task DisplayFirefox(HttpContext context) => Task.CompletedTask;

    /// <summary>
    /// Does nothing. Browser debugging is no longer supported.
    /// </summary>
    /// <param name="context">The <see cref="HttpContext"/>.</param>
    /// <returns>A completed <see cref="Task"/>.</returns>
    public Task Display(HttpContext context) => Task.CompletedTask;
}
