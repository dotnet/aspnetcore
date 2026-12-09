// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Skips a test when the Blazor Web App makes each scenario page interactive individually (per-page interactivity).
/// Static rendering, global interactivity, and the standalone and WebView apps still run it. For tests whose coverage with
/// per-page interactivity is deferred; say why where the attribute is applied.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class ExcludesPerPageInteractivityAttribute : ConditionBaseAttribute
{
    public ExcludesPerPageInteractivityAttribute()
        : base(ConditionMode.Exclude)
    {
        IgnoreMessage = $"The test doesn't run with {TestConfiguration.InteractivityVariable}=PerPage.";
    }

    public override string GroupName => nameof(ExcludesPerPageInteractivityAttribute);

    public override bool IsConditionMet =>
        TestRoot.Configuration.HostingModel is HostingModel.WebApp &&
        TestRoot.Configuration.IsInteractive &&
        TestRoot.Configuration.Interactivity is InteractivityLocation.PerPage;
}
