// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Declares an option that a test needs, on top of the run's <see cref="TestConfiguration"/> (see
/// <see cref="TestOptions"/>).
/// </summary>
/// <remarks>
/// Apply the attribute to a test class to apply the option to every test in the class, or to a test method. Method
/// attributes override class attributes with the same key, and a class or method can't set the same option twice.
/// For data-driven tests, an option can take its value from a test argument (<see cref="FromParameter"/>), so each data
/// row runs with the options that it needs.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public abstract class TestOptionAttribute : Attribute
{
    /// <summary>
    /// The name of the test method parameter whose argument is the option's value. Use it instead of a value in the
    /// attribute. On a test class, every test method in the class needs the parameter.
    /// </summary>
    public string? FromParameter { get; set; }

    /// <summary>
    /// Adds the option to <paramref name="options"/>.
    /// </summary>
    /// <param name="options">The options to add to.</param>
    /// <param name="testCase">The running test, with its arguments.</param>
    public abstract void Apply(TestOptions options, UITestCase testCase);

    private protected object GetValue(object? value, UITestCase testCase, string description)
        => (value, FromParameter) switch
        {
            ({ } fixedValue, null) => fixedValue,
            (null, { } parameterName) => testCase.GetArgument<object>(parameterName),
            _ => throw new InvalidOperationException($"{description} needs either a value or {nameof(FromParameter)}, but not both."),
        };
}

/// <summary>
/// Sets an <see cref="AppContext"/> switch in the app process before the app starts.
/// </summary>
/// <example>
/// <code>
/// [TestMethod]
/// [DataRow(true)]
/// [DataRow(false)]
/// [AppContextSwitch(FrameworkSwitches.DisableThrowNavigationException, FromParameter = nameof(disableThrowNavigationException))]
/// public async Task Redirects(bool disableThrowNavigationException) { ... }
/// </code>
/// </example>
public sealed class AppContextSwitchAttribute : TestOptionAttribute
{
    private readonly bool? _isEnabled;

    /// <summary>Sets the switch to a fixed value.</summary>
    public AppContextSwitchAttribute(string switchName, bool isEnabled)
    {
        SwitchName = switchName;
        _isEnabled = isEnabled;
    }

    /// <summary>Sets the switch to the test argument that <see cref="TestOptionAttribute.FromParameter"/> names.</summary>
    public AppContextSwitchAttribute(string switchName)
    {
        SwitchName = switchName;
    }

    public string SwitchName { get; }

    public override void Apply(TestOptions options, UITestCase testCase)
        => options.App.AppContextSwitches[SwitchName] = GetValue(_isEnabled, testCase, $"[AppContextSwitch(\"{SwitchName}\")]") is bool isEnabled
            ? isEnabled
            : throw new InvalidOperationException($"[AppContextSwitch(\"{SwitchName}\")] needs a bool value.");
}

/// <summary>
/// Sets a configuration value of the app.
/// </summary>
public sealed class AppConfigurationAttribute : TestOptionAttribute
{
    private readonly string? _value;

    /// <summary>Sets the configuration value to a fixed value.</summary>
    public AppConfigurationAttribute(string key, string value)
    {
        Key = key;
        _value = value;
    }

    /// <summary>Sets the configuration value to the test argument that <see cref="TestOptionAttribute.FromParameter"/> names.</summary>
    public AppConfigurationAttribute(string key)
    {
        Key = key;
    }

    /// <summary>The configuration key, for example <c>Section:Key</c>.</summary>
    public string Key { get; }

    public override void Apply(TestOptions options, UITestCase testCase)
        => options.App.Configuration[Key] = Convert.ToString(GetValue(_value, testCase, $"[AppConfiguration(\"{Key}\")]"), CultureInfo.InvariantCulture)!;
}

/// <summary>
/// Sets an option that the page passes to <c>Blazor.start</c>, instead of letting Blazor start with default options.
/// </summary>
/// <remarks>
/// The option's path is relative to the options object of the app's Blazor script, for example
/// <c>ssr.disableDomPreservation</c> or <c>circuit.reconnectionOptions.maxRetries</c> for <c>blazor.web.js</c>. The
/// value can be a <see cref="bool"/>, a number, or a <see cref="string"/>.
/// </remarks>
/// <example>
/// <code>
/// [TestMethod]
/// [DataRow(true)]
/// [DataRow(false)]
/// [BlazorStartOption("ssr.disableDomPreservation", FromParameter = nameof(disableDomPreservation))]
/// public async Task Navigates(bool disableDomPreservation) { ... }
/// </code>
/// </example>
public sealed class BlazorStartOptionAttribute : TestOptionAttribute
{
    private readonly object? _value;

