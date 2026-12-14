// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

/// <summary>
/// EnvironmentView shows its content by the host environment. The library runs apps in Development; the WebView host
/// has its own environment. The test checks the content for whichever environment the page reports.
/// </summary>
[TestClass]
public partial class EnvironmentViewTest : ScenarioTest
{
    private async Task<string> NavigateAndGetEnvironmentAsync()
    {
        await NavigateToScenarioAsync("config/environment-view");
        await Expect(Page.Locator("#current-environment")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex("Current Environment: \\w+"));
        return (await Page.Locator("#current-environment").TextContentAsync())!["Current Environment: ".Length..];
    }

    [TestMethod]
    public async Task RendersContentWhenEnvironmentMatches()
    {
        var environment = await NavigateAndGetEnvironmentAsync();
        var container = Page.Locator("#environment-boundary-test");

        switch (environment)
        {
            case "Development":
                await Expect(container.Locator("#dev-only-content")).ToHaveTextAsync("This content is only visible in Development.");
                await Expect(container.Locator("#non-production-content")).ToHaveTextAsync("This content is visible in all environments except Production.");
                await Expect(container.Locator("#dev-staging-content")).ToHaveTextAsync("This content is visible in Development and Staging.");
                break;
            case "Production":
                await Expect(container.Locator("#prod-only-content")).ToHaveTextAsync("This content is only visible in Production.");
                await Expect(container.Locator("#non-dev-content")).ToHaveTextAsync("This content is visible in all environments except Development.");
                break;
            default:
                Assert.Fail($"Unexpected environment: {environment}. The test supports Development and Production.");
                break;
        }
    }

    [TestMethod]
    public async Task HidesContentWhenEnvironmentDoesNotMatch()
    {
        var environment = await NavigateAndGetEnvironmentAsync();

        // The component renders all of its content in one render, so the content that is there tells which isn't.
        switch (environment)
        {
            case "Development":
                await Expect(Page.Locator("#dev-only-content")).ToBeAttachedAsync();
                await Expect(Page.Locator("#prod-only-content")).ToHaveCountAsync(0);
                await Expect(Page.Locator("#non-dev-content")).ToHaveCountAsync(0);
                break;
            case "Production":
                await Expect(Page.Locator("#prod-only-content")).ToBeAttachedAsync();
                await Expect(Page.Locator("#dev-only-content")).ToHaveCountAsync(0);
                await Expect(Page.Locator("#dev-staging-content")).ToHaveCountAsync(0);
                await Expect(Page.Locator("#non-production-content")).ToHaveCountAsync(0);
                break;
            default:
                Assert.Fail($"Unexpected environment: {environment}. The test supports Development and Production.");
                break;
        }
    }

    [TestMethod]
    public async Task DisplaysCurrentEnvironment()
    {
        var environment = await NavigateAndGetEnvironmentAsync();

        Assert.IsFalse(string.IsNullOrWhiteSpace(environment));
    }
}

/// <summary>
/// The server sends browser configuration (<c>ConfigureBrowser</c>) to the WebAssembly runtime: environment variables,
/// environment name, and application culture, also when an enhanced navigation adds the first WebAssembly component.
/// </summary>
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
public partial class BrowserConfigurationTest : ScenarioTest
{
    private async Task AssertConfigurationAsync(string culture = "en-CA")
    {
        await Expect(Page.Locator("#execution-mode")).ToHaveTextAsync("webassembly");
        await Expect(Page.Locator("#my-test-var")).ToHaveTextAsync("test-value-from-server");
        await Expect(Page.Locator("#another-test-var")).ToHaveTextAsync("another-test-value");
        await Expect(Page.Locator("#environment-name")).ToHaveTextAsync("BrowserConfigurationTestEnvironment");
        await Expect(Page.Locator("#application-culture")).ToHaveTextAsync(culture);
    }

    [TestMethod]
    public async Task CanReceiveEnvironmentVariablesFromBrowserConfiguration()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("browser-configuration/env-vars");

        await AssertConfigurationAsync();
    }

    [TestMethod]
    public async Task CanReceiveEnvironmentVariablesFromBrowserConfiguration_AfterEnhancedNavigation()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("browser-configuration/landing");
        await Expect(Page.Locator("#execution-mode")).ToHaveTextAsync("static");

        var navigation = await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator("#navigate-to-env-vars").ClickAsync());

        Assert.AreEqual(BlazorNavigationKind.Enhanced, navigation.Kind);
        await AssertConfigurationAsync();
    }

    [TestMethod]
    [BlazorStartOption("webAssembly.applicationCulture", "fr-CA")]
    public async Task JavaScriptApplicationCultureOverridesBrowserConfiguration()
    {
        await Page.GotoAndWaitForBlazorReadyAsync("browser-configuration/env-vars");

        await Expect(Page.Locator("#execution-mode")).ToHaveTextAsync("webassembly");
        await Expect(Page.Locator("#application-culture")).ToHaveTextAsync("fr-CA");
    }
}

