// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// The level of a <see cref="BrowserConsoleMessage"/>, as the browser's developer tools show it.
/// </summary>
public enum BrowserConsoleLevel
{
    /// <summary><c>console.debug</c>.</summary>
    Verbose,

    /// <summary><c>console.log</c>, <c>console.info</c>, and the other console methods.</summary>
    Info,

    /// <summary><c>console.warn</c>.</summary>
    Warning,

    /// <summary>
    /// <c>console.error</c>, failed <c>console.assert</c> calls, uncaught exceptions, and unhandled promise rejections.
    /// Browsers also log failed resource loads and Content Security Policy violations as errors.
    /// </summary>
    Error,
}
