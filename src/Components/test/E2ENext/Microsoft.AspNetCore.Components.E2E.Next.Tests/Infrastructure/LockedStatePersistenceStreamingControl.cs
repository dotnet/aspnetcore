// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using BlazorE2E.Scenarios.StatePersistence;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Finishes the state persistence scenarios' streaming when the test releases a server lock. A server lock stays released
/// for the rest of the test, so each response that streams with the same streaming ID waits on its own lock: the first
/// on <see cref="End(string, int)"/> with visit 1, the next with visit 2, and so on.
/// </summary>
internal sealed class LockedStatePersistenceStreamingControl(TestSessionContext test, LockedStatePersistenceStreamingControl.Visits visits)
    : IStatePersistenceStreamingControl
{
    /// <summary>The lock that the <paramref name="visit"/>th response that streams as <paramref name="streamingId"/> waits on.</summary>
    public static string End(string streamingId, int visit) => $"{streamingId}-{visit}";

    /// <summary>Replaces the app's control, as a service override of the app.</summary>
    public static void Register(IServiceCollection services)
    {
        services.AddSingleton<Visits>();
        services.AddScoped<IStatePersistenceStreamingControl, LockedStatePersistenceStreamingControl>();
    }

    public Task WaitForEndAsync(string streamingId) => test.WaitForLockAsync(End(streamingId, visits.Next(test.Id, streamingId)));

    // The responses that streamed so far, by test and streaming ID. Tests that share the app have their own counts.
    internal sealed class Visits
    {
        private readonly ConcurrentDictionary<(string? Test, string StreamingId), int> _counts = new();

        public int Next(string? test, string streamingId) => _counts.AddOrUpdate((test, streamingId), 1, static (_, count) => count + 1);
    }
}
