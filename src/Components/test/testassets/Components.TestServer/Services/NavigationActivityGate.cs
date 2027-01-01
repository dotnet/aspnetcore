// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Server.Circuits;

namespace Components.TestServer.Services;

public sealed class NavigationActivityGate : CircuitHandler
{
    private int _remainingActivities;

    public TaskCompletionSource Entered { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Completed { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Arm(int skip)
    {
        Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Exchange(ref _remainingActivities, skip + 1);
    }

    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(Func<CircuitInboundActivityContext, Task> next)
        => async context =>
        {
            if (Interlocked.Decrement(ref _remainingActivities) == 0)
            {
                Entered.SetResult();
                await Release.Task;
                await next(context);
                Completed.SetResult();
            }
            else
            {
                await next(context);
            }
        };
}
