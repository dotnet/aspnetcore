// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Microsoft.AspNetCore.InternalTesting;

public class TestSynchronizationContextTest
{
    [Fact]
    public void TestRunsWithSynchronizationContext()
    {
        Assert.NotNull(SynchronizationContext.Current);
    }

    [Fact]
    public async Task AwaitContinuationDoesNotRunOnCompletingThread()
    {
        var tcs = new TaskCompletionSource<bool>();
        var completingThreadId = 0;
        var thread = new Thread(() =>
        {
            // Give the test time to register its continuation before completing the task.
            Thread.Sleep(200);
            completingThreadId = Environment.CurrentManagedThreadId;
            tcs.SetResult(true);
            Thread.Sleep(200);
        });
        thread.Start();

        await tcs.Task;

        Assert.NotEqual(completingThreadId, Environment.CurrentManagedThreadId);
        thread.Join();
    }
}
