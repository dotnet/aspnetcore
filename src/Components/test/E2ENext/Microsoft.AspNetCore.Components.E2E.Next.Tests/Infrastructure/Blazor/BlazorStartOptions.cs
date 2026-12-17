// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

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

/// <summary>
/// The <c>Blazor.start</c> options that a test declares with attributes (see <see cref="BlazorStartOptionAttribute"/>),
/// which the suite keeps in <see cref="TestOptions.Properties"/> and applies to each browser context of the test (see
/// <see cref="BlazorPageTest{TApp}"/>). A method's option replaces a class's option with the same path.
/// </summary>
public static class BlazorStartTestOptions
{
    private const string OptionPrefix = "Blazor.start:";
    private const string StartManuallyKey = "Blazor.start manually";

    /// <summary>Sets the <c>Blazor.start</c> option at <paramref name="path"/> to <paramref name="value"/>.</summary>
    /// <param name="options">The test's options.</param>
    /// <param name="path">The option's path, with segments separated by '.'.</param>
    /// <param name="value">The value.</param>
    public static void SetBlazorStartOption(this TestOptions options, string path, JsonNode? value)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrEmpty(path);
        options.Properties[OptionPrefix + path] = value;
    }

    /// <summary>Makes the test's pages wait until the test starts Blazor (see <see cref="BlazorStartOptions.StartManually"/>).</summary>
    /// <param name="options">The test's options.</param>
    public static void StartBlazorManually(this TestOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Properties[StartManuallyKey] = true;
    }

    /// <summary>Gets the <c>Blazor.start</c> options that the test declared.</summary>
    /// <param name="options">The test's options.</param>
    /// <returns>The options.</returns>
    public static BlazorStartOptions GetBlazorStartOptions(this TestOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var blazorStart = new BlazorStartOptions();
        foreach (var (key, value) in options.Properties)
        {
            if (key.StartsWith(OptionPrefix, StringComparison.Ordinal))
            {
                blazorStart.Values[key[OptionPrefix.Length..]] = (value as JsonNode)?.DeepClone();
            }
            else if (key == StartManuallyKey)
            {
                blazorStart.StartManually = value is true;
            }
        }

        return blazorStart;
    }
}
