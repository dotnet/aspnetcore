// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Runs a test only when the run's <see cref="TestConfiguration"/> hosts the scenarios in the Blazor Web App, for
/// behavior of blazor.web.js that the standalone and WebView hosts don't have.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class RequiresWebAppAttribute : ConditionBaseAttribute
{
    public RequiresWebAppAttribute()
        : base(ConditionMode.Include)
    {
        IgnoreMessage = "The test requires a test configuration that hosts the scenarios in the Blazor Web App.";
    }

    public override string GroupName => nameof(RequiresWebAppAttribute);

    public override bool IsConditionMet => TestRoot.Configuration.HostingModel is HostingModel.WebApp;
}
