// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Runs a test only when the run's <see cref="TestConfiguration"/> hosts the scenarios in the standalone WebAssembly app,
/// for tests of how standalone apps are hosted that don't depend on the rest of the configuration, such as the Blazor
/// gateway's tests.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class RequiresStandaloneWebAssemblyAttribute : ConditionBaseAttribute
{
    public RequiresStandaloneWebAssemblyAttribute()
        : base(ConditionMode.Include)
    {
        IgnoreMessage = $"The test requires {TestConfiguration.HostingModelVariable}=StandaloneWebAssembly.";
    }

    public override string GroupName => nameof(RequiresStandaloneWebAssemblyAttribute);

    public override bool IsConditionMet => TestRoot.Configuration.HostingModel is HostingModel.StandaloneWebAssembly;
}
