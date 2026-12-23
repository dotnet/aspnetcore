// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Sets a configuration value of the test's server (see <see cref="ServerStartOptions.Configuration"/>).
/// </summary>
/// <example>
/// <code>
/// [UITest]
/// [ServerConfiguration("Features:NewCheckout", "true")]
/// public partial class CheckoutTests : PageTest&lt;App&gt; { ... }
/// </code>
/// </example>
public sealed class ServerConfigurationAttribute : TestOptionAttribute
{
    private readonly string? _value;

    /// <summary>Sets the configuration value to a fixed value.</summary>
    /// <param name="key">The configuration key, for example <c>Section:Key</c>.</param>
    /// <param name="value">The value.</param>
    public ServerConfigurationAttribute(string key, string value)
    {
        Key = key;
        _value = value;
    }

    /// <summary>Sets the configuration value to the test argument that <see cref="TestOptionAttribute.FromParameter"/> names.</summary>
    /// <param name="key">The configuration key, for example <c>Section:Key</c>.</param>
    public ServerConfigurationAttribute(string key)
    {
        Key = key;
    }

    /// <summary>The configuration key, for example <c>Section:Key</c>.</summary>
    public string Key { get; }

    /// <inheritdoc/>
    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Server.Configuration[Key] = Convert.ToString(GetValue(_value, testCase, $"[ServerConfiguration(\"{Key}\")]"), CultureInfo.InvariantCulture)!;
    }
}
