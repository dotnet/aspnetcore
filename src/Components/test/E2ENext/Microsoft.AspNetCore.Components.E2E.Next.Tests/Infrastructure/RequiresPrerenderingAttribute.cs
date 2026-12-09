// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Runs a test only when the run's <see cref="TestConfiguration"/> prerenders the interactive scenario pages, for
/// scenarios whose state comes from prerendering.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class RequiresPrerenderingAttribute : ConditionBaseAttribute
{
    public RequiresPrerenderingAttribute()
        : base(ConditionMode.Include)
    {
        IgnoreMessage = "The test requires a test configuration that prerenders interactive pages.";
    }

    public override string GroupName => nameof(RequiresPrerenderingAttribute);

    public override bool IsConditionMet =>
        TestRoot.Configuration.HostingModel is HostingModel.WebApp &&
        TestRoot.Configuration.IsInteractive &&
        TestRoot.Configuration.Prerender;
}
