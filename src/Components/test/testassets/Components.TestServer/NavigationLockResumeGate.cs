// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.WebUtilities;

namespace TestServer;

public sealed class NavigationLockResumeGate : CircuitHandler
{
    private static readonly ConcurrentDictionary<string, Gate> Gates = new();
    private readonly NavigationManager _navigationManager;

    public NavigationLockResumeGate(NavigationManager navigationManager)
    {
        _navigationManager = navigationManager;
    }

    public static void Arm(string id)
    {
        if (!Gates.TryAdd(id, new Gate()))
        {
            throw new InvalidOperationException($"Gate '{id}' is already armed.");
        }
    }

    public static bool IsEntered(string id) => Gates[id].Entered.Task.IsCompleted;

    public static void Release(string id)
    {
        if (!Gates.TryRemove(id, out var gate))
        {
            throw new InvalidOperationException($"Gate '{id}' is not armed.");
        }

        gate.Release.SetResult();
    }

    public override async Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        var query = QueryHelpers.ParseQuery(new Uri(_navigationManager.Uri).Query);
        if (query.TryGetValue("navigationLockResumeGate", out var id) &&
            Gates.TryGetValue(id.ToString(), out var gate))
        {
            gate.Entered.TrySetResult();
            await gate.Release.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class Gate
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
