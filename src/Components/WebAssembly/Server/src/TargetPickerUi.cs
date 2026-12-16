// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Shared;

namespace Microsoft.AspNetCore.Components.WebAssembly.Server;

/// <summary>
/// Class for the target picker ui.
/// </summary>
/// <remarks>
/// Browser debugging of Blazor WebAssembly applications through this type is no longer supported.
/// The methods of this type do nothing.
/// </remarks>
[Obsolete(ObsoleteMessage, DiagnosticId = Obsoletions.UseWebAssemblyDebuggingDiagId, UrlFormat = Obsoletions.AspNetCoreDeprecate011Url)]
public class TargetPickerUi
{
    private const string ObsoleteMessage = "TargetPickerUi is obsolete. Remove usages of this type; it no longer displays a browser debugging target picker.";

    /// <summary>
    /// Initialize a new instance of <see cref="TargetPickerUi"/>.
    /// </summary>
    /// <param name="debugProxyUrl">The debug proxy url.</param>
    /// <param name="devToolsHost">The dev tools host.</param>
    [Obsolete(ObsoleteMessage, DiagnosticId = Obsoletions.UseWebAssemblyDebuggingDiagId, UrlFormat = Obsoletions.AspNetCoreDeprecate011Url)]
    public TargetPickerUi([StringSyntax(StringSyntaxAttribute.Uri)] string debugProxyUrl, string devToolsHost)
    {
    }

    /// <summary>
    /// Does nothing. Browser debugging is no longer supported.
    /// </summary>
    /// <param name="context">The <see cref="HttpContext"/>.</param>
    /// <returns>A completed <see cref="Task"/>.</returns>
    [Obsolete(ObsoleteMessage, DiagnosticId = Obsoletions.UseWebAssemblyDebuggingDiagId, UrlFormat = Obsoletions.AspNetCoreDeprecate011Url)]
    public Task DisplayFirefox(HttpContext context) => Task.CompletedTask;

    /// <summary>
    /// Does nothing. Browser debugging is no longer supported.
    /// </summary>
    /// <param name="context">The <see cref="HttpContext"/>.</param>
    /// <returns>A completed <see cref="Task"/>.</returns>
    [Obsolete(ObsoleteMessage, DiagnosticId = Obsoletions.UseWebAssemblyDebuggingDiagId, UrlFormat = Obsoletions.AspNetCoreDeprecate011Url)]
    public Task Display(HttpContext context) => Task.CompletedTask;
}
