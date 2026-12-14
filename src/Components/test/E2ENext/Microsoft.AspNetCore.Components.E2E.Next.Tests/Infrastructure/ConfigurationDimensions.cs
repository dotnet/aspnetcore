// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// The options of a <see cref="TestConfiguration"/> beyond its hosting model and renderer. A test runs in one
/// configuration per hosting model and renderer, with the default value of each of these options, unless it declares
/// that it depends on an option with <see cref="DependsOnConfigurationAttribute"/>.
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

    All = Interactivity | Prerendering | AutoRenderMode,
}
