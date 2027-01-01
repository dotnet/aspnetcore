// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Runs a test only when the scenario pages render with static server-side rendering, for tests of what only static
/// rendering does, such as handling form posts and redirections on the server.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class RequiresStaticRenderingAttribute : ConditionBaseAttribute
{
    public RequiresStaticRenderingAttribute()
        : base(ConditionMode.Include)
    {
        IgnoreMessage = $"The test requires {TestConfiguration.RenderModeVariable}=Static.";
    }

    public override string GroupName => nameof(RequiresStaticRenderingAttribute);

    public override bool IsConditionMet => TestRoot.Configuration.RenderMode is TestRenderMode.Static;
}
