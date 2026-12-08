// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios.Streaming;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Continues the streaming scenarios when the test releases their server locks, one lock per step: each item, the end,
/// and the error. Requests that no test sent continue right away.
/// </summary>
internal sealed class LockedStreamingControl(TestSessionContext test) : IStreamingControl
{
    public const string End = "end";
    public const string Error = "error";

    public static string Item(int number) => $"item-{number}";

    /// <summary>Replaces the app's streaming control, as a service override of the app.</summary>
    public static void Register(IServiceCollection services) => services.AddScoped<IStreamingControl, LockedStreamingControl>();

    public Task WaitForItemAsync(int itemNumber) => test.WaitForLockAsync(Item(itemNumber));

    public Task WaitForEndAsync() => test.WaitForLockAsync(End);

    public Task WaitForErrorAsync() => test.WaitForLockAsync(Error);
}