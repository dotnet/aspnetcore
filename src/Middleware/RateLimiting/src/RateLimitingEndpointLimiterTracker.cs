// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;

namespace Microsoft.AspNetCore.RateLimiting;

/// <summary>
/// Holds the endpoint limiters created by <see cref="RateLimitingMiddleware"/> so the service provider disposes them
/// along with its other singletons. A host that recycles a service provider without stopping the application, or one
/// that is disposed without ever being stopped, then still releases them.
/// </summary>
internal sealed class RateLimitingEndpointLimiterTracker : IDisposable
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
        lock (_limiters)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        // Nothing can be added once _disposed is set, so the list is safe to read outside the lock.
        foreach (var limiter in _limiters)
        {
            limiter.Dispose();
        }
    }
}
