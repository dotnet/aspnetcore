// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net;
using System.Net.Http;
using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// What the suite's tests can do with an app that they started, through the suite's infrastructure in the app (see
/// <see cref="BlazorPageTest{TApp}"/>).
/// </summary>
public static class AppInstanceExtensions
{
    private static readonly HttpClient s_client = new();

    /// <summary>
    /// Runs a full garbage collection in the app process and waits until the finalizers of the collected objects have run.
    /// </summary>
    /// <remarks>
    /// Some outcomes only show when the runtime collects the app's objects. For example, when a task faults and nothing
    /// observes its exception, the runtime reports the exception when it finalizes the task, and the server log records it
    /// as an error. The runtime collects garbage whenever it decides to, so call this method to observe such outcomes
    /// deterministically. It collects what is unreachable when the app handles the call, so call it once the operation
    /// under test has finished. The app's background work and other tests leave garbage too, so to own what the
    /// finalizers log, the test needs a dedicated instance (see <see cref="AppStartOptions.Dedicated"/>). The end-of-test
    /// check of a dedicated app collects the garbage first too.
    /// </remarks>
    /// <param name="app">The app.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public static async Task CollectGarbageAsync(this AppInstance app, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(app);

        using var response = await s_client
            .PostAsync($"{app.DirectUrl}{ServerLogStartupFilter.GarbageCollectionPath}", content: null, cancellationToken);

        if (response.StatusCode is not HttpStatusCode.NoContent)
        {
            throw new InvalidOperationException(
                $"The app '{app.Name}' didn't collect garbage ({(int)response.StatusCode}). The suite does it only in apps " +
                $"that its tests start with {nameof(BlazorPageTest<object>)}.");
        }
    }
}
