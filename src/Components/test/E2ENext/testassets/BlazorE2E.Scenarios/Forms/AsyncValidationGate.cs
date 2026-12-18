// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace BlazorE2E.Scenarios.Forms;

// Test controlled gate that holds async DataAnnotations validation in the pending state until the
// test releases it, so the pending to settled transition is driven by a button click rather than by
// wall clock timing.
//
// Tests run in parallel against a shared app, so the hosts register the gate as a scoped service: each circuit, each
// WebAssembly app, and each web view page gets its own. The hosting component still resets it on mount.
public sealed class AsyncValidationGate
{
    private TaskCompletionSource _gate = Create();

    private static TaskCompletionSource Create()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Reset() => _gate = Create();

    public Task WaitAsync(CancellationToken cancellationToken) => _gate.Task.WaitAsync(cancellationToken);

    public void Release() => _gate.TrySetResult();
}
