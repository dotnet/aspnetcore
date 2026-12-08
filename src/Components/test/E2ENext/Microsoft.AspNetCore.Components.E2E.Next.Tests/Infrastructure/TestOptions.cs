// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Text.Json.Nodes;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Everything a test declares that it needs on top of the run's <see cref="TestConfiguration"/>, with
/// <see cref="TestOptionAttribute"/> attributes.
/// </summary>
public sealed class TestOptions
{
    /// <summary>What the test needs from the app process.</summary>
    public AppOptions App { get; } = new();

    /// <summary>How the test's pages start Blazor.</summary>
    public BlazorStartOptions BlazorStart { get; } = new();

    /// <summary>
    /// Copies the options from <paramref name="other"/>, replacing values with the same key.
    /// </summary>
    public void Override(TestOptions other)
    {
        App.Override(other.App);
        BlazorStart.Override(other.BlazorStart);
    }

    /// <summary>
    /// Identifies each option that is set, to detect options that are set twice.
    /// </summary>
    public IEnumerable<string> GetKeys()
        => App.Configuration.Keys.Select(key => $"app configuration value '{key}'")
            .Concat(App.AppContextSwitches.Keys.Select(name => $"AppContext switch '{name}'"))
            .Concat(App.ServerLogLevels.Keys.Select(category => $"server log level of '{category}'"))
            .Concat(App.Dedicated ? ["dedicated app"] : [])
            .Concat(BlazorStart.Values.Keys.Select(path => $"Blazor start option '{path}'"));

    public override string ToString()
        => string.Join(", ", new[] { App.ToString(), BlazorStart.ToString() }.Where(text => text.Length > 0));
}

/// <summary>
/// The options that the test's pages pass to <c>Blazor.start</c>. Each browser context has its own, so tests with
/// different options share the app.
/// </summary>
public sealed class BlazorStartOptions
{
    /// <summary>
    /// The options, by path in the <c>Blazor.start</c> options object (for example <c>ssr.disableDomPreservation</c>).
    /// </summary>
    public IDictionary<string, JsonNode?> Values { get; } = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);

    public bool IsEmpty => Values.Count == 0;

    public void Override(BlazorStartOptions other)
    {
        foreach (var (path, value) in other.Values)
        {
            Values[path] = value?.DeepClone();
        }
    }

    /// <summary>
    /// Builds the options object for <c>Blazor.start</c>.
    /// </summary>
    public JsonObject ToJsonObject()
    {
        var root = new JsonObject();
        foreach (var (path, value) in Values.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            var segments = path.Split('.');
            var parent = root;
            foreach (var segment in segments[..^1])
            {
                parent = parent[segment] switch
                {
                    JsonObject child => child,
                    null => (JsonObject)(parent[segment] = new JsonObject()),
                    _ => throw new InvalidOperationException($"Blazor start option '{path}' is inside another option that has a value."),
                };
            }

            if (parent[segments[^1]] is JsonObject)
            {
                throw new InvalidOperationException($"Blazor start option '{path}' has options inside it.");
            }

            parent[segments[^1]] = value?.DeepClone();
        }

        return root;
    }

    public override string ToString()
        => IsEmpty ? string.Empty : $"Blazor.start({ToJsonObject().ToJsonString()})";
}
