// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// The visit that a browser context simulates for components that use the Interactive Auto render mode.
/// </summary>
/// <remarks>
/// The Interactive Auto render mode chooses between Interactive Server and Interactive WebAssembly based on what the
/// browser remembers from earlier visits to the app. Use
/// <see cref="AutoRenderModeExtensions.PrepareAutoRenderModeVisitAsync(Microsoft.Playwright.IBrowserContext, AppInstance, AutoRenderModeVisit, string)"/>
/// to choose the visit for a browser context.
/// </remarks>
public enum AutoRenderModeVisit
{
    /// <summary>
    /// The browser has none of the app's WebAssembly resources. Auto components use Interactive Server, and the
    /// WebAssembly resources download in the background for later visits.
    /// </summary>
    FirstVisit,

    /// <summary>
    /// The browser has the app's current WebAssembly resources. Auto components use Interactive WebAssembly.
    /// </summary>
    ReturningVisit,

    /// <summary>
    /// The browser has WebAssembly resources from an earlier build of the app. Auto components use Interactive Server
    /// while the WebAssembly runtime loads in the background. Auto components added after it has loaded use
    /// Interactive WebAssembly.
    /// </summary>
    /// <remarks>
    /// Only the browser's record of the earlier build changes: its HTTP cache still has the current build's resources,
    /// so the runtime can load before the circuit starts, and Auto components then use Interactive WebAssembly. Hold
    /// the downloads with <see cref="WebAssemblyDownloadLock"/> to keep them on Interactive Server.
    /// </remarks>
    ReturningVisitAfterAppUpdate,
}
