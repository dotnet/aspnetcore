// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// An entry that the app logged, as the test reads it from a <see cref="ServerLog"/>.
/// </summary>
public sealed class ServerLogEntry
{
    internal ServerLogEntry(
        long sequence,
        DateTimeOffset timestamp,
        LogLevel level,
        string category,
        EventId eventId,
        string message,
        string? exception,
        bool isFromTest,
        IReadOnlyDictionary<string, string?> properties)
    {
        Sequence = sequence;
        Timestamp = timestamp;
        Level = level;
        Category = category;
        EventId = eventId;
        Message = message;
        Exception = exception;
        IsFromTest = isFromTest;
        Properties = properties;
    }

    /// <summary>Gets the entry's level.</summary>
    public LogLevel Level { get; }

    /// <summary>Gets the entry's category, usually the full name of the type that logged it.</summary>
    public string Category { get; }

    /// <summary>
    /// Gets the entry's event. Framework events have names, such as <c>CircuitTerminatedGracefully</c>.
    /// </summary>
    public EventId EventId { get; }

    /// <summary>Gets the formatted message.</summary>
    public string Message { get; }

    /// <summary>Gets the exception that the entry logged, as text, if any.</summary>
    public string? Exception { get; }

    /// <summary>
    /// Gets whether the app logged the entry while it handled the test's requests, including the requests that carry the
    /// test's circuits. Other entries come from the app's background work or from requests that the test's browser
    /// contexts didn't send. In an app instance that is dedicated to the test (<see cref="AppStartOptions.Dedicated"/>),
    /// every entry is from the test.
    /// </summary>
    public bool IsFromTest { get; }

    /// <summary>
    /// Gets the values of the entry's message template, such as <c>CircuitId</c>, as text.
    /// </summary>
    public IReadOnlyDictionary<string, string?> Properties { get; }

    internal long Sequence { get; }

    // When the app logged the entry, in UTC.
    internal DateTimeOffset Timestamp { get; }

    internal bool Contains(string text)
        => Message.Contains(text, StringComparison.Ordinal) || (Exception?.Contains(text, StringComparison.Ordinal) ?? false);

    internal bool Matches(Regex text)
        => text.IsMatch(Message) || (Exception is { } exception && text.IsMatch(exception));

    /// <inheritdoc/>
    public override string ToString()
    {
        var eventName = string.IsNullOrEmpty(EventId.Name) ? EventId.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) : EventId.Name;
        var text = $"[{Level}] {Category}[{eventName}] {Message}";
        return Exception is null ? text : $"{text}{Environment.NewLine}{Exception}";
    }
}
