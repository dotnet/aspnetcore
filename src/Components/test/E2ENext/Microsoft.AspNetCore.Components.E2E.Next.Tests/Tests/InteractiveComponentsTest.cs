// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Legacy InteractivityTest's tests of interactive components on statically rendered pages: render modes on the
// component's type and at the call site. Every component of this suite is in a Razor class library (the scenarios), so
// the legacy "app assembly" and "Razor class library" variants test the same thing here.
[UITest]
[RequiresMixedRenderModes]
public partial class InteractiveComponentsTest : ScenarioTest
{
    [TestMethod]
    [DataRow("server", "server", 2)]
    [DataRow("server-shared", "server-shared", 3)]
    [DataRow("wasm-shared", "wasm-shared", 4)]
    public async Task CanRenderInteractiveComponent(string query, string id, int incrementAmount)
    {
        // Legacy CanRenderInteractiveServerComponent, CanRenderInteractiveServerComponentFromRazorClassLibrary and
        // CanRenderInteractiveWebAssemblyComponentFromRazorClassLibrary.
        await NavigateToScenarioAsync($"mixed-render-modes/interactive?{query}={incrementAmount}");
        await Expect(Page.Locator($"#count-{id}")).ToHaveTextAsync("0");
        await Expect(Page.Locator($"#is-interactive-{id}")).ToHaveTextAsync("True");

        await Page.Locator($"#increment-{id}").ClickAsync();

        await Expect(Page.Locator($"#count-{id}")).ToHaveTextAsync($"{incrementAmount}");
    }

    [TestMethod]
    public async Task CanRenderInteractiveServerAndWebAssemblyComponentsAtTheSameTime()
    {
        await NavigateToScenarioAsync("mixed-render-modes/interactive?server-shared=3&wasm-shared=5");
        await Expect(Page.Locator("#is-interactive-server-shared")).ToHaveTextAsync("True");
        await Expect(Page.Locator("#is-interactive-wasm-shared")).ToHaveTextAsync("True");

        await Page.Locator("#increment-server-shared").ClickAsync();
        await Page.Locator("#increment-wasm-shared").ClickAsync();

        await Expect(Page.Locator("#count-server-shared")).ToHaveTextAsync("3");
        await Expect(Page.Locator("#count-wasm-shared")).ToHaveTextAsync("5");
    }

