// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Leaves Blazor stopped when the test's pages load, so the test sees what the server rendered, until the test starts
/// it with <see cref="BlazorStartExtensions.StartBlazorAsync(Microsoft.Playwright.IPage)"/>.
/// </summary>
public sealed class StartBlazorManuallyAttribute : TestOptionAttribute
{
    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.BlazorStart.StartManually = true;
    }
}
