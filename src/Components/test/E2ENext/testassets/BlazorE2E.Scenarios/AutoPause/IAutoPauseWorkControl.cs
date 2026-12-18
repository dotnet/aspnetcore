// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace BlazorE2E.Scenarios.AutoPause;

/// <summary>
/// Decides when the auto-pause scenarios' work (a download, an upload, or an interop call) finishes. The app's
/// implementation finishes it at once. Tests replace it to keep the work in flight until they release it.
/// </summary>
public interface IAutoPauseWorkControl
{
    /// <summary>Waits until the work may finish.</summary>
    /// <param name="work">The name of the work, such as <c>js-to-dotnet</c>.</param>
    Task WaitForReleaseAsync(string work);
}

/// <summary>Finishes the work right away.</summary>
public sealed class AutoPauseWorkControl : IAutoPauseWorkControl
{
    public Task WaitForReleaseAsync(string work) => Task.CompletedTask;
}
