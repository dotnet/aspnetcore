// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Base class for tests of the scenarios in BlazorE2E.Scenarios. Each test gets its own traced browser context and
/// page against the app that hosts the scenarios in the run's <see cref="TestConfiguration"/>. With the Auto render
/// mode, the browser context simulates the run's <see cref="TestConfiguration.AutoVisit"/>.
/// </summary>
/// <remarks>
/// A test can need more than the run's configuration, such as app configuration values, AppContext switches, or
/// <c>Blazor.start</c> options (see <see cref="TestOptions"/>). It declares them with <see cref="TestOptionAttribute"/>
/// attributes, or computes app options in <see cref="ConfigureAppAsync(AppOptions)"/>.
/// </remarks>
public abstract partial class ScenarioTest : BrowserTest
{
    protected ServerInstance Server { get; private set; } = null!;

    protected IBrowserContext Context { get; private set; } = null!;

    protected IPage Page { get; private set; } = null!;

    /// <summary>
    /// The console of the test's browser context. The test fails if it logs an error that the test doesn't expect (see
    /// <see cref="AllowErrorsAttribute"/>).
    /// </summary>
    protected BrowserConsole BrowserConsole => Context.GetBrowserConsole();

    /// <summary>
    /// What the app logged while it handled the test's requests and circuits. The test fails if the app logs an error
    /// for the test that the test doesn't expect (see <see cref="AllowErrorsAttribute"/>). Raise the levels that the app
    /// records with <see cref="ServerLogLevelAttribute"/>.
    /// </summary>
    protected ServerLog ServerLog => GetServerLog(Server);

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();

        var options = GetDeclaredTestOptions();
        await ConfigureAppAsync(options.App);
        if (options.ToString() is { Length: > 0 } description)
        {
            Console.WriteLine($"Test options: {description}");
        }

        Server = await StartAppAsync(options.App);
        Context = await NewTracedContextAsync(Server);
        if (!options.BlazorStart.IsEmpty)
        {
            await Context.ConfigureBlazorStartAsync(options.BlazorStart.ToJsonObject());
        }

        if (TestRoot.Configuration.RenderMode is TestRenderMode.Auto)
        {
            await Context.PrepareAutoRenderModeVisitAsync(Server, TestRoot.Configuration.AutoVisit);
        }

