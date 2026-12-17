// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Base class for tests of the scenarios in BlazorE2E.Scenarios. Each test gets its own traced browser context and
/// page against the app that hosts the scenarios in the run's <see cref="TestConfiguration"/>. With the Auto render
/// mode, the browser context simulates the run's <see cref="TestConfiguration.AutoVisit"/>.
/// </summary>
/// <remarks>
/// The type argument names the default host: the run's <see cref="TestConfiguration.HostingModel"/> chooses the app
/// (see <see cref="StartAppAsync(AppStartOptions)"/>). Tests declare what they need on top of the run's configuration
/// with the library's <see cref="TestOptionAttribute"/> attributes, or compute it in
/// <see cref="ContextTest{TApp}.ConfigureAppAsync(TestOptions)"/>.
/// </remarks>
public abstract partial class ScenarioTest : BlazorPageTest<BlazorE2E.WebApp.AppRenderMode>
{
    // The run's configuration of the Blazor Web App. Tests can't set these keys themselves.
    private const string RunConfigurationPrefix = "E2EApp:";

    /// <summary>
    /// Navigates to a scenario and waits until the page is ready for interaction (see
    /// <see cref="BlazorReadinessExtensions.WaitForBlazorReadyAsync(IPage, TimeSpan?)"/>), and until an interactive router
    /// handles navigations.
    /// </summary>
    /// <param name="relativeUrl">The scenario URL, relative to the app's base URL.</param>
    /// <param name="assertServerRenderedOutput">
    /// Assertions about the HTML that the server renders before any interactivity starts. They run only when the run's
    /// configuration renders on the server, while the page still shows that HTML.
    /// </param>
    protected async Task NavigateToScenarioAsync(string relativeUrl, Func<Task>? assertServerRenderedOutput = null)
    {
        if (assertServerRenderedOutput is not null && TestRoot.Configuration.RendersOnServer)
        {
            await using var blazorScript = await GoToWithBlazorScriptHeldAsync(relativeUrl);
            await assertServerRenderedOutput();
        }
        else
        {
            await Page.GotoAsync(relativeUrl);
        }

        await Page.WaitForBlazorReadyAsync();

        // An interactive router handles navigations after its first render, so possibly after the page is ready. With global
        // interactivity, the router is interactive unless the page is excluded from interactive routing, which renders it
        // statically.
        if (TestRoot.Configuration.IsInteractive &&
            TestRoot.Configuration.Interactivity is InteractivityLocation.Global &&
            await Page.Locator("#e2e-renderer[data-interactive='false']").CountAsync() == 0)
        {
            await Page.WaitForInteractiveRouterAsync();
        }
    }

    /// <summary>
    /// Waits until the <c>RenderModeCounter</c> with the ID suffix <paramref name="idSuffix"/> renders interactively:
    /// Blazor handles the clicks of its button, and the counter shows that it's interactive.
    /// </summary>
    protected async Task WaitForInteractiveCounterAsync(string idSuffix)
    {
        await Page.Locator($"#increment-{idSuffix}").WaitForInteractiveAsync();
        await Expect(Page.Locator($"#is-interactive-{idSuffix}")).ToHaveTextAsync("True");
    }

    /// <inheritdoc cref="WaitForInteractiveCounterAsync(string)"/>
    protected Task WaitForInteractiveCounterAsync(int idSuffix)
        => WaitForInteractiveCounterAsync(idSuffix.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// Navigates to a scenario while holding back the Blazor script, so that the page shows only the HTML that the
    /// server returned until the returned lock is released.
    /// </summary>
    protected async Task<ResourceLock> GoToWithBlazorScriptHeldAsync(string relativeUrl)
    {
        var blazorScript = await ResourceLock.CreateAsync(Page, BlazorScriptPattern());
        await Page.GotoAsync(relativeUrl, new() { WaitUntil = WaitUntilState.Commit });
        await blazorScript.WaitForRequestAsync();

        // The browser can request the script before it parses the HTML in front of it, so wait until the parser
        // reaches the script element. Everything the server rendered for the page comes before it.
        await Expect(Page.Locator("script[src*='_framework/blazor.']")).ToHaveCountAsync(1);
        return blazorScript;
    }

    /// <summary>
    /// Starts the app for the run's <see cref="TestConfiguration"/> with <paramref name="options"/>, or returns the
    /// instance that already runs with them. Call it with new options to start another instance, for example as another
    /// origin.
    /// </summary>
    protected override Task<AppInstance> StartAppAsync(AppStartOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Configuration.Keys.FirstOrDefault(key => key.StartsWith(RunConfigurationPrefix, StringComparison.OrdinalIgnoreCase)) is { } reservedKey)
        {
            throw new InvalidOperationException(
                $"App option '{reservedKey}' is reserved for the run's {nameof(TestConfiguration)}. Use a different configuration section.");
        }

        if (options.ToString() is { Length: > 0 } description)
        {
            Console.WriteLine($"App options: {description}");
        }

        var configuration = TestRoot.Configuration;
        switch (configuration.HostingModel)
        {
            case HostingModel.WebApp:
                options.Configuration[BlazorE2E.WebApp.AppRenderMode.RenderModeKey] = configuration.RenderMode.ToString();
                options.Configuration[BlazorE2E.WebApp.AppRenderMode.InteractivityKey] = configuration.Interactivity.ToString();
                options.Configuration[BlazorE2E.WebApp.AppRenderMode.PrerenderKey] = configuration.Prerender ? "true" : "false";
                return StartAppAsync<BlazorE2E.WebApp.AppRenderMode>(options, cancellationToken);
            case HostingModel.StandaloneWebAssembly:
                return StartAppAsync<BlazorE2E.StandaloneHost.Program>(options, cancellationToken);
            case HostingModel.WebView:
                return StartAppAsync<BlazorE2E.WebViewHost.Program>(options, cancellationToken);
            default:
                throw new InvalidOperationException($"Unsupported hosting model '{configuration.HostingModel}'.");
        }
    }

