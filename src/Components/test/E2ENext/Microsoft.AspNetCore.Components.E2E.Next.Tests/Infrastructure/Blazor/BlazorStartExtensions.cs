// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Extension methods that control how Blazor starts in the pages of a browser context.
/// </summary>
/// <remarks>
/// <para>
/// A Blazor app normally starts Blazor automatically with default options, when its Blazor script
/// (<c>blazor.web.js</c>, <c>blazor.webassembly.js</c>, <c>blazor.server.js</c>, or <c>blazor.webview.js</c>) loads.
/// These methods let a test choose the options that the page passes to <c>Blazor.start</c>, or start Blazor itself,
/// without changing the app. Each browser context has its own options, so tests can't affect each other.
/// </para>
/// <code>
/// await context.ConfigureBlazorStartAsync(new BlazorStartOptions
/// {
///     Values = { ["ssr.disableDomPreservation"] = true },
/// });
/// await page.GotoAsync(app.Url);
/// </code>
/// </remarks>
public static class BlazorStartExtensions
{
    private static readonly ConditionalWeakTable<IBrowserContext, object> s_configuredContexts = new();

    // Runs in every document of the context before the page's scripts. When the parser adds the Blazor script, the
    // observer turns off its autostart before it runs, and starts Blazor with the options once it has loaded.
    private const string StartScript = """
        ((options, startManually) => {
            const blazorScript = /\/_framework\/blazor\.(?:web|webassembly|server|webview)(?:\.[^/?]+)?\.js(?:\?.*)?$/;
            let started;
            window.__componentsTestingStartBlazor = () => started ??= Blazor.start(options);
            new MutationObserver(mutations => {
                for (const mutation of mutations) {
                    for (const node of mutation.addedNodes) {
                        if (node instanceof HTMLScriptElement && blazorScript.test(node.src)) {
                            node.setAttribute('autostart', 'false');
                            if (!startManually) {
                                node.addEventListener('load', () => window.__componentsTestingStartBlazor());
                            }
                        }
                    }
                }
            }).observe(document, { childList: true, subtree: true });
        })
        """;

    /// <summary>
    /// Makes the pages of <paramref name="context"/> start Blazor as <paramref name="options"/> say, instead of letting
    /// the Blazor script start it automatically with default options.
    /// </summary>
    /// <remarks>
    /// Call this method before the context loads the app. The options are the object that the page passes to
    /// <c>Blazor.start</c>, so their shape depends on the app's Blazor script; options that are functions aren't
    /// supported. Don't use this method with apps that start Blazor themselves.
    /// </remarks>
    /// <param name="context">The browser context.</param>
    /// <param name="options">
    /// The options for <c>Blazor.start</c>, and whether the test starts Blazor itself with
    /// <see cref="StartBlazorAsync(IPage)"/>.
    /// </param>
    public static async Task ConfigureBlazorStartAsync(this IBrowserContext context, BlazorStartOptions options)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);

        if (!s_configuredContexts.TryAdd(context, new()))
        {
            throw new InvalidOperationException("Blazor start is already configured for this browser context.");
        }

        var optionsJson = options.ToJsonObject().ToJsonString();
        var startManually = options.StartManually is true ? "true" : "false";
        await context.AddInitScriptAsync($"{StartScript}({optionsJson}, {startManually});").ConfigureAwait(false);
    }

    /// <summary>
    /// Starts Blazor in <paramref name="page"/>, whose browser context was configured to start Blazor manually with
    /// <see cref="ConfigureBlazorStartAsync(IBrowserContext, BlazorStartOptions)"/>, and waits until it has started.
    /// </summary>
    /// <param name="page">The page.</param>
    public static async Task StartBlazorAsync(this IPage page)
    {
        ArgumentNullException.ThrowIfNull(page);

        if (!s_configuredContexts.TryGetValue(page.Context, out _))
        {
            throw new InvalidOperationException(
                $"Call {nameof(ConfigureBlazorStartAsync)} with {nameof(BlazorStartOptions.StartManually)} before the page loads, to start Blazor manually.");
        }

        // The Blazor script loads after the document starts, so wait until Blazor exists.
        await using (await page.WaitForFunctionAsync("() => typeof Blazor !== 'undefined'").ConfigureAwait(false))
        {
        }

        await page.EvaluateAsync("() => window.__componentsTestingStartBlazor()").ConfigureAwait(false);
    }
}
