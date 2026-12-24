// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.Testing;

// A browser context that the test base classes created, with its tracing session. Disposing it finalizes the trace
// (and video), then closes the context.
internal sealed class TracedContext : IAsyncDisposable
{
    private readonly TracingSession _tracing;

    internal IBrowserContext Context { get; }

    internal TracingSession Tracing => _tracing;

    internal TracedContext(IBrowserContext context, TracingSession tracing)
    {
        Context = context;
        _tracing = tracing;
    }

    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        // TracingSession finalizes the trace (and may close the context to flush video).
        await _tracing.DisposeAsync().ConfigureAwait(false);

        // TracingSession only closes the context when video recording is enabled; in the much more common
        // no-video path the context would otherwise leak until the shared IBrowser is disposed.
        try
        {
            await Context.CloseAsync().ConfigureAwait(false);
        }
        catch
        {
            // already closed by TracingSession's video-flush path; ignore
        }
    }
}
