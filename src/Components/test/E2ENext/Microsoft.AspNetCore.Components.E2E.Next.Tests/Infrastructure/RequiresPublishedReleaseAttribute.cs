// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Runs a test only when the apps run from their published output, built in Release, as CI runs them: their WebAssembly
/// is trimmed, with the Release defaults of the feature switches (Hot Reload is off, for example). Build the tests with
/// <c>-c Release -p:E2EAppMode=publish</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class RequiresPublishedReleaseAttribute : ConditionBaseAttribute
{
    private static readonly Assembly s_testAssembly = typeof(RequiresPublishedReleaseAttribute).Assembly;

    public RequiresPublishedReleaseAttribute()
        : base(ConditionMode.Include)
    {
        IgnoreMessage = "The test requires apps published in Release (build with -c Release -p:E2EAppMode=publish).";
    }

    public override string GroupName => nameof(RequiresPublishedReleaseAttribute);

    public override bool IsConditionMet =>
        s_testAssembly.GetCustomAttributes<AssemblyMetadataAttribute>().Any(a => a.Key == "E2EAppMode" && a.Value == "publish") &&
        s_testAssembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration == "Release";
}
