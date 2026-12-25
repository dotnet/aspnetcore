// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Runs a test only when the run's <see cref="TestConfiguration"/> runs the scenario pages interactively on the server,
/// in a circuit: with the Server render mode, or with Auto on a first visit.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class RequiresCircuitAttribute : ConditionBaseAttribute
{
    public RequiresCircuitAttribute()
        : base(ConditionMode.Include)
    {
        IgnoreMessage = "The test requires a test configuration that runs pages in a circuit.";
    }

    public override string GroupName => nameof(RequiresCircuitAttribute);

    public override bool IsConditionMet =>
        TestRoot.Configuration.HostingModel is HostingModel.WebApp &&
        TestRoot.Configuration.PageRendererName == "Server";
}
