// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace BlazorE2E.Scenarios.StatePersistence;

/// <summary>
/// Decides when the state persistence scenarios' streaming components finish streaming on the server. The app's
/// implementation continues at once. Tests replace it to finish each streaming response when they are ready.
/// </summary>
public interface IStatePersistenceStreamingControl
{
    /// <summary>Waits until the component that streams as <paramref name="streamingId"/> can finish streaming.</summary>
    Task WaitForEndAsync(string streamingId);
}

/// <summary>Finishes streaming right away, but asynchronously, so that the components still stream.</summary>
public sealed class StatePersistenceStreamingControl : IStatePersistenceStreamingControl
{
    public async Task WaitForEndAsync(string streamingId) => await Task.Yield();
}