    [TestMethod]
    [DataRow(true, 3, null)]
    [DataRow(false, 3, null)]
    [DataRow(true, null, 4)]
    [DataRow(false, null, 4)]
    [DataRow(true, 10, 11)]
    [DataRow(false, 10, 11)]
    public async Task CanUseCallSiteRenderMode(bool prerender, int? serverIncrement, int? webAssemblyIncrement)
    {
        // Legacy CanUseCallSiteRenderMode_Server, _WebAssembly and _ServerAndWebAssembly. The legacy tests started Blazor
        // manually to see the server's HTML first; here the server-rendered assertions run while the Blazor script is held.
        var counters = new List<(string Id, int IncrementAmount)>();
        var query = $"prerender={prerender}";
        if (serverIncrement is { } server)
        {
            counters.Add(("server", server));
            query += $"&server={server}";
        }

        if (webAssemblyIncrement is { } webAssembly)
        {
            counters.Add(("wasm", webAssembly));
            query += $"&wasm={webAssembly}";
        }

        await NavigateToScenarioAsync($"mixed-render-modes/interactive-callsite?{query}", async () =>
        {
            await Expect(Page.Locator("h1")).ToHaveTextAsync("Call-site interactive components");
            foreach (var (id, _) in counters)
            {
                if (prerender)
                {
                    await Expect(Page.Locator($"#count-{id}")).ToHaveTextAsync("0");
                    await Expect(Page.Locator($"#is-interactive-{id}")).ToHaveTextAsync("False");
                }
                else
                {
                    await Expect(Page.Locator($"#count-{id}")).ToHaveCountAsync(0);
                }
            }
        });

        foreach (var (id, incrementAmount) in counters)
        {
            await Expect(Page.Locator($"#is-interactive-{id}")).ToHaveTextAsync("True");
            await Expect(Page.Locator($"#count-{id}")).ToHaveTextAsync("0");
            await Page.Locator($"#increment-{id}").ClickAsync();
            await Expect(Page.Locator($"#count-{id}")).ToHaveTextAsync($"{incrementAmount}");
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task CanUseCallSiteRenderMode_WebAssembly_WithInitiallyNullUnionParameter(bool prerender)
    {
        var value = Page.Locator("#value-union");
        var count = Page.Locator("#count-union");
        await NavigateToScenarioAsync($"mixed-render-modes/interactive-callsite?prerender={prerender}&union=true", async () =>
        {
            if (prerender)
            {
                await Expect(value).ToHaveTextAsync("active null");
                await Expect(Page.Locator("#render-mode-union")).ToHaveTextAsync("Static");
                await Expect(Page.Locator("#is-interactive-union")).ToHaveTextAsync("False");
                await Expect(count).ToHaveTextAsync("0");
            }
            else
            {
                await Expect(value).ToHaveCountAsync(0);
                await Expect(count).ToHaveCountAsync(0);
            }
        });

        await Expect(Page.Locator("#render-mode-union")).ToHaveTextAsync("WebAssembly");
        await Expect(Page.Locator("#is-interactive-union")).ToHaveTextAsync("True");
        await Expect(value).ToHaveTextAsync("active null");
        await Page.Locator("#increment-union").ClickAsync();
        await Expect(count).ToHaveTextAsync("1");

        // Enhanced navigation updates the interactive component's parameter, and it keeps its state.
        await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator("#set-union-value").ClickAsync());
        await Expect(value).ToHaveTextAsync("int:42");
        await Expect(count).ToHaveTextAsync("1");
        await Page.Locator("#increment-union").ClickAsync();
        await Expect(count).ToHaveTextAsync("2");

        await Page.RunAndWaitForBlazorNavigationAsync(() => Page.Locator("#clear-union-value").ClickAsync());
        await Expect(value).ToHaveTextAsync("active null");
        await Expect(count).ToHaveTextAsync("2");
        await Page.Locator("#increment-union").ClickAsync();
        await Expect(count).ToHaveTextAsync("3");
    }

    [TestMethod]
    [DataRow("server", "", "active null")]
    [DataRow("server", "&unionValue=42", "int:42")]
    [DataRow("server", "&unionText=hello", "string:hello")]
    [DataRow("wasm", "", "active null")]
    [DataRow("wasm", "&unionValue=42", "int:42")]
    [DataRow("wasm", "&unionText=hello", "string:hello")]
    public async Task CanUseCallSiteRenderMode_WithUnionParameter(string mode, string valueQuery, string expectedValue)
    {
        var value = Page.Locator("#value-union");
        await NavigateToScenarioAsync($"mixed-render-modes/interactive-callsite?prerender=true&union=true&unionMode={mode}{valueQuery}", async () =>
        {
            await Expect(Page.Locator("#render-mode-union")).ToHaveTextAsync("Static");
            await Expect(Page.Locator("#is-interactive-union")).ToHaveTextAsync("False");
            await Expect(value).ToHaveTextAsync(expectedValue);
        });

        await Expect(Page.Locator("#render-mode-union")).ToHaveTextAsync(mode == "server" ? "Server" : "WebAssembly");
        await Expect(Page.Locator("#is-interactive-union")).ToHaveTextAsync("True");
        await Expect(value).ToHaveTextAsync(expectedValue);
        await Expect(Page.Locator("#count-union")).ToHaveTextAsync("0");
        await Page.Locator("#increment-union").ClickAsync();
        await Expect(Page.Locator("#count-union")).ToHaveTextAsync("1");
    }
}
