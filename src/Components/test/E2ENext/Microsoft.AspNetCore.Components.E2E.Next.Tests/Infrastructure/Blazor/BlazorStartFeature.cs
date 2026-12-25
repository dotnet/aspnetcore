// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

// Starts Blazor in each browser context of the test with the test's Blazor.start options (see
// BlazorStartOptionAttribute), before any page loads.
internal sealed class BlazorStartFeature : TestFeature
{
    public override async Task OnContextCreatedAsync(ITestFeatureHost test, IBrowserContext context)
    {
        if (test.Options.GetBlazorStartOptions() is { IsEmpty: false } blazorStart)
        {
            await context.ConfigureBlazorStartAsync(blazorStart);
        }
    }
}
