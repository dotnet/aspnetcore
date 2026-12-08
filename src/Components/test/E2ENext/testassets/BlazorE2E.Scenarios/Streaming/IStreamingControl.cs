// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace BlazorE2E.Scenarios.Streaming;

/// <summary>
/// Decides when the streaming scenarios continue rendering. The app's implementation continues at once. Tests replace
/// it to continue when they are ready, so that they can observe each state of a streaming response.
/// </summary>
public interface IStreamingControl
{
    /// <summary>
    /// Waits until the page renders its next item. Returns <see langword="false"/> when the page finishes streaming
    /// instead.
    /// </summary>
    /// <param name="itemNumber">The number of the next item, starting at 1.</param>
    Task<bool> WaitForNextItemAsync(int itemNumber);

    /// <summary>Waits until the page fails while it streams.</summary>
    Task WaitForErrorAsync();
}

/// <summary>Streams three items, and fails right away.</summary>
public sealed class StreamingControl : IStreamingControl
{
    public async Task<bool> WaitForNextItemAsync(int itemNumber)
    {
        await Task.Yield();
        return itemNumber <= 3;
    }

    public async Task WaitForErrorAsync() => await Task.Yield();
}