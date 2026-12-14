// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Root components that a Razor page of BlazorE2E.ClassicHost and its layout render with the component tag helper and
// the HTML helper, interactive with Blazor Server or with WebAssembly, prerendered or not. The Selenium tests of
// MultipleComponentsTest (Blazor Server) and ClientRenderingMultpleComponentsTest (WebAssembly). The tests choose their
// own render modes, so they run once.
[TestClass]
[RequiresMixedRenderModes]
[DependsOnConfiguration(ConfigurationDimensions.AutoRenderMode)]
[StartBlazorManually]
public partial class MultipleComponentsTest : PageTest<BlazorE2E.ClassicHost.Program>
{
    // Whether each root component that the page has a marker for is prerendered, in the order of the page: two in the
    // layout, nine in the page (the component that renders statically has no marker), and two in the layout again.
    private static readonly bool[] s_prerenderedComponents =
    [
        false, true,
        true, false, false, false, true, false, true, false, true,
        false, true,
    ];

    [TestMethod]
    [DataRow("server")]
    [DataRow("webassembly")]
    public async Task CanRenderMultipleRootComponents(string mode)
    {
        await Page.GotoAsync($"multiple-components/{mode}");

        // The server renders the components that it prerenders and the one that renders statically. Without a name,
        // a component greets nobody until it's interactive.
        var greetings = await GetGreetingsAsync();
        CollectionAssert.AreEquivalent(
            new[] { "Hello John", "Hello Abraham", "Hello Blue fish", "Hello Blue fish", "Hello", "Hello", "Hello" },
            greetings);
        CollectionAssert.AreEqual(s_prerenderedComponents, await GetMarkersAsync());

        await Page.StartBlazorAsync();
        await Page.WaitForBlazorReadyAsync();

        await Expect(Page.Locator("h3.interactive")).ToHaveCountAsync(7);
        greetings = await GetGreetingsAsync();
        CollectionAssert.AreEquivalent(
            new[]
            {
                "Hello John", "Hello Albert", "Hello Abraham", "Hello Red fish", "Hello Red fish", "Hello Blue fish", "Hello Blue fish",
                "Hello Alfred", "Hello Alfred", "Hello Alfred", "Hello Alfred", "Hello Alfred", "Hello Alfred", "Hello Alfred",
            },
            greetings);
    }

    [TestMethod]
    public async Task DoesNotStartMultipleConnections()
    {
        // Blazor Server connects to the server once for all the components of the page.
        var negotiations = 0;
        Page.Request += (_, request) =>
        {
            if (new Uri(request.Url).AbsolutePath.EndsWith("/_blazor/negotiate", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref negotiations);
            }
        };

        await Page.GotoAsync("multiple-components/server");
        await Page.StartBlazorAsync();
        await Page.WaitForBlazorReadyAsync();
        await Expect(Page.Locator("h3.interactive")).ToHaveCountAsync(7);

        Assert.AreEqual(1, negotiations);
    }

    private async Task<string[]> GetGreetingsAsync()
        => (await Page.Locator(".greet-wrapper .greet").AllInnerTextsAsync()).Select(text => text.Trim()).ToArray();

    // Reads the start markers of the root components in the page's test container. A prerendered component has a
    // prerender ID, which its end marker repeats.
    private Task<bool[]> GetMarkersAsync()
        => Page.Locator("#test-container").EvaluateAsync<bool[]>("""
            container => {
                const prerendered = [];
                const walker = document.createTreeWalker(container, NodeFilter.SHOW_COMMENT);
                while (walker.nextNode()) {
                    const match = /^\s*Blazor:\s*(\{.*\})\s*$/s.exec(walker.currentNode.textContent);
                    const marker = match && JSON.parse(match[1]);
                    if (marker?.type) {
                        prerendered.push(marker.prerenderId != null);
                    }
                }

                return prerendered;
            }
            """);
}
