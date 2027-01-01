// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

// Logs the exceptions of faulted tasks that nothing observed, which would otherwise go unnoticed, as errors. The runtime
// reports them on the finalizer thread when it collects the tasks, outside of any request, so only a test with a dedicated
// app instance owns them (see AppStartOptions.Dedicated). It doesn't mark them as observed, so the app behaves as it
// would without the test infrastructure.
internal sealed class UnobservedTaskExceptionLogger(ILoggerFactory loggerFactory) : IHostedService
{
    public const string Category = "System.Threading.Tasks.TaskScheduler";

    public static readonly EventId EventId = new(1, "UnobservedTaskException");

    private readonly ILogger _logger = loggerFactory.CreateLogger(Category);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        return Task.CompletedTask;
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs args)
        => _logger.LogError(EventId, args.Exception, "A task faulted, and nothing observed its exception.");
}
