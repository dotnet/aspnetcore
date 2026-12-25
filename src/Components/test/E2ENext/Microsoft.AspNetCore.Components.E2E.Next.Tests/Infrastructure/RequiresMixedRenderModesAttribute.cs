// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Runs a test whose scenario renders components with explicit Server, WebAssembly, and Auto render modes on a
/// statically rendered page, so it doesn't depend on the run's render mode options. It runs once, in the
/// configuration where <see cref="TestConfiguration.RunsMixedRenderModeTests"/> is true.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class RequiresMixedRenderModesAttribute : ConditionBaseAttribute
{
    public RequiresMixedRenderModesAttribute()
        : base(ConditionMode.Include)
    {
        IgnoreMessage = $"The test chooses its own render modes, so it runs only with {TestConfiguration.RenderModeVariable}=Auto and default options for the rest.";
    }

    public override string GroupName => nameof(RequiresMixedRenderModesAttribute);

    public override bool IsConditionMet => TestRoot.Configuration.RunsMixedRenderModeTests;
}
