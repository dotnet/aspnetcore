// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Declares the configuration options, beyond the hosting model and the renderer, that a test's behavior depends on, so
/// that the test also runs in the configurations that change them. Without it, a test runs in one configuration per
/// hosting model and renderer, with global interactivity and prerendering, and not with the Auto render mode, and runs
/// WebAssembly in the standalone app when it can (see <see cref="ConfigurationDimensions.WebAssemblyHosting"/>).
/// </summary>
/// <remarks>
/// <para>
/// The attribute gives the test a test category per dimension. The test matrix that the build generates
/// (<c>e2e-matrix</c> in the test output) runs each configuration with a filter that selects the tests whose
/// categories include every option that the configuration changes from its default. Conditions such as
/// <see cref="RequiresCircuitAttribute"/> then still decide whether the test runs in that configuration.
/// </para>
/// <para>
/// Tests with <see cref="RequiresMixedRenderModesAttribute"/> run only in the Auto configuration, so they also need
/// <see cref="ConfigurationDimensions.AutoRenderMode"/>. The matrix generator reports tests that run in no configuration.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class DependsOnConfigurationAttribute : TestCategoryBaseAttribute
{
    public const string CategoryPrefix = "DependsOnConfiguration.";

    public DependsOnConfigurationAttribute(ConfigurationDimensions dimensions)
    {
        Dimensions = dimensions;
    }

    public ConfigurationDimensions Dimensions { get; }

    public override IList<string> TestCategories => GetCategories(Dimensions);

    public static IList<string> GetCategories(ConfigurationDimensions dimensions)
    {
        var categories = new List<string>();
        foreach (var dimension in new[] { ConfigurationDimensions.Interactivity, ConfigurationDimensions.Prerendering, ConfigurationDimensions.AutoRenderMode, ConfigurationDimensions.WebAssemblyHosting })
        {
            if (dimensions.HasFlag(dimension))
            {
                categories.Add(CategoryPrefix + dimension);
            }
        }

        return categories;
    }
}
