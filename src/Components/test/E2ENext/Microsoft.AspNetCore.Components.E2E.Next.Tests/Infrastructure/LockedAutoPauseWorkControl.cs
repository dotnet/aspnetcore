// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios.AutoPause;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Keeps the auto-pause scenarios' work in flight until the test releases the server lock of the work's name. Work that
/// no test sent finishes right away.
/// </summary>
internal sealed class LockedAutoPauseWorkControl(TestSessionContext test) : IAutoPauseWorkControl
{
    /// <summary>Replaces the app's work control, as a service override of the app.</summary>
    public static void Register(IServiceCollection services) => services.AddScoped<IAutoPauseWorkControl, LockedAutoPauseWorkControl>();

    public Task WaitForReleaseAsync(string work) => test.WaitForLockAsync(work);
}
