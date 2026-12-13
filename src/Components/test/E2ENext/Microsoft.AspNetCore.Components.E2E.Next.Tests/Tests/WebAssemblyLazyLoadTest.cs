// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The standalone app marks a package and a class library as lazy (BlazorWebAssemblyLazyLoad). With lazy loading on, the
// scenarios' router loads them in OnNavigateAsync when it navigates to their pages (LazyRouteAssemblies). The test
// records the page's requests to see when the app downloads them. Each test has its own browser context, so the
// resources that an earlier test cached don't hide a download.
[TestClass]
[RequiresStandaloneWebAssembly]
[BlazorStartOption("scenarios.lazyLoading", true)]
public partial class WebAssemblyLazyLoadTest : ScenarioTest
{
    private readonly ConcurrentQueue<string> _requestedUrls = new();

    protected override async Task InitializeCoreAsync()
    {
        await base.InitializeCoreAsync();
        Page.Request += (_, request) => _requestedUrls.Enqueue(request.Url);
    }

    [TestMethod]
    public async Task CanLazyLoadOnRouteChange()
    {
        await NavigateToScenarioAsync("router-test/");
        Assert.IsFalse(HasRequested("Newtonsoft.Json", ".wasm"));

        await NavigateWithBlazorAsync("/router-test/WithLazyAssembly");

        await UsePackageAsync();
        Assert.IsTrue(HasRequested("Newtonsoft.Json", ".wasm"));
    }

    [TestMethod]
    public async Task CanLazyLoadOnFirstVisit()
    {
        await NavigateToScenarioAsync("router-test/WithLazyAssembly");

        await UsePackageAsync();
        Assert.IsTrue(HasRequested("Newtonsoft.Json", ".wasm"));
    }

    [TestMethod]
    public async Task CanLazyLoadAssemblyWithRoutes()
    {
        await NavigateToScenarioAsync("router-test/");
        Assert.IsFalse(HasRequested("BlazorE2E.LazyLibrary", ".wasm"));
        Assert.IsFalse(HasRequested("BlazorE2E.LazyLibrary", ".pdb"));

        await NavigateWithBlazorAsync("/router-test/WithLazyLoadedRoutes");
        await Expect(Page.Locator("#lazy-load-msg")).ToBeVisibleAsync();
        Assert.IsTrue(HasRequested("BlazorE2E.LazyLibrary", ".wasm"));

        // The router finds the library's page now.
        await Page.Locator("#go-to-lazy-route").ClickAsync();
        await Expect(Page.Locator("#lazy-page")).ToBeVisibleAsync();

        // FocusOnNavigate runs after the lazily loaded page renders, and focuses its element.
        await Expect(Page.Locator("#lazy-page")).ToBeFocusedAsync();
    }

    // The router's OnNavigateAsync asks for an assembly that the app doesn't mark as lazy.
    [TestMethod]
    public async Task ThrowsErrorForUnavailableAssemblies()
    {
        await Page.GotoAsync("router-test/Other");

        await Expect(Page.Locator("#blazor-error-ui")).ToHaveCSSAsync("display", "block");
        await BrowserConsole.WaitForErrorAsync(
            "DoesNotExist.wasm must be marked with 'BlazorWebAssemblyLazyLoad' item group in your project file to allow lazy-loading.");
    }

    [TestMethod]
    public async Task CanLazyLoadViaLinkChange()
    {
        await NavigateToScenarioAsync("router-test/");
        Assert.IsFalse(HasRequested("BlazorE2E.LazyLibrary", ".wasm"));
        Assert.IsFalse(HasRequested("Newtonsoft.Json", ".wasm"));

        await Page.Locator("#with-lazy-assembly").ClickAsync();
        await UsePackageAsync();
        Assert.IsTrue(HasRequested("Newtonsoft.Json", ".wasm"));

        await Page.Locator("#with-lazy-routes").ClickAsync();
        await Expect(Page.Locator("#lazy-load-msg")).ToBeVisibleAsync();
        Assert.IsTrue(HasRequested("BlazorE2E.LazyLibrary", ".wasm"));

        await Page.Locator("#go-to-lazy-route").ClickAsync();
        await Expect(Page.Locator("#lazy-page")).ToBeVisibleAsync();
    }

    // The page uses the package when the button is clicked, which fails unless the app loaded it.
    private async Task UsePackageAsync()
    {
        await Page.Locator("#use-package-button").ClickAsync();
        await Expect(Page.Locator("#package-result")).ToHaveTextAsync("Deserialized type: Test");
    }

    // Blazor's JavaScript API, which navigates like NavigationManager.NavigateTo.
    private Task NavigateWithBlazorAsync(string url)
        => Page.EvaluateAsync("url => Blazor.navigateTo(url)", url);

    // The app's resources have a fingerprint in their names.
    private bool HasRequested(string assemblyName, string extension)
        => _requestedUrls.Any(url => Regex.IsMatch(
            new Uri(url).AbsolutePath,
            $@"/{Regex.Escape(assemblyName)}(\.[a-z0-9]+)?{Regex.Escape(extension)}$"));
}
