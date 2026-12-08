// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.Testing.Playwright;

/// <summary>
/// Makes the test's app record the entries of a log category for the test's server log from <see cref="Level"/> on, for
/// example the debug events of <c>Microsoft.AspNetCore.Components.Server</c>. Other categories keep the app's levels
/// (see <see cref="Infrastructure.ServerStartOptions.ServerLogLevels"/>).
/// </summary>
/// <example>
/// <code>
/// [ServerLogLevel("Microsoft.AspNetCore.Components.Server", LogLevel.Debug)]
/// public partial class CircuitTests : PageTest&lt;App&gt; { ... }
/// </code>
/// </example>
/// <param name="category">The log category, usually a namespace or the full name of a type, or <c>Default</c> for all categories.</param>
/// <param name="level">The minimum level of the entries to record.</param>
public sealed class ServerLogLevelAttribute(string category, LogLevel level) : TestOptionAttribute
{
    /// <summary>The log category, usually a namespace or the full name of a type, or <c>Default</c> for all categories.</summary>
    public string Category { get; } = category;

    /// <summary>The minimum level of the entries to record.</summary>
    public LogLevel Level { get; } = level;

    /// <inheritdoc/>
    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.App.ServerLogLevels[Category] = Level;
    }
}
