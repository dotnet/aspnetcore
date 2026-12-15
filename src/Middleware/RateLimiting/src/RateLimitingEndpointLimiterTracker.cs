// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.ExceptionServices;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;

namespace Microsoft.AspNetCore.RateLimiting;

/// <summary>
/// Holds the endpoint limiters created by <see cref="RateLimitingMiddleware"/> so the service provider disposes them
/// along with its other singletons. A host that recycles a service provider without stopping the application, or one
/// that is disposed without ever being stopped, then still releases them.
/// </summary>
internal sealed class RateLimitingEndpointLimiterTracker : IDisposable, IAsyncDisposable
{
    private readonly List<PartitionedRateLimiter<HttpContext>> _limiters = new();
    private bool _disposed;

    /// <summary>
    /// Adds a limiter to be disposed with the service provider. A limiter tracked after disposal is disposed at once.
    /// </summary>
    /// <param name="limiter">The limiter created by the middleware.</param>
    public void Track(PartitionedRateLimiter<HttpContext> limiter)
    {
        ArgumentNullException.ThrowIfNull(limiter);

        lock (_limiters)
        {
            if (!_disposed)
            {
                _limiters.Add(limiter);
                return;
            }
        }

        limiter.Dispose();
    }

    public void Dispose()
    {
        var limiters = TakeLimiters();
        if (limiters is null)
        {
            return;
        }

        // A limiter can throw while it is being disposed, and one failure must not leave the rest running, so every
        // limiter is disposed before the first exception is reported.
        List<Exception>? exceptions = null;
        foreach (var limiter in limiters)
        {
            try
            {
                limiter.Dispose();
            }
            catch (Exception ex)
            {
                (exceptions ??= new()).Add(ex);
            }
        }

        ThrowIfAny(exceptions);
    }

    public async ValueTask DisposeAsync()
    {
        var limiters = TakeLimiters();
        if (limiters is null)
        {
            return;
        }

        // The provider is being disposed asynchronously, so give the limiters their asynchronous disposal path rather
        // than the synchronous one, which would skip a custom limiter's DisposeAsyncCore.
        List<Exception>? exceptions = null;
        foreach (var limiter in limiters)
        {
            try
            {
                await limiter.DisposeAsync();
            }
            catch (Exception ex)
            {
                (exceptions ??= new()).Add(ex);
            }
        }

        ThrowIfAny(exceptions);
    }

    private List<PartitionedRateLimiter<HttpContext>>? TakeLimiters()
    {
        lock (_limiters)
        {
            if (_disposed)
            {
                return null;
            }

            _disposed = true;

            // Nothing can be added once _disposed is set, so the list is safe to read outside the lock.
            return _limiters;
        }
    }

    private static void ThrowIfAny(List<Exception>? exceptions)
    {
        if (exceptions is null)
        {
            return;
        }

        if (exceptions.Count == 1)
        {
            ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
        }

        throw new AggregateException(exceptions);
    }
}
