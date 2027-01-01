// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// A message that a page or worker logged to the console, or an uncaught exception.
/// </summary>
public sealed class BrowserConsoleMessage
{
    internal const string UncaughtType = "uncaught";

    internal BrowserConsoleMessage(BrowserConsoleLevel level, string type, string text, string? location, IPage? page)
    {
        Level = level;
        Type = type;
        Text = text;
        Location = location;
        Page = page;
        ReceivedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>Gets the message's level, as the browser's developer tools show it.</summary>
    public BrowserConsoleLevel Level { get; }

    /// <summary>
    /// Gets the console method that logged the message, such as <c>log</c>, <c>error</c>, or <c>warning</c> (see
    /// <see cref="IConsoleMessage.Type"/>), or <c>uncaught</c> for an uncaught exception or unhandled promise rejection.
    /// </summary>
    public string Type { get; }

    /// <summary>Gets the message's text. For an uncaught exception, the exception's message and stack.</summary>
    public string Text { get; }

    /// <summary>Gets the URL, line, and column of the code that logged the message, if known.</summary>
    public string? Location { get; }

    /// <summary>Gets the page that logged the message, or that runs the worker that logged it, if any.</summary>
    public IPage? Page { get; }

    /// <summary>Gets whether the message is an uncaught exception or an unhandled promise rejection.</summary>
    public bool IsUncaughtException => Type == UncaughtType;

    internal DateTimeOffset ReceivedAt { get; }

    /// <inheritdoc/>
    public override string ToString() => Location is null ? $"[{Type}] {Text}" : $"[{Type}] {Text} ({Location})";

    internal static BrowserConsoleLevel GetLevel(string type) => type switch
    {
        "error" or "assert" => BrowserConsoleLevel.Error,
        "warning" => BrowserConsoleLevel.Warning,
        "debug" => BrowserConsoleLevel.Verbose,
        _ => BrowserConsoleLevel.Info,
    };
}
