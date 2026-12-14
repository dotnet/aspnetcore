// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[TestClass]
[DependsOnConfiguration(ConfigurationDimensions.All)]
public partial class JsInitializersTest : ScenarioTest
{
    // The scenarios have three initializers besides their main one: classic (beforeStart, afterStarted), classic and
    // modern (also the Web, WebAssembly, and Server callbacks), and modern (only those). Each Blazor script calls the ones
    // it supports: blazor.webassembly.js prefers the WebAssembly callbacks to the classic ones, blazor.webview.js only
    // calls the classic ones, and blazor.web.js ignores classic-only initializers and calls the callbacks of the runtimes
    // that the page starts. The Blazor Web App's own initializer has WebAssembly callbacks ("server--").
    [TestMethod]
    public async Task InitializersWork()
    {
        await NavigateToScenarioAsync("js-initializers?initializers");

        await Expect(Page.Locator("#initializer-start")).ToHaveCountAsync(1);
        await Expect(Page.Locator("#initializer-end")).ToHaveCountAsync(1);

        var expectedCallbacks = GetExpectedCallbacks();
        foreach (var callback in expectedCallbacks)
        {
            await Expect(Page.Locator($"#initializers-content > #{callback}")).ToHaveCountAsync(1);
        }

        await Expect(Page.Locator("#initializers-content > p")).ToHaveCountAsync(expectedCallbacks.Length);
    }

    [TestMethod]
    [RequiresInteractivity]
    public async Task CanLoadJsModulePackagesFromLibrary()
    {
        await NavigateToScenarioAsync("rendering/external-content-package");

        await Expect(Page.Locator(".js-module-message > p")).ToHaveTextAsync("Hello from module");
    }

    private static string[] GetExpectedCallbacks()
    {
        var configuration = TestRoot.Configuration;
        return configuration.HostingModel switch
        {
            HostingModel.StandaloneWebAssembly =>
            [
                "classic-before-start",
                "classic-after-started",
                "classic-and-modern-before-web-assembly-start",
                "classic-and-modern-after-web-assembly-started",
                "modern-before-web-assembly-start",
                "modern-after-web-assembly-started",
            ],
            HostingModel.WebView =>
            [
                "classic-before-start",
                "classic-after-started",
                "classic-and-modern-before-start",
                "classic-and-modern-after-started",
            ],
            _ =>
            [
                "classic-and-modern-before-web-start",
                "classic-and-modern-after-web-started",
                "modern-before-web-start",
                "modern-after-web-started",
                .. configuration.PageRendererName switch
                {
                    "Server" =>
                    [
                        "classic-and-modern-before-server-start",
                        "classic-and-modern-after-server-started",
                        "classic-and-modern-circuit-opened",
                        "modern-before-server-start",
                        "modern-after-server-started",
                        "modern-circuit-opened",

                        // With Auto, the first visit also downloads the WebAssembly runtime in the background, for the
                        // next visit. blazor.web.js calls the "before" WebAssembly callbacks when it starts the
                        // download, which they can configure, but the runtime doesn't start.
                        .. configuration.RenderMode is TestRenderMode.Auto
                            ? (string[])
                            [
                                "classic-and-modern-before-web-assembly-start",
                                "server--classic-and-modern-before-web-assembly-start",
                                "modern-before-web-assembly-start",
                            ]
                            : [],
                    ],
                    "WebAssembly" =>
                    [
                        "classic-and-modern-before-web-assembly-start",
                        "classic-and-modern-after-web-assembly-started",
                        "server--classic-and-modern-before-web-assembly-start",
                        "server--classic-and-modern-after-web-assembly-started",
                        "modern-before-web-assembly-start",
                        "modern-after-web-assembly-started",
                    ],
                    _ => Array.Empty<string>(),
                },
            ],
        };
    }
}