/// <summary>
/// The WebAssembly renderer logs unhandled exceptions with the app's loggers: the default console logger, and a custom
/// logger that the tests ask for (<c>scenarios.customLogger</c>), whose minimum level comes from the app's configuration
/// (<c>Logging:PrependMessage</c> in its appsettings.json).
/// </summary>
[TestClass]
[RequiresWebAssembly]
[BlazorStartOption("scenarios.customLogger", true)]
// The buttons throw on purpose.
[AllowErrors("Unhandled exception rendering component")]
[AllowErrors("InvalidTimeZoneException")]
[DependsOnConfiguration(ConfigurationDimensions.All)]
public partial class WebAssemblyLoggingTest : ScenarioTest
{
    private async Task ClickAndWaitForErrorUIAsync(string button)
    {
        await NavigateToScenarioAsync("config/logging");
        await Page.Locator(button).ClickAsync();
        await Expect(Page.Locator("#blazor-error-ui")).ToHaveCSSAsync("display", "block");
    }

    [TestMethod]
    public async Task LogsSimpleExceptionsUsingLogger()
    {
        await ClickAndWaitForErrorUIAsync("#throw-simple-exception");

        var message = await BrowserConsole.WaitForErrorAsync("Unhandled exception rendering component: Doing something that won't work!");
        StringAssert.Contains(message.Text, "crit: Microsoft.AspNetCore.Components.WebAssembly.Rendering.WebAssemblyRenderer[100]");
        StringAssert.Contains(message.Text, "System.InvalidTimeZoneException: Doing something that won't work!");
        StringAssert.Contains(message.Text, "ErrorComponent.ThrowSimple");

        var customMessage = await BrowserConsole.WaitForErrorAsync("[Custom logger] Unhandled exception rendering component: Doing something that won't work!");
        StringAssert.Contains(customMessage.Text, "System.InvalidTimeZoneException: Doing something that won't work!");
    }

    [TestMethod]
    public async Task LogsInnerExceptionsUsingLogger()
    {
        await ClickAndWaitForErrorUIAsync("#throw-inner-exception");

        var message = await BrowserConsole.WaitForErrorAsync("Unhandled exception rendering component: Here is the outer exception");
        StringAssert.Contains(message.Text, "crit: Microsoft.AspNetCore.Components.WebAssembly.Rendering.WebAssemblyRenderer[100]");
        StringAssert.Contains(message.Text, "System.InvalidTimeZoneException: Here is the outer exception");
        StringAssert.Contains(message.Text, "System.ArithmeticException: Here is the inner exception");
        StringAssert.Contains(message.Text, "ErrorComponent.ThrowInner");

        var customMessage = await BrowserConsole.WaitForErrorAsync("[Custom logger] Unhandled exception rendering component: Here is the outer exception");
        StringAssert.Contains(customMessage.Text, "System.ArithmeticException: Here is the inner exception");
    }

    [TestMethod]
    public async Task LogsAggregateExceptionsUsingLogger()
    {
        await ClickAndWaitForErrorUIAsync("#throw-aggregate-exception");

        for (var i = 1; i <= 3; i++)
        {
            var message = await BrowserConsole.WaitForErrorAsync($"Unhandled exception rendering component: Aggregate exception {i}");
            StringAssert.Contains(message.Text, $"System.InvalidTimeZoneException: Aggregate exception {i}");
            await BrowserConsole.WaitForErrorAsync($"[Custom logger] Unhandled exception rendering component: Aggregate exception {i}");
        }
    }

    // The custom logger logs from Warning on, while the default logger logs from Information on. Only Critical shows the
    // error UI.
    [TestMethod]
    [AllowErrors("This is a Error message")]
    [AllowErrors("This is a Critical message")]
    public async Task LogsUsingCustomLogger()
    {
        await NavigateToScenarioAsync("config/logging");

        foreach (var level in new[] { "none", "trace", "debug", "information" })
        {
            await Page.RunAndWaitForBlazorEventsAsync(() => Page.Locator($"#log-{level}").ClickAsync());
        }

        var messages = await BrowserConsole.GetMessagesAsync();
        Assert.IsTrue(messages.Any(message => message.Text.Contains("This is a Information message with count=4")), "The default logger didn't log Information.");
        Assert.IsFalse(messages.Any(message => message.Text.Contains("[Custom logger] This is a")), "The custom logger logged below Warning.");

        await Page.RunAndWaitForBlazorEventsAsync(() => Page.Locator("#log-warning").ClickAsync());
        var warning = await BrowserConsole.WaitForMessageAsync("[Custom logger] This is a Warning message with count=5");
        Assert.AreEqual(BrowserConsoleLevel.Warning, warning.Level);

        await Page.RunAndWaitForBlazorEventsAsync(() => Page.Locator("#log-error").ClickAsync());
        await BrowserConsole.WaitForErrorAsync("[Custom logger] This is a Error message with count=6");
        await Expect(Page.Locator("#blazor-error-ui")).ToHaveCSSAsync("display", "none");

        await Page.RunAndWaitForBlazorEventsAsync(() => Page.Locator("#log-critical").ClickAsync());
        await BrowserConsole.WaitForErrorAsync("[Custom logger] This is a Critical message with count=7");
        await Expect(Page.Locator("#blazor-error-ui")).ToHaveCSSAsync("display", "block");
    }
}