    /// <summary>
    /// Simulates the run's <see cref="TestConfiguration.AutoVisit"/> in each browser context of the test, before any page
    /// loads.
    /// </summary>
    protected override async Task OnContextCreatedAsync(IBrowserContext context)
    {
        await base.OnContextCreatedAsync(context);
        if (TestRoot.Configuration.RenderMode is TestRenderMode.Auto)
        {
            await context.PrepareAutoRenderModeVisitAsync(App, TestRoot.Configuration.AutoVisit);
        }
    }

    /// <summary>
    /// Adds the run's configuration of the test matrix to the manifest of a failed test, with the command that runs the
    /// test again in it.
    /// </summary>
    /// <param name="completion">The test's outcome, and its artifacts if it failed.</param>
    /// <returns>A task that completes when the features are done with the test.</returns>
    protected override async Task OnTestCompletedAsync(TestCompletion completion)
    {
        await base.OnTestCompletedAsync(completion);
        var details = completion.Details;
        var configuration = TestRoot.Configuration;
        details["configuration"] = configuration.ToString();
        foreach (var variable in (string[])[
            TestConfiguration.HostingModelVariable,
            TestConfiguration.RenderModeVariable,
            TestConfiguration.InteractivityVariable,
            TestConfiguration.PrerenderVariable,
            TestConfiguration.AutoVisitVariable])
        {
            if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value)
            {
                details[variable] = value;
            }
        }

        var filter = $"FullyQualifiedName={GetType().FullName}.{TestCase.Method.Name}";
        if (FindMatrixConfiguration(configuration) is { } name)
        {
            var buildConfiguration = typeof(ScenarioTest).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration is "Release"
                ? " -Configuration Release"
                : string.Empty;
            details["matrixConfiguration"] = name;
            details["rerun"] = $"pwsh src/Components/test/E2ENext/eng/run-matrix.ps1 -Name {name}{buildConfiguration} -Filter \"{filter}\"";
        }
        else
        {
            details["rerun"] = $"dotnet exec <test output>/Microsoft.AspNetCore.Components.E2E.Next.Tests.dll --filter \"{filter}\", with the E2E_* variables above";
        }
    }

    // The configuration of the test matrix (see TestMatrix.cs) that the run's environment variables select, if any.
    private static string? FindMatrixConfiguration(TestConfiguration configuration)
        => typeof(ScenarioTest).Assembly.GetCustomAttributes<E2EConfigurationAttribute>()
            .FirstOrDefault(attribute =>
                attribute.HostingModel == configuration.HostingModel &&
                (configuration.HostingModel is not HostingModel.WebApp ||
                    (attribute.RenderMode == configuration.RenderMode &&
                        (configuration.RenderMode is TestRenderMode.Static ||
                            (attribute.Interactivity == configuration.Interactivity &&
                                attribute.Prerender == configuration.Prerender &&
                                (configuration.RenderMode is not TestRenderMode.Auto || attribute.AutoVisit == configuration.AutoVisit))))))
            ?.Name;

    // blazor.web.js (possibly fingerprinted) for a Blazor Web App, blazor.webassembly.js for a standalone app, and
    // blazor.webview.js for a WebView app.
    [GeneratedRegex(@"/_framework/blazor\.web(assembly|view)?\.([^/]+\.)?js$")]
    private static partial Regex BlazorScriptPattern();
}
