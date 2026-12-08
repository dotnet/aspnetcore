// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Runs a test only when the run's <see cref="TestConfiguration"/> renders the app interactively.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class RequiresInteractivityAttribute : ConditionBaseAttribute
{
    public RequiresInteractivityAttribute()
        : base(ConditionMode.Include)
    {
        IgnoreMessage = "The test requires an interactive test configuration.";
    }

    public override string GroupName => nameof(RequiresInteractivityAttribute);

    public override bool IsConditionMet => TestRoot.Configuration.IsInteractive;
}
