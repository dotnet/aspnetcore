// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json.Nodes;
using BlazorE2E.Scenarios.Globalization;
using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Runs the test's scenarios in a culture: the app's .NET code uses it on the server, in WebAssembly, and in the web
/// view. Each culture runs in its own app instance. The UI culture is the same unless the test sets
/// <see cref="UICulture"/> or <see cref="UICultureFromParameter"/>.
/// </summary>
/// <remarks>
/// The hosts set the culture of their process from the app's configuration. WebAssembly runs in the browser, so the
/// option also passes the culture to <c>Blazor.start</c>, where its place depends on the run's hosting model, and the UI
/// culture as an option of the scenarios' JavaScript initializer.
/// </remarks>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class ScenarioCultureAttribute : TestOptionAttribute
{
    private readonly string? _culture;

    /// <summary>Runs the scenarios in <paramref name="culture"/>.</summary>
    /// <param name="culture">The culture name, such as <c>fr-FR</c>.</param>
    public ScenarioCultureAttribute(string culture)
    {
        _culture = culture;
    }

    /// <summary>Runs the scenarios in the culture that the test argument that <see cref="TestOptionAttribute.FromParameter"/> names.</summary>
    public ScenarioCultureAttribute()
    {
    }

    /// <summary>The UI culture, if it isn't the culture.</summary>
    public string? UICulture { get; set; }

    /// <summary>The name of the test method parameter whose argument is the UI culture, if it isn't the culture.</summary>
    public string? UICultureFromParameter { get; set; }

    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(testCase);

        var culture = (string)GetValue(_culture, testCase, "[ScenarioCulture]");
        options.App.Configuration[GlobalizationBindCases.CultureConfigurationKey] = culture;
        switch (TestRoot.Configuration.HostingModel)
        {
            case HostingModel.WebApp:
                options.SetBlazorStartOption("webAssembly.applicationCulture", JsonValue.Create(culture));
                break;
            case HostingModel.StandaloneWebAssembly:
                options.SetBlazorStartOption("applicationCulture", JsonValue.Create(culture));
                break;
        }

        var uiCulture = (UICulture, UICultureFromParameter) switch
        {
            (null, null) => null,
            ({ } fixedUICulture, null) => fixedUICulture,
            (null, { } parameterName) => testCase.GetArgument<string>(parameterName),
            _ => throw new InvalidOperationException(
                $"[ScenarioCulture] needs either {nameof(UICulture)} or {nameof(UICultureFromParameter)}, but not both."),
        };
        if (uiCulture is not null)
        {
            options.App.Configuration[ScenarioUICulture.ConfigurationKey] = uiCulture;
            if (TestRoot.Configuration.HostingModel is HostingModel.WebApp or HostingModel.StandaloneWebAssembly)
            {
                options.SetBlazorStartOption("scenarios.uiCulture", JsonValue.Create(uiCulture));
            }
        }
    }
}
