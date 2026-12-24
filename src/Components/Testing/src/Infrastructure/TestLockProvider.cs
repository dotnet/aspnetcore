// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

// The locks that tests hold on code in the app (see RemoteLock and TestSessionContext.WaitForLockAsync). Every lock is
// held until a test releases it through POST /_test/lock/release?key=..., which also works before the app's code reaches
// the lock. A key is "{test session}:{lock name}", so tests that share the app have their own locks.
internal sealed class TestLockProvider
{
    private readonly ConcurrentDictionary<string, LockState> _locks = new(StringComparer.Ordinal);

    // Returns a task that completes when a test releases the lock. Calls with the same key return the same task.
    public Task WaitOn(string key)
    {
        var state = GetState(key);
        state.Reached.TrySetResult();
        return state.Released.Task;
    }

    // Releases the lock. Returns true if the lock was held.
    public bool Release(string key) => GetState(key).Released.TrySetResult();

    // Completes when the app's code first waits on the lock.
    public Task WaitUntilReachedAsync(string key) => GetState(key).Reached.Task;

    private LockState GetState(string key) => _locks.GetOrAdd(key, static _ => new LockState());

    private sealed class LockState
    {
        public TaskCompletionSource Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
