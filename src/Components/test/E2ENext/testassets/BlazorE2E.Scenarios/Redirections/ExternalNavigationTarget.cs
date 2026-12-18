// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace BlazorE2E.Scenarios.Redirections;

/// <summary>
/// The URL on another origin that the redirection scenarios redirect to when they redirect externally. The host app
/// reads it from the <see cref="ConfigurationKey"/> configuration value.
/// </summary>
public sealed class ExternalNavigationTarget
{
    public const string ConfigurationKey = "Redirections:ExternalNavigationTargetUri";

    private readonly Uri? _uri;

    public ExternalNavigationTarget(Uri? uri)
    {
        _uri = uri;
    }

    public Uri Uri => _uri ?? throw new InvalidOperationException(
        $"The app needs the '{ConfigurationKey}' configuration value for external redirections.");

    public string UriWithQuery => $"{Uri.AbsoluteUri}?foo={Uri.EscapeDataString("🙂")}";
}
