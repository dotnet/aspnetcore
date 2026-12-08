// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;

namespace Microsoft.AspNetCore.Components.Testing.Playwright;

/// <summary>
/// The options that a test's pages pass to <c>Blazor.start</c> (see
/// <see cref="BlazorStartExtensions.ConfigureBlazorStartAsync(Microsoft.Playwright.IBrowserContext, JsonObject?, bool)"/>).
/// Each browser context has its own, so tests with different options share the app.
/// </summary>
public sealed class BlazorStartOptions
{
    /// <summary>
    /// The options, by path in the <c>Blazor.start</c> options object, with segments separated by '.' (for example
    /// <c>ssr.disableDomPreservation</c>).
    /// </summary>
    public IDictionary<string, JsonNode?> Values { get; } = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);

    /// <summary>Gets whether no option is set, so Blazor starts with its defaults.</summary>
    public bool IsEmpty => Values.Count == 0;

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

    /// <inheritdoc/>
    public override string ToString()
        => IsEmpty ? string.Empty : $"Blazor.start({ToJsonObject().ToJsonString()})";

    internal void Override(BlazorStartOptions other)
    {
        foreach (var (path, value) in other.Values)
        {
            Values[path] = value?.DeepClone();
        }
    }

    internal IEnumerable<string> GetKeys() => Values.Keys.Select(path => $"Blazor start option '{path}'");
}
