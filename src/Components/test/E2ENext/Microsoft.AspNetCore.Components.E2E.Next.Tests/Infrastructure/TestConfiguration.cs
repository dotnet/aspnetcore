// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

public enum HostingModel
{
    /// <summary>Blazor Web App.</summary>
    WebApp,

    /// <summary>Standalone Blazor WebAssembly app.</summary>
    StandaloneWebAssembly,

    /// <summary>
    /// Blazor Hybrid app, which renders with the WebView renderer into a web view. A browser page stands in for the
    /// native web view.
    /// </summary>
    WebView,
}

public enum TestRenderMode
{
    Static,
    Server,
    WebAssembly,
    Auto,

    /// <summary>The WebView renderer of a Blazor Hybrid app.</summary>
    WebView,
}

public enum InteractivityLocation
{
    /// <summary>The whole app, including the router and layout, is interactive.</summary>
    Global,

    /// <summary>The router and layout render statically and each page is interactive.</summary>
    PerPage,
}

/// <summary>
/// The app configuration that a test run targets. A run targets exactly one configuration, which is read from
/// environment variables (see <see cref="FromEnvironment"/>).
/// </summary>
public sealed class TestConfiguration
{
    public const string HostingModelVariable = "E2E_HOSTING_MODEL";
    public const string RenderModeVariable = "E2E_RENDER_MODE";
    public const string InteractivityVariable = "E2E_INTERACTIVITY";
    public const string PrerenderVariable = "E2E_PRERENDER";
    public const string AutoVisitVariable = "E2E_AUTO_VISIT";

    private TestConfiguration(
        HostingModel hostingModel,
        TestRenderMode renderMode,
        InteractivityLocation interactivity,
        bool prerender,
        AutoRenderModeVisit autoVisit = AutoRenderModeVisit.FirstVisit)
    {
        HostingModel = hostingModel;
        RenderMode = renderMode;
        Interactivity = interactivity;
        Prerender = prerender;
        AutoVisit = autoVisit;
    }

    public HostingModel HostingModel { get; }

    public TestRenderMode RenderMode { get; }

    public InteractivityLocation Interactivity { get; }

    /// <summary>Whether interactive components are prerendered.</summary>
    public bool Prerender { get; }

    /// <summary>
    /// The visit that each test's browser context simulates with the Auto render mode, which decides whether Auto
    /// components use Server or WebAssembly.
    /// </summary>
    public AutoRenderModeVisit AutoVisit { get; }

    public bool IsInteractive => RenderMode is not TestRenderMode.Static;

    /// <summary>
    /// Whether the server renders the page's HTML before any interactivity starts, with static server-side
    /// rendering or with prerendering.
    /// </summary>
    public bool RendersOnServer => HostingModel is HostingModel.WebApp && (RenderMode is TestRenderMode.Static || Prerender);

    /// <summary>
    /// Gets the <c>RendererInfo.Name</c> of the renderer that renders the scenario page once the app has started.
    /// </summary>
    public string PageRendererName => RenderMode switch
    {
        TestRenderMode.Static => "Static",
        TestRenderMode.Server => "Server",
        TestRenderMode.WebAssembly => "WebAssembly",
        TestRenderMode.Auto => AutoVisit is AutoRenderModeVisit.ReturningVisit ? "WebAssembly" : "Server",
        TestRenderMode.WebView => "WebView",
        _ => throw new InvalidOperationException($"Unsupported render mode '{RenderMode}'."),
    };

    /// <summary>
    /// Gets the <c>RendererInfo.Name</c> of the renderer that renders the layout once the app has started.
    /// </summary>
    public string LayoutRendererName => Interactivity is InteractivityLocation.PerPage ? "Static" : PageRendererName;

    /// <summary>
    /// Whether navigating between pages goes through the server with enhanced navigation, because the router renders
    /// statically. Otherwise, an interactive router navigates.
    /// </summary>
    public bool UsesEnhancedNavigation =>
        HostingModel is HostingModel.WebApp &&
        (RenderMode is TestRenderMode.Static || Interactivity is InteractivityLocation.PerPage);

    /// <summary>
    /// Whether this is the configuration that runs tests which choose their own render modes, such as tests of
    /// the Auto render mode's choice between Server and WebAssembly. Those tests need an app with both Server and
    /// WebAssembly, and the other options don't affect them, so they run only in the Auto configuration with
    /// default options.
    /// </summary>
    public bool RunsMixedRenderModeTests =>
        HostingModel is HostingModel.WebApp &&
        RenderMode is TestRenderMode.Auto &&
        Interactivity is InteractivityLocation.Global &&
        Prerender &&
        AutoVisit is AutoRenderModeVisit.FirstVisit;

