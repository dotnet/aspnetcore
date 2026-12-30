// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Shared;

namespace Microsoft.AspNetCore.Builder;

/// <summary>
/// Legacy extension methods for Blazor WebAssembly debugging middleware.
/// </summary>
[Obsolete(Obsoletions.UseWebAssemblyDebuggingMessage, DiagnosticId = Obsoletions.UseWebAssemblyDebuggingDiagId, UrlFormat = Obsoletions.AspNetCoreDeprecate011Url)]
public static class WebAssemblyNetDebugProxyAppBuilderExtensions
{
    /// <summary>
    /// Does nothing. Browser debugging of Blazor WebAssembly applications through
    /// application middleware is no longer supported.
    /// </summary>
    [Obsolete(Obsoletions.UseWebAssemblyDebuggingMessage, DiagnosticId = Obsoletions.UseWebAssemblyDebuggingDiagId, UrlFormat = Obsoletions.AspNetCoreDeprecate011Url)]
    public static void UseWebAssemblyDebugging(this IApplicationBuilder app)
    {
    }
}
