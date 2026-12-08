// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Testing.Playwright;

/// <summary>
/// Sets an <see cref="AppContext"/> switch in the test's app process before the app starts (see
/// <see cref="Infrastructure.ServerStartOptions.AppContextSwitches"/>).
/// </summary>
/// <example>
/// <code>
/// [TestMethod]
/// [DataRow(true)]
/// [DataRow(false)]
/// [AppContextSwitch("Microsoft.AspNetCore.Components.Endpoints.NavigationManager.DisableThrowNavigationException", FromParameter = nameof(disableThrow))]
/// public async Task Redirects(bool disableThrow) { ... }
/// </code>
/// </example>
public sealed class AppContextSwitchAttribute : TestOptionAttribute
{
    private readonly bool? _isEnabled;

    /// <summary>Sets the switch to a fixed value.</summary>
    /// <param name="switchName">The name of the switch.</param>
    /// <param name="isEnabled">Whether the switch is enabled.</param>
    public AppContextSwitchAttribute(string switchName, bool isEnabled)
    {
        SwitchName = switchName;
        _isEnabled = isEnabled;
    }

    /// <summary>Sets the switch to the test argument that <see cref="TestOptionAttribute.FromParameter"/> names.</summary>
    /// <param name="switchName">The name of the switch.</param>
    public AppContextSwitchAttribute(string switchName)
    {
        SwitchName = switchName;
    }

    /// <summary>The name of the switch.</summary>
    public string SwitchName { get; }

    /// <inheritdoc/>
    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.App.AppContextSwitches[SwitchName] = GetValue(_isEnabled, testCase, $"[AppContextSwitch(\"{SwitchName}\")]") is bool isEnabled
            ? isEnabled
            : throw new InvalidOperationException($"[AppContextSwitch(\"{SwitchName}\")] needs a bool value.");
    }
}
