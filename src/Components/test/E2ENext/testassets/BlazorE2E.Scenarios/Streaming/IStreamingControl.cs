// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace BlazorE2E.Scenarios.Streaming;

/// <summary>
/// Decides when the streaming scenarios continue rendering. The app's implementation continues at once. Tests replace
/// it to continue when they are ready, so that they can observe each state of a streaming response.
/// </summary>
public interface IStreamingControl
{
    /// <summary>Waits until the page renders an item.</summary>
    /// <param name="itemNumber">The number of the item, starting at 1.</param>
    Task WaitForItemAsync(int itemNumber);

    /// <summary>Waits until the page finishes streaming.</summary>
    Task WaitForEndAsync();

    /// <summary>Waits until the page fails while it streams.</summary>
    Task WaitForErrorAsync();
}

/// <summary>Continues each step right away, but asynchronously, so that the pages still stream.</summary>
public sealed class StreamingControl : IStreamingControl
{
    public async Task WaitForItemAsync(int itemNumber) => await Task.Yield();

    public async Task WaitForEndAsync() => await Task.Yield();

    public async Task WaitForErrorAsync() => await Task.Yield();
}