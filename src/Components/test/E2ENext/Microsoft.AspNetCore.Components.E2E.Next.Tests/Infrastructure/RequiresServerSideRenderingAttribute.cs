// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Runs a test only when the server renders the page's HTML in the run's <see cref="TestConfiguration"/>, with
/// static server-side rendering or with prerendering.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class RequiresServerSideRenderingAttribute : ConditionBaseAttribute
{
    public RequiresServerSideRenderingAttribute()
        : base(ConditionMode.Include)
    {
        IgnoreMessage = "The test requires a test configuration with static server-side rendering or prerendering.";
    }

    public override string GroupName => nameof(RequiresServerSideRenderingAttribute);

    public override bool IsConditionMet => TestRoot.Configuration.RendersOnServer;
}