/// <summary>
/// Blazor.start's configureRuntime option configures the .NET WebAssembly runtime. The scenarios' JS initializer sets the
/// function-valued option, which start options from a test can't express. That works only with blazor.web.js: the
/// Selenium tests checked blazor.webassembly.js's top-level and nested formats, which need the host page's Blazor.start
/// call (blazor.webassembly.js calls the initializers after it reads configureRuntime).
/// </summary>
[TestClass]
[RequiresWebAssembly]
[DependsOnConfiguration(ConfigurationDimensions.All)]
public partial class WebAssemblyConfigureRuntimeTest : ScenarioTest
{
    [TestMethod]
    [RequiresWebApp]
    public async Task ConfigureRuntimeWorks()
    {
        await NavigateToScenarioAsync("config/configure-runtime?configure-runtime=top");

        await Expect(Page.Locator("#environment")).ToHaveTextAsync("true");
    }

    [TestMethod]
    [RequiresWebApp]
    public async Task NestedWebAssemblyOptionsAreAccepted()
    {
        await NavigateToScenarioAsync("config/configure-runtime?configure-runtime=nested");

        await Expect(Page.Locator("#environment")).ToHaveTextAsync("true");
    }

    [TestMethod]
    public async Task BlazorRuntimeApiWorks()
    {
        await NavigateToScenarioAsync("config/configure-runtime");

        // The configuration that the .NET WebAssembly runtime was built with, not the app's.
        await Expect(Page.Locator("#build-configuration")).ToHaveTextAsync("Release");
    }
}

/// <summary>
/// The WebAssembly app reads appsettings.json and appsettings.{Environment}.json from its wwwroot, for its environment
/// ([ScenarioEnvironment]). The Selenium suite's WebAssemblyEnvironmentTest is the Staging test. Its
/// WebAssemblyConfiguration_DoesNotRequireAppSettingsInVfs isn't here: it detected the runtime with an internal API that
/// no longer exists, and with Mono, which loads the settings into its file system, its claim doesn't apply.
/// </summary>
[TestClass]
[RequiresWebAssembly]
[DependsOnConfiguration(ConfigurationDimensions.All)]
public partial class WebAssemblyConfigurationTest : ScenarioTest
{
    // A standalone app's default environment is Development in build output and Production when published, so the test sets it.
    [TestMethod]
    [ScenarioEnvironment("Development")]
    public Task ReadsDevelopmentSettings() => AssertSettingsAsync("Development", "Development key2-value", "Development key3-value");

    [TestMethod]
    [ScenarioEnvironment("Production")]
    public Task ReadsProductionSettings() => AssertSettingsAsync("Production", "Prod key2-value", "Prod key3-value");

    // There's no appsettings.Staging.json.
    [TestMethod]
    [ScenarioEnvironment("Staging")]
    public Task ReadsDefaultSettingsInStaging() => AssertSettingsAsync("Staging", "Default key2-value", "");

    [TestMethod]
    public async Task CanChangeConfigurationValues()
    {
        await NavigateToScenarioAsync("config/configuration");
        await Expect(Page.Locator("#key1")).ToHaveTextAsync("Default key1-value");

        await Page.Locator("#key1-input").FillAsync("newValue");
        await Page.Locator("#trigger-change").ClickAsync();

        await Expect(Page.Locator("#key1")).ToHaveTextAsync("newValue");
    }

    private async Task AssertSettingsAsync(string environment, string key2, string key3)
    {
        await NavigateToScenarioAsync("config/configuration");

        await Expect(Page.Locator("#environment")).ToHaveTextAsync(environment);
        await Expect(Page.Locator("#key1")).ToHaveTextAsync("Default key1-value");
        await Expect(Page.Locator("#key2")).ToHaveTextAsync(key2);
        await Expect(Page.Locator("#key3")).ToHaveTextAsync(key3);
    }
}