    /// <summary>
    /// Reads the configuration from the environment variables. Unset variables use their defaults. Setting a variable
    /// that doesn't apply to the rest of the configuration is an error, so that differently configured runs don't
    /// silently test the same configuration.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><c>E2E_HOSTING_MODEL</c>: <c>WebApp</c> (default), <c>StandaloneWebAssembly</c>, or <c>WebView</c>.</item>
    /// <item><c>E2E_RENDER_MODE</c>: <c>Static</c>, <c>Server</c> (default), <c>WebAssembly</c>, or <c>Auto</c>. A standalone app always uses <c>WebAssembly</c>, and a WebView app always uses <c>WebView</c>.</item>
    /// <item><c>E2E_INTERACTIVITY</c>: <c>Global</c> (default) or <c>PerPage</c>. Only applies to interactive Blazor Web Apps.</item>
    /// <item><c>E2E_PRERENDER</c>: <c>true</c> (default) or <c>false</c>. Only applies to interactive Blazor Web Apps.</item>
    /// <item><c>E2E_AUTO_VISIT</c>: <c>FirstVisit</c> (default) or <c>ReturningVisit</c>. Only applies to the Auto render mode.</item>
    /// </list>
    /// </remarks>
    public static TestConfiguration FromEnvironment()
    {
        var hostingModel = ReadEnum<HostingModel>(HostingModelVariable) ?? HostingModel.WebApp;
        var renderMode = ReadEnum<TestRenderMode>(RenderModeVariable);
        var interactivity = ReadEnum<InteractivityLocation>(InteractivityVariable);
        var prerender = ReadBoolean(PrerenderVariable);
        var autoVisit = ReadEnum<AutoRenderModeVisit>(AutoVisitVariable);

        if (renderMode is not TestRenderMode.Auto)
        {
            ThrowIfSet(AutoVisitVariable, autoVisit, "Only the Auto render mode depends on earlier visits.");
        }
        else if (autoVisit is AutoRenderModeVisit.ReturningVisitAfterAppUpdate)
        {
            // Auto components switch from Server to WebAssembly while the page is open, so a test couldn't know
            // which renderer to expect.
            throw NotApplicable(AutoVisitVariable, "A run can only use FirstVisit or ReturningVisit.");
        }

        if (hostingModel is HostingModel.StandaloneWebAssembly)
        {
            if (renderMode is not (null or TestRenderMode.WebAssembly))
            {
                throw NotApplicable(RenderModeVariable, "A standalone app always renders with WebAssembly.");
            }

            ThrowIfSet(InteractivityVariable, interactivity, "A standalone app is always interactive as a whole.");
            ThrowIfSet(PrerenderVariable, prerender, "A standalone app isn't prerendered.");
            return new(hostingModel, TestRenderMode.WebAssembly, InteractivityLocation.Global, prerender: false);
        }

        if (hostingModel is HostingModel.WebView)
        {
            if (renderMode is not (null or TestRenderMode.WebView))
            {
                throw NotApplicable(RenderModeVariable, "A WebView app always renders with the WebView renderer.");
            }

            ThrowIfSet(InteractivityVariable, interactivity, "A WebView app is always interactive as a whole.");
            ThrowIfSet(PrerenderVariable, prerender, "A WebView app isn't prerendered.");
            return new(hostingModel, TestRenderMode.WebView, InteractivityLocation.Global, prerender: false);
        }

        if (renderMode is TestRenderMode.WebView)
        {
            throw NotApplicable(RenderModeVariable, $"The WebView renderer requires {HostingModelVariable}=WebView.");
        }

        if (renderMode is TestRenderMode.Static)
        {
            ThrowIfSet(InteractivityVariable, interactivity, "A static app has no interactivity.");
            ThrowIfSet(PrerenderVariable, prerender, "A static app has no interactive components to prerender.");
            return new(hostingModel, TestRenderMode.Static, InteractivityLocation.Global, prerender: false);
        }

        return new(
            hostingModel,
            renderMode ?? TestRenderMode.Server,
            interactivity ?? InteractivityLocation.Global,
            prerender ?? true,
            autoVisit ?? AutoRenderModeVisit.FirstVisit);
    }

    public override string ToString() => (HostingModel, RenderMode) switch
    {
        (HostingModel.StandaloneWebAssembly, _) => "StandaloneWebAssembly",
        (HostingModel.WebView, _) => "WebView",
        (_, TestRenderMode.Static) => "WebApp, Static",
        (_, TestRenderMode.Auto) => $"WebApp, Auto, {AutoVisit}, {Interactivity}, prerendering {(Prerender ? "on" : "off")}",
        _ => $"WebApp, {RenderMode}, {Interactivity}, prerendering {(Prerender ? "on" : "off")}",
    };

    private static TEnum? ReadEnum<TEnum>(string variable) where TEnum : struct, Enum
    {
        var value = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        var names = Enum.GetNames<TEnum>();
        var name = names.FirstOrDefault(name => string.Equals(name, value, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(
                $"Unsupported {variable} value '{value}'. Supported values are {string.Join(", ", names)}.");

        return Enum.Parse<TEnum>(name);
    }

    private static bool? ReadBoolean(string variable)
    {
        var value = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        return bool.TryParse(value, out var result)
            ? result
            : throw new InvalidOperationException($"Unsupported {variable} value '{value}'. Supported values are true and false.");
    }

    private static void ThrowIfSet<T>(string variable, T? value, string reason) where T : struct
    {
        if (value is not null)
        {
            throw NotApplicable(variable, reason);
        }
    }

    private static InvalidOperationException NotApplicable(string variable, string reason)
        => new($"{variable} doesn't apply to this configuration. {reason}");
}
