// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BasicTestApp;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure;
using Microsoft.AspNetCore.Components.E2ETest.Infrastructure.ServerFixtures;
using Microsoft.AspNetCore.E2ETesting;
using OpenQA.Selenium;
using Xunit.Abstractions;

namespace Microsoft.AspNetCore.Components.E2ETest.Tests;

public class JsInitializersTest : ServerTestBase<ToggleExecutionModeServerFixture<Program>>
{
    public JsInitializersTest(
        BrowserFixture browserFixture,
        ToggleExecutionModeServerFixture<Program> serverFixture,
        ITestOutputHelper output)
        : base(browserFixture, serverFixture, output)
    {
    }

    protected override void InitializeAsyncCore()
    {
        Navigate(ServerPathBase + "#initializer");
    }

    // This case is essentially the same as Blazor.web.js with 'legacy' initializers enabled by default, as Blazor.server.js and Blazor.Webassembly.js
    // both need to support the legacy initializers for backwards compatibility.
    // The implementation accounts for the new 'modern' initializers and prefers those over the 'legacy' ones.
    [Fact]
    public void InitializersWork()
    {
        Browser.Exists(By.Id("initializer-start"));
        Browser.Exists(By.Id("initializer-end"));
        var expectedCallbacks = GetExpectedCallbacks();
        Browser.Equal(expectedCallbacks.Length, () => Browser.FindElements(By.CssSelector("#initializers-content > p")).Count);
        foreach (var callback in expectedCallbacks)
        {
            Browser.Exists(By.Id(callback));
        }
    }

    [Fact]
    public void InitializersCanCustomizeBootResourceLoading()
    {
        Browser.Exists(By.Id("initializer-end"));
        if (_serverFixture.ExecutionMode is ExecutionMode.Client)
        {
            Browser.Exists(By.CssSelector("#total-requests td"));
            Browser.True(() => (bool)((IJavaScriptExecutor)Browser).ExecuteScript(
                """
                return performance.getEntriesByType('resource').some(entry => {
                    const url = new URL(entry.name);
                    return url.pathname.includes('/_framework/dotnet.native.')
                        && url.pathname.endsWith('.wasm')
                        && url.searchParams.get('initializer') === 'true';
                });
                """));
        }
        else
        {
            Browser.DoesNotExist(By.Id("total-requests"));
        }
    }

    [Fact]
    public void InitializersCanCustomizeEnvironment()
    {
        Browser.Exists(By.Id("initializer-end"));
        if (_serverFixture.ExecutionMode is ExecutionMode.Client)
        {
            Browser.MountTestComponent<ConfigurationComponent>();
            Browser.Equal("InitializerTest", () => Browser.Exists(By.Id("environment")).Text);
        }
    }

    [Fact]
    public void InitializersCanCustomizeApplicationCulture()
    {
        Browser.Exists(By.Id("initializer-end"));
        if (_serverFixture.ExecutionMode is ExecutionMode.Client)
        {
            Browser.MountTestComponent<LocalizedText>();
            Browser.Equal("Culture is: fr-FR", () => Browser.Exists(By.Id("culture-name-display")).Text);
            Browser.Equal("CultureUI is: fr-FR", () => Browser.Exists(By.Id("culture-ui-display")).Text);
            Browser.Equal("Bonjour!", () => Browser.Exists(By.Id("message-display")).Text);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InitializersCanClearEnvironmentAndApplicationCulture(bool useNestedFormat)
    {
        Browser.Exists(By.Id("initializer-end"));
        if (_serverFixture.ExecutionMode is ExecutionMode.Client)
        {
            Navigate(ServerPathBase);
            Browser.MountTestComponent<ConfigurationComponent>();
            var defaultEnvironment = Browser.Exists(By.Id("environment")).Text;
            var defaultCulture = (string)((IJavaScriptExecutor)Browser).ExecuteScript("return navigator.languages[0]");

            var query = useNestedFormat ? "?clear-options=true&nested-options=true" : "?clear-options=true";
            Navigate(ServerPathBase + query + "#initializer");
            Browser.Exists(By.Id("initializer-end"));

            var js = (IJavaScriptExecutor)Browser;
            Assert.Equal("Staging", js.ExecuteScript("return window.originalStartupConfig.environment"));
            Assert.Equal("fr-FR", js.ExecuteScript("return window.originalStartupConfig.applicationCulture"));
            Assert.Equal("true", js.ExecuteScript("return window.originalStartupConfig.configureRuntime"));
            Assert.Equal(1L, js.ExecuteScript("return window.configureRuntimeCalls"));

            Browser.MountTestComponent<ConfigurationComponent>();
            Browser.Equal(defaultEnvironment, () => Browser.Exists(By.Id("environment")).Text);
            Browser.MountTestComponent<LocalizedText>();
            Browser.Equal($"Culture is: {defaultCulture}", () => Browser.Exists(By.Id("culture-name-display")).Text);
            Browser.Equal($"CultureUI is: {defaultCulture}", () => Browser.Exists(By.Id("culture-ui-display")).Text);
        }
    }

    [Fact]
    public void InitializersCanConfigureRuntime()
    {
        Browser.Exists(By.Id("initializer-end"));
        if (_serverFixture.ExecutionMode is ExecutionMode.Client)
        {
            Browser.MountTestComponent<ConfigureRuntime>();
            Browser.Equal("initializer", () => Browser.Exists(By.Id("environment")).Text);
            Assert.Equal(1L, ((IJavaScriptExecutor)Browser).ExecuteScript("return window.configureRuntimeCalls"));
        }
    }

    protected virtual string[] GetExpectedCallbacks()
    {
        return ["classic-before-start",
            "classic-after-started",
            "classic-and-modern-before-web-assembly-start",
            "classic-and-modern-after-web-assembly-started",
            "modern-before-web-assembly-start",
            "modern-after-web-assembly-started"];
    }

    [Fact]
    public void CanLoadJsModulePackagesFromLibrary()
    {
        Browser.MountTestComponent<ExternalContentPackage>();
        Browser.Equal<string>("Hello from module", () => Browser.Exists(By.CssSelector(".js-module-message > p")).Text);
    }
}
