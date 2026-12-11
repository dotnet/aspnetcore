// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Text.Json.Nodes;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// How a test's pages start Blazor: the options that they pass to <c>Blazor.start</c>, and whether the test starts Blazor
/// itself (see <see cref="BlazorStartExtensions.ConfigureBlazorStartAsync(Microsoft.Playwright.IBrowserContext, BlazorStartOptions)"/>).
/// Each browser context has its own, so tests with different options share the app.
/// </summary>
public sealed class BlazorStartOptions
{
    /// <summary>
    /// The options, by path in the <c>Blazor.start</c> options object, with segments separated by '.' (for example
    /// <c>ssr.disableDomPreservation</c>).
    /// </summary>
    public IDictionary<string, JsonNode?> Values { get; } = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);

    /// <summary>
    /// Gets or sets whether Blazor stays stopped until the test starts it with
    /// <see cref="BlazorStartExtensions.StartBlazorAsync(Microsoft.Playwright.IPage)"/>, or <see langword="null"/> to
    /// keep the default, which starts Blazor when its script loads.
    /// </summary>
    public bool? StartManually { get; set; }

    // Whether no option is set, so Blazor starts as the app starts it.
    internal bool IsEmpty => Values.Count == 0 && StartManually is null;

    // Builds the options object for Blazor.start.
    internal JsonObject ToJsonObject()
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
        => IsEmpty
            ? string.Empty
            : StartManually is true
                ? $"Blazor.start({ToJsonObject().ToJsonString()}) by the test"
                : $"Blazor.start({ToJsonObject().ToJsonString()})";

    internal void Override(BlazorStartOptions other)
    {
        foreach (var (path, value) in other.Values)
        {
            Values[path] = value?.DeepClone();
        }

        if (other.StartManually is { } startManually)
        {
            StartManually = startManually;
        }
    }

    internal IEnumerable<string> GetKeys()
        => Values.Keys.Select(path => $"Blazor start option '{path}'")
            .Concat(StartManually is not null ? ["manual Blazor start"] : []);
}
