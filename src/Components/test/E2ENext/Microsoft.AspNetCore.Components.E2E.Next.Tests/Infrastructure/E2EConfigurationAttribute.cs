// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Declares a configuration of the test matrix: the options of a <see cref="TestConfiguration"/> that a run sets with
/// its <c>E2E_*</c> environment variables. Options that aren't set keep their defaults.
/// </summary>
/// <remarks>
/// The build reads these attributes from the test assembly and generates the matrix that CI runs (<c>e2e-matrix</c> in the
/// test output): each configuration's environment variables, its test filter (see
/// <see cref="DependsOnConfigurationAttribute"/>), and the CI shard that runs it.
/// </remarks>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class E2EConfigurationAttribute(string name) : Attribute
{
    /// <summary>The configuration's name, which CI uses for its Helix work item and its test run.</summary>
    public string Name { get; } = name;

    public HostingModel HostingModel { get; set; }

    public TestRenderMode RenderMode { get; set; }

    public InteractivityLocation Interactivity { get; set; }

    public bool Prerender { get; set; }

    public AutoRenderModeVisit AutoVisit { get; set; }

    /// <summary>
    /// Whether this configuration runs every test that its conditions allow, also where the matrix otherwise runs only the
    /// tests that depend on the configuration (see <see cref="DependsOnConfigurationAttribute"/>). For a configuration that
    /// is cheap and covers what the default configurations don't.
    /// </summary>
    public bool RunsAllTests { get; set; }

    /// <summary>
    /// The approximate time that a test takes in this configuration, in seconds, which the generator uses to balance the
    /// configurations across CI shards, and to split the long configurations into Helix work items and order them.
    /// </summary>
    public double EstimatedSecondsPerTest { get; set; } = 0.3;
}
