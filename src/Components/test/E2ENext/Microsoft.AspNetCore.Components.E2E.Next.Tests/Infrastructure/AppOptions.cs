// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// What a test needs from the app on top of the run's <see cref="TestConfiguration"/>: configuration values,
/// AppContext switches, and what the app records for the test's server log.
/// </summary>
/// <remarks>
/// Tests declare options with <see cref="TestOptionAttribute"/> attributes, or compute them in
/// <see cref="ScenarioTest.ConfigureAppAsync(AppOptions)"/>. Each distinct set of options runs in its own app instance,
/// which every test with the same options shares, unless the test asks for an instance of its own (<see cref="Dedicated"/>).
/// A test never changes an app that another test uses, so tests don't depend on the order they run in.
/// </remarks>
public sealed class AppOptions
{
    /// <summary>
    /// Configuration values for the app, by configuration key (for example <c>Section:Key</c>).
    /// </summary>
    public IDictionary<string, string> Configuration { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// <see cref="AppContext"/> switches, which are set in the app process before the app starts.
    /// </summary>
    public IDictionary<string, bool> AppContextSwitches { get; } = new Dictionary<string, bool>(StringComparer.Ordinal);

    /// <summary>
    /// The minimum levels of the entries that the app records for the test's server log, by log category (see
    /// <see cref="ServerStartOptions.ServerLogLevels"/>).
    /// </summary>
    public IDictionary<string, LogLevel> ServerLogLevels { get; } = new Dictionary<string, LogLevel>(StringComparer.Ordinal);

    /// <summary>
    /// Whether the test gets an app instance of its own (see <see cref="ServerStartOptions.Dedicated"/>).
    /// </summary>
    public bool Dedicated { get; set; }

    public bool IsEmpty => Configuration.Count == 0 && AppContextSwitches.Count == 0 && ServerLogLevels.Count == 0 && !Dedicated;

    /// <summary>
    /// Copies the options from <paramref name="other"/>, replacing values with the same key.
    /// </summary>
    public void Override(AppOptions other)
    {
        foreach (var (key, value) in other.Configuration)
        {
            Configuration[key] = value;
        }

        foreach (var (name, isEnabled) in other.AppContextSwitches)
        {
            AppContextSwitches[name] = isEnabled;
        }

        foreach (var (category, level) in other.ServerLogLevels)
        {
            ServerLogLevels[category] = level;
        }

        Dedicated |= other.Dedicated;
    }

    public override string ToString()
        => string.Join(", ", Configuration
            .OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
            .Select(entry => $"{entry.Key}={entry.Value}")
            .Concat(AppContextSwitches
                .OrderBy(entry => entry.Key, StringComparer.Ordinal)
                .Select(entry => $"AppContext switch {entry.Key}={(entry.Value ? "true" : "false")}"))
            .Concat(ServerLogLevels
                .OrderBy(entry => entry.Key, StringComparer.Ordinal)
                .Select(entry => $"server log level {entry.Key}={entry.Value}"))
            .Concat(Dedicated ? ["dedicated app"] : []));
}
