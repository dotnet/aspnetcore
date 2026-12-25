// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

// Installs the readiness script in each browser context of the test, before any page loads, so that the waits for Blazor
// observe the pages from their start (see BlazorReadinessExtensions).
internal sealed class BlazorReadinessFeature : TestFeature
{
    public override Task OnContextCreatedAsync(ITestFeatureHost test, IBrowserContext context)
        => BlazorReadinessExtensions.InstallAsync(context);
}
