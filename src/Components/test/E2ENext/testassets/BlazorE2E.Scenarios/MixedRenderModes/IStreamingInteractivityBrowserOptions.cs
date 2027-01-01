// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components;

namespace BlazorE2E.Scenarios.MixedRenderModes;

/// <summary>
/// Browser options that the host renders on the streaming interactivity page for some of its states, for the browser
/// configuration tests. Only the Blazor Web App provides it; <c>ConfigureBrowser</c> belongs to the server.
/// </summary>
public interface IStreamingInteractivityBrowserOptions
{
    /// <summary>The content that adds the options, or <see langword="null"/> for none.</summary>
    RenderFragment? Render(bool hasCounters, bool isStreaming);
}
