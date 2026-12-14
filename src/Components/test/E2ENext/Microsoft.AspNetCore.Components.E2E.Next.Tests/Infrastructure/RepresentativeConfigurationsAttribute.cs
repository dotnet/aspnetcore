// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Runs a test only in one configuration per renderer of the Blazor Web App: the Server and the WebAssembly render modes,
/// with the default options for the rest (global interactivity, prerendering). For large families of tests of a feature
/// whose behavior doesn't depend on the rest of the configuration, such as the Virtualize tests. Leave a few tests of the
/// feature without it, so that every configuration still runs the feature.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class RepresentativeConfigurationsAttribute : ConditionBaseAttribute
{
    public RepresentativeConfigurationsAttribute()
        : base(ConditionMode.Include)
    {
        IgnoreMessage = $"The test runs only with {TestConfiguration.RenderModeVariable}=Server or WebAssembly and the default options for the rest.";
    }

    public override string GroupName => nameof(RepresentativeConfigurationsAttribute);

    public override bool IsConditionMet =>
        TestRoot.Configuration.HostingModel is HostingModel.WebApp &&
        TestRoot.Configuration.RenderMode is TestRenderMode.Server or TestRenderMode.WebAssembly &&
        TestRoot.Configuration.Interactivity is InteractivityLocation.Global &&
        TestRoot.Configuration.Prerender;
}