    /// <summary>Sets the option to a fixed <see cref="bool"/> value.</summary>
    public BlazorStartOptionAttribute(string path, bool value) : this(path, (object)value)
    {
    }

    /// <summary>Sets the option to a fixed number.</summary>
    public BlazorStartOptionAttribute(string path, int value) : this(path, (object)value)
    {
    }

    /// <summary>Sets the option to a fixed <see cref="string"/> value.</summary>
    public BlazorStartOptionAttribute(string path, string value) : this(path, (object)value)
    {
    }

    /// <summary>Sets the option to the test argument that <see cref="TestOptionAttribute.FromParameter"/> names.</summary>
    public BlazorStartOptionAttribute(string path)
    {
        Path = path;
    }

    private BlazorStartOptionAttribute(string path, object value)
    {
        Path = path;
        _value = value;
    }

    /// <summary>The option's path in the <c>Blazor.start</c> options, with segments separated by '.'.</summary>
    public string Path { get; }

    public override void Apply(TestOptions options, UITestCase testCase)
        => options.BlazorStart.Values[Path] = GetValue(_value, testCase, $"[BlazorStartOption(\"{Path}\")]") switch
        {
            bool value => JsonValue.Create(value),
            int value => JsonValue.Create(value),
            double value => JsonValue.Create(value),
            string value => JsonValue.Create(value),
            var value => throw new InvalidOperationException(
                $"[BlazorStartOption(\"{Path}\")] can't use a {value.GetType().Name} value. Use a bool, a number, or a string."),
        };
}

/// <summary>
/// Makes the app record the entries of a log category for the test's server log from <paramref name="level"/> on, for
/// example the debug events of <c>Microsoft.AspNetCore.Components.Server</c>. Other categories keep the app's levels.
/// </summary>
/// <example>
/// <code>
/// [ServerLogLevel("Microsoft.AspNetCore.Components.Server", LogLevel.Debug)]
/// public partial class CircuitGracefulTerminationTest : ScenarioTest { ... }
/// </code>
/// </example>
public sealed class ServerLogLevelAttribute(string category, LogLevel level) : TestOptionAttribute
{
    /// <summary>The log category, usually a namespace or the full name of a type, or <c>Default</c> for all categories.</summary>
    public string Category { get; } = category;

    /// <summary>The minimum level of the entries to record.</summary>
    public LogLevel Level { get; } = level;

    public override void Apply(TestOptions options, UITestCase testCase)
        => options.App.ServerLogLevels[Category] = Level;
}

/// <summary>
/// Gives the test an app instance of its own, which starts for the test and stops when it ends. Everything that the app
/// logs belongs to the test, including what it logs outside of the test's requests, such as unobserved task exceptions,
/// which the server log records as errors when the garbage collector finalizes their tasks (see
/// <see cref="ServerStartOptions.Dedicated"/>).
/// </summary>
/// <example>
/// <code>
/// [TestMethod]
/// [DedicatedApp]
/// public async Task LeavesNoUnobservedTaskException() { ... }
/// </code>
/// </example>
public sealed class DedicatedAppAttribute : TestOptionAttribute
{
    public override void Apply(TestOptions options, UITestCase testCase)
        => options.App.Dedicated = true;
}

/// <summary>
/// Names of framework <see cref="AppContext"/> switches that tests set with <see cref="AppContextSwitchAttribute"/>.
/// </summary>
public static class FrameworkSwitches
{
    /// <summary>
    /// When enabled, <see cref="NavigationManager.NavigateTo(string, bool)"/> during static server-side rendering doesn't
    /// throw a <c>NavigationException</c> to stop rendering.
    /// </summary>
    public const string DisableThrowNavigationException =
        "Microsoft.AspNetCore.Components.Endpoints.NavigationManager.DisableThrowNavigationException";
}
