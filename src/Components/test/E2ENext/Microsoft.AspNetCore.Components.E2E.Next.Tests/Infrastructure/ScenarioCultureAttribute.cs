// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json.Nodes;
using BlazorE2E.Scenarios.Globalization;
using Microsoft.AspNetCore.Components.Testing.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Runs the test's scenarios in a culture: the app's .NET code uses it on the server, in WebAssembly, and in the web
/// view. Each culture runs in its own app instance.
/// </summary>
/// <remarks>
/// The hosts set the culture of their process from the app's configuration. WebAssembly runs in the browser, so the
/// option also passes the culture to <c>Blazor.start</c>, where its place depends on the run's hosting model.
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

    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);

        var culture = (string)GetValue(_culture, testCase, "[ScenarioCulture]");
        options.App.Configuration[GlobalizationBindCases.CultureConfigurationKey] = culture;
        switch (TestRoot.Configuration.HostingModel)
        {
            case HostingModel.WebApp:
                options.BlazorStart.Values["webAssembly.applicationCulture"] = JsonValue.Create(culture);
                break;
            case HostingModel.StandaloneWebAssembly:
                options.BlazorStart.Values["applicationCulture"] = JsonValue.Create(culture);
                break;
        }
    }
}