        Page = await Context.NewPageAsync();
    }

    /// <summary>
    /// Navigates to a scenario and waits until the page is ready for interaction (see
    /// <see cref="BlazorReadinessExtensions.WaitForBlazorReadyAsync(IPage, TimeSpan?)"/>).
    /// </summary>
    /// <param name="relativeUrl">The scenario URL, relative to the app's base URL.</param>
    /// <param name="assertServerRenderedOutput">
    /// Assertions about the HTML that the server renders before any interactivity starts. They run only when the run's
    /// configuration renders on the server, while the page still shows that HTML.
    /// </param>
    protected async Task NavigateToScenarioAsync(string relativeUrl, Func<Task>? assertServerRenderedOutput = null)
    {
        var url = GetScenarioUrl(relativeUrl);
        if (assertServerRenderedOutput is not null && TestRoot.Configuration.RendersOnServer)
        {
            await using var blazorScript = await GoToWithBlazorScriptHeldAsync(url);
            await assertServerRenderedOutput();
        }
        else
        {
            await Page.GotoAsync(url);
        }

        await Page.WaitForBlazorReadyAsync();
    }

    /// <summary>
    /// Navigates to a scenario while holding back the Blazor script, so that the page shows only the HTML that the
    /// server returned until the returned lock is released.
    /// </summary>
    protected async Task<ResourceLock> GoToWithBlazorScriptHeldAsync(string url)
    {
        var blazorScript = await ResourceLock.CreateAsync(Page, BlazorScriptPattern());
        await Page.GotoAsync(url, new() { WaitUntil = WaitUntilState.Commit });
        await blazorScript.WaitForRequestAsync();

        // The browser can request the script before it parses the HTML in front of it, so wait until the parser
        // reaches the script element. Everything the server rendered for the page comes before it.
        await Expect(Page.Locator("script[src*='_framework/blazor.']")).ToHaveCountAsync(1);
        return blazorScript;
    }

    protected string GetScenarioUrl(string relativeUrl) => $"{Server.TestUrl}/{relativeUrl.TrimStart('/')}";

    /// <summary>
    /// Adds app options that are only known at run time, such as the URL of another app. Runs after the options that
    /// <see cref="TestOptionAttribute"/> attributes declare, for every test in the class.
    /// </summary>
    protected virtual Task ConfigureAppAsync(AppOptions options) => Task.CompletedTask;

    /// <summary>
    /// Starts the app for the run's <see cref="TestConfiguration"/> with <paramref name="options"/>, or returns the
    /// instance that already runs with them.
    /// </summary>
    protected Task<ServerInstance> StartAppAsync(AppOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return TestRoot.Configuration.HostingModel switch
        {
            HostingModel.WebApp => StartServerAsync<BlazorE2E.WebApp.AppRenderMode>(TestRoot.Servers, server => ConfigureWebApp(server, options)),
            HostingModel.StandaloneWebAssembly => StartServerAsync<BlazorE2E.StandaloneHost.Program>(TestRoot.Servers, server => ApplyAppOptions(server, options)),
            HostingModel.WebView => StartServerAsync<BlazorE2E.WebViewHost.Program>(TestRoot.Servers, server => ApplyAppOptions(server, options)),
            _ => throw new InvalidOperationException($"Unsupported hosting model '{TestRoot.Configuration.HostingModel}'."),
        };
    }

    // Applies the attributes on the test class and then on the test method, so that the method's options override the
    // class's. Two attributes on the same class or method can't set the same option.
    private TestOptions GetDeclaredTestOptions()
    {
        var method = TestCase.Method;
        var options = GetTestOptions(GetType().GetCustomAttributes<TestOptionAttribute>(inherit: true), TestCase, GetType().Name);
        options.Override(GetTestOptions(method.GetCustomAttributes<TestOptionAttribute>(inherit: true), TestCase, $"{GetType().Name}.{method.Name}"));
        return options;
    }

    private static TestOptions GetTestOptions(IEnumerable<TestOptionAttribute> attributes, UITestCase testCase, string declaringMember)
    {
        var options = new TestOptions();
        foreach (var attribute in attributes)
        {
            var option = new TestOptions();
            attribute.Apply(option, testCase);
            if (option.GetKeys().Intersect(options.GetKeys()).FirstOrDefault() is { } key)
            {
                throw new InvalidOperationException($"{declaringMember} sets {key} more than once.");
            }

            options.Override(option);
        }

        return options;
    }

    private static void ConfigureWebApp(ServerStartOptions server, AppOptions options)
    {
        var configuration = TestRoot.Configuration;
        SetAppConfiguration(server, BlazorE2E.WebApp.AppRenderMode.RenderModeKey, configuration.RenderMode.ToString());
        SetAppConfiguration(server, BlazorE2E.WebApp.AppRenderMode.InteractivityKey, configuration.Interactivity.ToString());
        SetAppConfiguration(server, BlazorE2E.WebApp.AppRenderMode.PrerenderKey, configuration.Prerender ? "true" : "false");
        ApplyAppOptions(server, options);
    }

    private static void ApplyAppOptions(ServerStartOptions server, AppOptions options)
    {
        foreach (var (key, value) in options.Configuration)
        {
            if (key.StartsWith("E2EApp:", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"App option '{key}' is reserved for the run's {nameof(TestConfiguration)}. Use a different configuration section.");
            }

            SetAppConfiguration(server, key, value);
        }

        foreach (var (name, isEnabled) in options.AppContextSwitches)
        {
            server.AppContextSwitches[name] = isEnabled;
        }

        foreach (var (category, level) in options.ServerLogLevels)
        {
            server.ServerLogLevels[category] = level;
        }

        server.Dedicated = options.Dedicated;
    }

    private static void SetAppConfiguration(ServerStartOptions options, string key, string value)
        => options.EnvironmentVariables[key.Replace(":", "__")] = value;

    // blazor.web.js (possibly fingerprinted) for a Blazor Web App, blazor.webassembly.js for a standalone app, and
    // blazor.webview.js for a WebView app.
    [GeneratedRegex(@"/_framework/blazor\.web(assembly|view)?\.([^/]+\.)?js$")]
    private static partial Regex BlazorScriptPattern();
}
