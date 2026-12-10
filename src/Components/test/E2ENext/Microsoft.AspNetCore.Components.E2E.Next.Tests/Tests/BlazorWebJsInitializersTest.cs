// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// The page renders statically and starts a Server component, a WebAssembly component, both, or neither, so the test needs
// an app with both runtimes.
[UITest]
[RequiresMixedRenderModes]
public partial class BlazorWebJsInitializersTest : ScenarioTest
{
    [TestMethod]
    [DynamicData(nameof(InitializerTestData))]
    public async Task InitializersRunsModernCallbacksByDefaultWhenPresent(bool streaming, bool webassembly, bool server, string[] expectedInvokedCallbacks)
    {
        await NavigateToScenarioAsync(GetUrl(streaming, webassembly, server));

        await AssertCallbacksAsync(expectedInvokedCallbacks);

        if (server)
        {
            await RemoveServerComponentAsync();
        }
    }

    [TestMethod]
    [DynamicData(nameof(InitializerTestData))]
    [BlazorStartOption("enableClassicInitializers", true)]
    public async Task InitializersRunsClassicInitializersWhenEnabled(bool streaming, bool webassembly, bool server, string[] expectedInvokedCallbacks)
    {
        string[] expectedCallbacks = ["classic-before-start", "classic-after-started", .. expectedInvokedCallbacks];
        await NavigateToScenarioAsync(GetUrl(streaming, webassembly, server));

        await AssertCallbacksAsync(expectedCallbacks);

        if (server)
        {
            await RemoveServerComponentAsync();
        }
    }

    public static IEnumerable<object[]> InitializerTestData()
    {
        string[] web = ["classic-and-modern-before-web-start", "classic-and-modern-after-web-started", "modern-before-web-start", "modern-after-web-started"];
        string[] server = ["classic-and-modern-before-server-start", "classic-and-modern-after-server-started", "classic-and-modern-circuit-opened", "modern-before-server-start", "modern-after-server-started", "modern-circuit-opened"];
        string[] webAssembly = ["classic-and-modern-before-web-assembly-start", "classic-and-modern-after-web-assembly-started", "server--classic-and-modern-before-web-assembly-start", "server--classic-and-modern-after-web-assembly-started", "modern-before-web-assembly-start", "modern-after-web-assembly-started"];

        foreach (var streaming in new[] { false, true })
        {
            yield return [streaming, false, false, web];
            yield return [streaming, false, true, (string[])[.. web, .. server]];
            yield return [streaming, true, false, (string[])[.. web, .. webAssembly]];
            yield return [streaming, true, true, (string[])[.. web, .. server, .. webAssembly]];
        }
    }

    private static string GetUrl(bool streaming, bool webassembly, bool server)
        => $"js-initializers/initializers?streaming={streaming}&wasm={webassembly}&server={server}";

    private async Task AssertCallbacksAsync(string[] expectedCallbacks)
    {
        foreach (var callback in expectedCallbacks)
        {
            await Expect(Page.Locator($"#initializers-content > #{callback}")).ToHaveCountAsync(1);
        }

        await Expect(Page.Locator("#initializers-content > p")).ToHaveCountAsync(expectedCallbacks.Length);
    }

    // Removing the only Server component closes the circuit once the page has had no Server component for a while.
    private async Task RemoveServerComponentAsync()
    {
        await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator("#remove-server-component").ClickAsync());
        await Expect(Page.Locator("#classic-and-modern-circuit-closed")).ToHaveCountAsync(1);
    }
}
