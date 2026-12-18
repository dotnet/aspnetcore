// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Runs a test only when the scenario pages run on the WebAssembly runtime: with <c>WebAssembly</c>, with <c>Auto</c> on
/// a returning visit, and in the standalone app.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class RequiresWebAssemblyAttribute : ConditionBaseAttribute
{
    public RequiresWebAssemblyAttribute()
        : base(ConditionMode.Include)
    {
        IgnoreMessage = "The test requires a test configuration that runs pages on WebAssembly.";
    }

    public override string GroupName => nameof(RequiresWebAssemblyAttribute);

    public override bool IsConditionMet => TestRoot.Configuration.PageRendererName == "WebAssembly";
}
