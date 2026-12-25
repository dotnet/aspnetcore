// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Runs the test's server in the hosting environment named <paramref name="environmentName"/>, such as <c>Testing</c>,
/// so the app loads that environment's settings, for example <c>appsettings.Testing.json</c> (see
/// <see cref="ServerStartOptions.EnvironmentName"/>).
/// </summary>
/// <example>
/// <code>
/// [assembly: ServerEnvironment("Testing")]
/// </code>
/// </example>
/// <param name="environmentName">The name of the environment.</param>
public sealed class ServerEnvironmentAttribute(string environmentName) : TestOptionAttribute
{
    /// <summary>Gets the name of the environment.</summary>
    public string EnvironmentName { get; } = environmentName ?? throw new ArgumentNullException(nameof(environmentName));

    /// <inheritdoc/>
    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Server.EnvironmentName = EnvironmentName;
    }
}
