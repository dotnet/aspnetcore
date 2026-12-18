// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace BlazorE2E.WebApp;

public enum AppRenderModeKind
{
    Static,
    Server,
    WebAssembly,
    Auto,
}

public enum AppInteractivity
{
    /// <summary>The whole app, including the router and layout, is interactive.</summary>
    Global,

    /// <summary>The router and layout render statically and each page is interactive.</summary>
    PerPage,
}

/// <summary>
/// How the app renders, read from the <c>E2EApp:RenderMode</c>, <c>E2EApp:Interactivity</c>, and
/// <c>E2EApp:Prerender</c> configuration values.
/// </summary>
public sealed class AppRenderMode
{
    public const string RenderModeKey = "E2EApp:RenderMode";
    public const string InteractivityKey = "E2EApp:Interactivity";
    public const string PrerenderKey = "E2EApp:Prerender";

    private AppRenderMode(AppRenderModeKind kind, AppInteractivity interactivity, bool prerender)
    {
        Kind = kind;

        IComponentRenderMode? renderMode = kind switch
        {
            AppRenderModeKind.Static => null,
            AppRenderModeKind.Server => new InteractiveServerRenderMode(prerender),
            AppRenderModeKind.WebAssembly => new InteractiveWebAssemblyRenderMode(prerender),
            AppRenderModeKind.Auto => new InteractiveAutoRenderMode(prerender),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        GlobalRenderMode = interactivity is AppInteractivity.Global ? renderMode : null;
        PageRenderMode = interactivity is AppInteractivity.PerPage ? renderMode : null;
    }

    public AppRenderModeKind Kind { get; }

    public bool UsesServer => Kind is AppRenderModeKind.Server or AppRenderModeKind.Auto;

    public bool UsesWebAssembly => Kind is AppRenderModeKind.WebAssembly or AppRenderModeKind.Auto;

    /// <summary>
    /// The render mode of the app's root components with global interactivity, otherwise <see langword="null"/>.
    /// </summary>
    public IComponentRenderMode? GlobalRenderMode { get; }

    /// <summary>
    /// The render mode of each page with per-page interactivity, otherwise <see langword="null"/>.
    /// </summary>
    public IComponentRenderMode? PageRenderMode { get; }

    public static AppRenderMode FromConfiguration(IConfiguration configuration) => new(
        ParseEnum(configuration, RenderModeKey, AppRenderModeKind.Server),
        ParseEnum(configuration, InteractivityKey, AppInteractivity.Global),
        configuration.GetValue(PrerenderKey, defaultValue: true));

    private static TEnum ParseEnum<TEnum>(IConfiguration configuration, string key, TEnum defaultValue)
        where TEnum : struct, Enum
    {
        var value = configuration[key];
        if (string.IsNullOrEmpty(value))
        {
            return defaultValue;
        }

        var names = Enum.GetNames<TEnum>();
        var name = names.FirstOrDefault(name => string.Equals(name, value, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(
                $"Unsupported {key} value '{value}'. Supported values are {string.Join(", ", names)}.");

        return Enum.Parse<TEnum>(name);
    }
}
