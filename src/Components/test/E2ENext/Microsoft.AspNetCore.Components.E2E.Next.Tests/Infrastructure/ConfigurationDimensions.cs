// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// The options of a <see cref="TestConfiguration"/> beyond its renderer. A test runs in one configuration per hosting
/// model and renderer, with the default value of each of these options, unless it declares that it depends on an option
/// with <see cref="DependsOnConfigurationAttribute"/>. WebAssembly is the exception: by default, a test runs it in the
/// standalone app when its conditions allow that, and in a Blazor Web App otherwise (<see cref="WebAssemblyHosting"/>).
/// </summary>
[Flags]
public enum ConfigurationDimensions
{
    None = 0,

    /// <summary>Global or per-page interactivity (<c>E2E_INTERACTIVITY</c>). The default is global.</summary>
    Interactivity = 1,

    /// <summary>Prerendering on or off (<c>E2E_PRERENDER</c>). The default is on.</summary>
    Prerendering = 2,

    /// <summary>
    /// The Auto render mode, on a first and on a returning visit (<c>E2E_RENDER_MODE=Auto</c>, <c>E2E_AUTO_VISIT</c>).
    /// By default, a test runs with the Server and WebAssembly render modes, which the Auto render mode resolves to.
    /// </summary>
    AutoRenderMode = 4,

    /// <summary>
    /// WebAssembly in a Blazor Web App as well as in the standalone app (<c>E2E_HOSTING_MODEL</c>). By default, a test
    /// that can run in the standalone app runs WebAssembly only there. A test that depends on another dimension runs in
    /// the Blazor Web App anyway, because the other dimensions are options of the Blazor Web App.
    /// </summary>
    WebAssemblyHosting = 8,

    All = Interactivity | Prerendering | AutoRenderMode | WebAssemblyHosting,
}
