// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Sets an option that the test's pages pass to <c>Blazor.start</c>, instead of letting Blazor start with default
/// options (see <see cref="BlazorStartOptions"/>).
/// </summary>
/// <remarks>
/// The option's path is relative to the options object of the app's Blazor script, for example
/// <c>ssr.disableDomPreservation</c> or <c>circuit.reconnectionOptions.maxRetries</c> for <c>blazor.web.js</c>. The
/// value can be a <see cref="bool"/>, a number, or a <see cref="string"/>. The option configures the browser context, so
/// it also applies to tests of an app that the test infrastructure doesn't start.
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
    /// <param name="path">The option's path, with segments separated by '.'.</param>
    /// <param name="value">The value.</param>
    public BlazorStartOptionAttribute(string path, bool value) : this(path, (object)value)
    {
    }

    /// <summary>Sets the option to a fixed number.</summary>
    /// <param name="path">The option's path, with segments separated by '.'.</param>
    /// <param name="value">The value.</param>
    public BlazorStartOptionAttribute(string path, int value) : this(path, (object)value)
    {
    }

    /// <summary>Sets the option to a fixed <see cref="string"/> value.</summary>
    /// <param name="path">The option's path, with segments separated by '.'.</param>
    /// <param name="value">The value.</param>
    public BlazorStartOptionAttribute(string path, string value) : this(path, (object)value)
    {
    }

    /// <summary>Sets the option to the test argument that <see cref="TestOptionAttribute.FromParameter"/> names.</summary>
    /// <param name="path">The option's path, with segments separated by '.'.</param>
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

    /// <inheritdoc/>
    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.SetBlazorStartOption(Path, GetValue(_value, testCase, $"[BlazorStartOption(\"{Path}\")]") switch
        {
            bool value => JsonValue.Create(value),
            int value => JsonValue.Create(value),
            double value => JsonValue.Create(value),
            string value => JsonValue.Create(value),
            var value => throw new InvalidOperationException(
                $"[BlazorStartOption(\"{Path}\")] can't use a {value.GetType().Name} value. Use a bool, a number, or a string."),
        });
    }
}
