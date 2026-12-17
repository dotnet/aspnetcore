// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class TestSessionContextTests
{
    // A test can release a lock between the moment the app's code reaches it and the moment the code awaits it. The code
    // still continues through its synchronization context, as when the test releases the lock later.
    [Fact]
    public void WaitForLockAsync_ContinuesThroughTheSynchronizationContext_WhenTheLockIsReleasedAlready()
    {
        var locks = new TestLockProvider();
        locks.Release(TestSessionContext.GetLockKey("session", "lock"));
        var test = new TestSessionContext("session", locks);
        var synchronizationContext = new QueueingSynchronizationContext();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(synchronizationContext);
        try
        {
            var wait = test.WaitForLockAsync("lock", TestContext.Current.CancellationToken);
            Assert.False(wait.IsCompleted);

            synchronizationContext.RunQueuedWork();
            Assert.True(wait.IsCompletedSuccessfully);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private sealed class QueueingSynchronizationContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object State)> _work = new();

        public override void Post(SendOrPostCallback d, object state) => _work.Enqueue((d, state));

        public void RunQueuedWork()
        {
            while (_work.TryDequeue(out var work))
            {
                work.Callback(work.State);
            }
        }
    }
}
