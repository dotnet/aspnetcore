// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace BlazorE2E.NotFoundApp;

/// <summary>
/// How the app handles "not found", from the <c>NotFound</c> configuration section, which tests set with
/// <c>[AppConfiguration("NotFound:...")]</c>.
/// </summary>
public sealed class NotFoundSettings
{
    /// <summary>The app re-executes 404 responses (<c>UseStatusCodePagesWithReExecute</c>).</summary>
    public bool ReExecution { get; init; }

    /// <summary>The page that the app re-executes to streams its content.</summary>
    public bool ReExecutionStreams { get; init; }

    /// <summary>Blazor's router renders <c>CustomNotFoundPage</c> as its <c>NotFoundPage</c>.</summary>
    public bool CustomPage { get; init; }

    /// <summary>The app uses a router of its own, which has no <c>NotFoundPage</c>.</summary>
    public bool CustomRouter { get; init; }

    /// <summary>The app handles <c>NavigationManager.OnNotFound</c> and sets the path of <c>CustomNotFoundPage</c>.</summary>
    public bool AppSetsPath { get; init; }

    /// <summary>Blazor's router has an <c>OnNavigateAsync</c> handler that completes asynchronously.</summary>
    public bool OnNavigateAsync { get; init; }

    /// <summary>
    /// Blazor's router renders through <c>AuthorizeRouteView</c>, with <c>AuthorizedNotFoundPage</c>, which needs a role
    /// that anonymous users don't have, as its <c>NotFoundPage</c> and as the path that the app sets.
    /// </summary>
    public bool AuthorizedPage { get; init; }

    public static NotFoundSettings From(IConfiguration configuration)
    {
        var section = configuration.GetSection("NotFound");
        return new()
        {
            ReExecution = section.GetValue<bool>(nameof(ReExecution)),
            ReExecutionStreams = section.GetValue<bool>(nameof(ReExecutionStreams)),
            CustomPage = section.GetValue<bool>(nameof(CustomPage)),
            CustomRouter = section.GetValue<bool>(nameof(CustomRouter)),
            AppSetsPath = section.GetValue<bool>(nameof(AppSetsPath)),
            OnNavigateAsync = section.GetValue<bool>(nameof(OnNavigateAsync)),
            AuthorizedPage = section.GetValue<bool>(nameof(AuthorizedPage)),
        };
    }
}