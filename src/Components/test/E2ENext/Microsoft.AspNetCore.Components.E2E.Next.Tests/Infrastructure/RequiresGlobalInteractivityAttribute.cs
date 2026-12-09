// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Runs a test only when the whole app is interactive, including the layout and the app's root components such as
/// <c>HeadOutlet</c>: with global interactivity, and in standalone and WebView apps. With per-page interactivity, the
/// host renders <c>HeadOutlet</c> statically, so the interactive pages can't change the document's head.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class RequiresGlobalInteractivityAttribute : ConditionBaseAttribute
{
    public RequiresGlobalInteractivityAttribute()
        : base(ConditionMode.Include)
    {
        IgnoreMessage = "The test requires a test configuration where the whole app, including its root components, is interactive.";
    }

    public override string GroupName => nameof(RequiresGlobalInteractivityAttribute);

    public override bool IsConditionMet =>
        TestRoot.Configuration.IsInteractive &&
        TestRoot.Configuration.Interactivity is InteractivityLocation.Global;
}
