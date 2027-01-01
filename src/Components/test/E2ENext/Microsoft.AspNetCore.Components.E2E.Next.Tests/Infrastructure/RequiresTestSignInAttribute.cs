// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Runs a test only when the run's <see cref="TestConfiguration"/> has a server that authenticates the browser's
/// requests, so the test can sign in with Components.Testing: the Blazor Web App, and the standalone app's host. The
/// WebView host has no such server.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class RequiresTestSignInAttribute : ConditionBaseAttribute
{
    public RequiresTestSignInAttribute()
        : base(ConditionMode.Include)
    {
        IgnoreMessage = "The test requires a test configuration whose server authenticates the browser's requests.";
    }

    public override string GroupName => nameof(RequiresTestSignInAttribute);

    public override bool IsConditionMet => TestRoot.Configuration.HostingModel is HostingModel.WebApp or HostingModel.StandaloneWebAssembly;
}
