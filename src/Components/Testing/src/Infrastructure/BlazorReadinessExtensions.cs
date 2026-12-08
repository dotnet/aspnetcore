// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

/// <summary>
/// Waits until a Blazor page is ready for a test to interact with it.
/// </summary>
/// <remarks>
/// <para>
/// A server can render a page, for example with prerendering, before Blazor makes it interactive. Until the interactive
/// renderer has rendered a component, Blazor ignores the clicks and other events of its elements, so a test that
/// interacts with them too early fails at random. These methods wait for what Blazor reports about the page, so they
/// don't depend on timing.
/// </para>
/// <para>
/// A page is ready when it has loaded, including the content that the server streams, Blazor has started, no
/// enhanced navigation is in progress, and the interactive renderer of every interactive component on the page has
/// rendered it and is connected. A page without Blazor is ready once it has loaded. Readiness doesn't wait for what
/// components do after they render, such as loading data, so assert on that content with Playwright's assertions.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// await page.GotoAsync(url);
/// await page.WaitForBlazorReadyAsync();
/// await page.GetByRole(AriaRole.Button, new() { Name = "Increment" }).ClickAsync();
///
/// var navigation = await page.RunAndWaitForBlazorNavigationAsync(() => page.GetByText("Next").ClickAsync());
/// Assert.AreEqual(BlazorNavigationKind.Enhanced, navigation.Kind);
/// </code>
/// </example>
public static class BlazorReadinessExtensions
{
    // Covers downloading the WebAssembly runtime, like Playwright's default timeout for navigations.
    internal static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    private const int MaxConsoleErrorsInExceptions = 5;

    // Installed lazily in each document. The waits run when Blazor reports that its pending work changed, or the
    // document or the location changes, so they don't poll.
    private const string HelperScript = """
        (globalThis.__componentsTestingReadiness ??= (() => {
          const blazorScript = /\/_framework\/blazor\.(?:web|webassembly|server|webview)(?:\.[^/?]+)?\.js(?:\?.*)?$/;
          const navigation = { enhancedStarted: 0, subscribedTo: null };

          function subscribeToNavigation() {
            const blazor = window.Blazor;
            if (blazor?.addEventListener && navigation.subscribedTo !== blazor) {
              navigation.subscribedTo = blazor;
              blazor.addEventListener('enhancednavigationstart', () => navigation.enhancedStarted++);
            }
          }

          // The descriptions of what keeps the page from being ready, or null if Blazor doesn't report it.
          function getPendingWork() {
            if (document.readyState === 'loading') {
              return ['The page is loading.'];
            }

            const blazor = window.Blazor;
            if (!blazor) {
              return Array.from(document.scripts).some(script => blazorScript.test(script.src))
                ? ['The Blazor script hasn\'t run.']
                : [];
            }

            const readiness = blazor._internal?.readiness;
            return readiness ? readiness.getPendingWork().map(work => work.description) : null;
          }

          function describePendingWork() {
            const pending = getPendingWork() ?? [];
            const errorUi = document.getElementById('blazor-error-ui');
            if (errorUi && getComputedStyle(errorUi).display !== 'none') {
              pending.push('Blazor shows its error UI.');
            }

            return pending;
          }

          // Runs the check whenever its result can change, until it returns a result or the time is up.
          function waitFor(check, timeoutMs, onTimeout) {
            return new Promise(resolve => {
              let readiness = null;
              let done = false;
              const scripts = Array.from(document.scripts).filter(script => blazorScript.test(script.src));
              const events = [[document, 'DOMContentLoaded'], [window, 'load'], [window, 'hashchange'], [window, 'popstate']];
              const finish = result => {
                done = true;
                clearTimeout(timer);
                events.forEach(([target, name]) => target.removeEventListener(name, run));
                scripts.forEach(script => script.removeEventListener('load', run));
                readiness?.removeListener(run);
                resolve(result);
              };
              const run = () => {
                if (done) {
                  return;
                }

                const current = window.Blazor?._internal?.readiness ?? null;
                if (current && current !== readiness) {
                  readiness?.removeListener(run);
                  readiness = current;
                  readiness.addListener(run);
                }

                subscribeToNavigation();
                const result = check();
                if (result) {
                  finish(result);
                }
              };

              events.forEach(([target, name]) => target.addEventListener(name, run));
              scripts.forEach(script => script.addEventListener('load', run));
              const timer = setTimeout(() => finish(onTimeout()), timeoutMs);
              run();
            });
          }

          const timedOut = () => ({ status: 'timeout', pending: describePendingWork() });

          return {
            waitUntilReady: timeoutMs => waitFor(() => {
              const pending = getPendingWork();
              return pending === null ? { status: 'unsupported' } : pending.length === 0 ? { status: 'ready' } : null;
            }, timeoutMs, timedOut),

            waitUntilInteractive: (element, timeoutMs) => waitFor(() => {
              if (!element.isConnected) {
                return { status: 'detached' };
              }

              const blazor = window.Blazor;
              if (blazor && !blazor._internal?.readiness) {
                return { status: 'unsupported' };
              }

              return blazor?._internal.readiness.isInteractive(element) ? { status: 'interactive' } : null;
            }, timeoutMs, timedOut),

            startNavigation: () => {
              subscribeToNavigation();
              return { timeOrigin: performance.timeOrigin, url: location.href, enhancedStarted: navigation.enhancedStarted };
            },

            waitForNavigation: (start, timeoutMs) => {
              const isNewDocument = performance.timeOrigin !== start.timeOrigin;
              const getKind = () => isNewDocument ? 'FullPageLoad'
                : navigation.enhancedStarted > start.enhancedStarted ? 'Enhanced'
                : location.href !== start.url ? 'SameDocument'
                : null;
              return waitFor(() => {
                const pending = getPendingWork();
                if (pending === null) {
                  return { status: 'unsupported' };
                }

                const kind = getKind();
                return kind && pending.length === 0 ? { status: 'navigated', kind, url: location.href } : null;
              }, timeoutMs, () => ({ ...timedOut(), navigated: getKind() !== null }));
            },
          };
        })())
        """;

    /// <summary>
    /// Waits until the page that <paramref name="page"/> shows is ready for interaction.
    /// </summary>
    /// <remarks>
    /// The wait applies to the document that the page shows when the wait starts, or loads while it waits. After an
    /// action that navigates, use <see cref="RunAndWaitForBlazorNavigationAsync(IPage, Func{Task}, TimeSpan?)"/>
    /// instead, so that the wait doesn't finish on the page before the navigation.
    /// </remarks>
    /// <param name="page">The page.</param>
    /// <param name="timeout">How long to wait. The default is 30 seconds.</param>
    /// <exception cref="TimeoutException">The page isn't ready in time. The message lists what Blazor still has to do.</exception>
    public static async Task WaitForBlazorReadyAsync(this IPage page, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(page);

        var actualTimeout = timeout ?? DefaultTimeout;
        var result = await EvaluateUntilDoneAsync(
            remaining => page.EvaluateAsync<JsonElement>(
                $"timeoutMs => {HelperScript}.waitUntilReady(timeoutMs)",
                ToMilliseconds(remaining)),
            actualTimeout).ConfigureAwait(false);

        if (GetStatus(result) != "ready")
        {
            throw await CreateExceptionAsync(page, result, $"The page wasn't ready for interaction within {FormatTimeout(actualTimeout)}.").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Runs <paramref name="action"/>, waits for the navigation that it causes, and then waits until the page that it
    /// navigated to is ready for interaction.
    /// </summary>
    /// <remarks>
    /// The navigation can be an enhanced navigation, a full page load, or a change of the URL within the document. In
    /// the last case, for example a navigation of an interactive router, the router renders the new page after the
    /// URL changes, so assert on its content.
    /// </remarks>
    /// <param name="page">The page.</param>
    /// <param name="action">The action that navigates, such as clicking a link or submitting a form.</param>
    /// <param name="timeout">How long to wait for the navigation and the page. The default is 30 seconds.</param>
    /// <returns>The navigation.</returns>
    /// <exception cref="TimeoutException">The action didn't navigate, or the page isn't ready in time.</exception>
    public static async Task<BlazorNavigation> RunAndWaitForBlazorNavigationAsync(this IPage page, Func<Task> action, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(action);

        var actualTimeout = timeout ?? DefaultTimeout;
        var start = await page.EvaluateAsync<string>($"() => JSON.stringify({HelperScript}.startNavigation())").ConfigureAwait(false);
        await action().ConfigureAwait(false);

        var result = await EvaluateUntilDoneAsync(
            remaining => page.EvaluateAsync<JsonElement>(
                $"({{ start, timeoutMs }}) => {HelperScript}.waitForNavigation(JSON.parse(start), timeoutMs)",
                new { start, timeoutMs = ToMilliseconds(remaining) }),
            actualTimeout).ConfigureAwait(false);

        if (GetStatus(result) != "navigated")
        {
            var navigated = result.TryGetProperty("navigated", out var value) && value.GetBoolean();
            throw await CreateExceptionAsync(
                page,
                result,
                navigated
                    ? $"The page that the action navigated to wasn't ready for interaction within {FormatTimeout(actualTimeout)}."
                    : $"The action didn't navigate within {FormatTimeout(actualTimeout)}.").ConfigureAwait(false);
        }

        return new BlazorNavigation(
            Enum.Parse<BlazorNavigationKind>(result.GetProperty("kind").GetString()!),
            result.GetProperty("url").GetString()!);
    }

    /// <summary>
    /// Waits until Blazor dispatches the events of the element that <paramref name="locator"/> finds: an interactive
    /// component on the page has rendered it, and its renderer is connected.
    /// </summary>
    /// <remarks>
    /// Use it when only part of the page has to be interactive, for example while another component still waits for
    /// the WebAssembly runtime. The first interactive render can replace the element that the server rendered, so the
    /// method finds the element again until it's interactive. It doesn't check whether the element itself handles an
    /// event or is enabled.
    /// </remarks>
    /// <param name="locator">The locator of one element.</param>
    /// <param name="timeout">How long to wait. The default is 30 seconds.</param>
    /// <exception cref="TimeoutException">The element isn't interactive in time.</exception>
    public static async Task WaitForInteractiveAsync(this ILocator locator, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(locator);

        var actualTimeout = timeout ?? DefaultTimeout;
        var deadline = Stopwatch.GetTimestamp() + (long)(actualTimeout.TotalSeconds * Stopwatch.Frequency);
        while (true)
        {
            var remaining = GetRemaining(deadline);
            var result = await EvaluateUntilDoneAsync(
                remaining => locator.EvaluateAsync<JsonElement>(
                    $"(element, timeoutMs) => {HelperScript}.waitUntilInteractive(element, timeoutMs)",
                    ToMilliseconds(remaining),
                    new() { Timeout = (float)Math.Max(1, remaining.TotalMilliseconds) }),
                remaining).ConfigureAwait(false);

            switch (GetStatus(result))
            {
                case "interactive":
                    return;
                case "detached" when GetRemaining(deadline) > TimeSpan.Zero:
                    // The interactive render replaced the element, so find it again.
                    continue;
                default:
                    throw await CreateExceptionAsync(
                        locator.Page,
                        result,
                        $"The element of {locator} wasn't interactive within {FormatTimeout(actualTimeout)}.").ConfigureAwait(false);
            }
        }
    }

    // Runs a wait in the page again when a navigation replaces the document that it runs in, until it finishes.
    private static async Task<JsonElement> EvaluateUntilDoneAsync(Func<TimeSpan, Task<JsonElement>> evaluate, TimeSpan timeout)
    {
        var deadline = Stopwatch.GetTimestamp() + (long)(timeout.TotalSeconds * Stopwatch.Frequency);
        while (true)
        {
            try
            {
                return await evaluate(GetRemaining(deadline)).ConfigureAwait(false);
            }
            catch (PlaywrightException exception) when (IsNavigation(exception) && GetRemaining(deadline) > TimeSpan.Zero)
            {
            }
            catch (TimeoutException) when (GetRemaining(deadline) <= TimeSpan.Zero)
            {
                // A locator didn't find its element in time.
                return JsonDocument.Parse("""{ "status": "timeout", "pending": [] }""").RootElement;
            }
        }
    }

    private static bool IsNavigation(PlaywrightException exception)
        => exception.Message.Contains("Execution context was destroyed", StringComparison.Ordinal) ||
            exception.Message.Contains("Cannot find context with specified id", StringComparison.Ordinal) ||
            exception.Message.Contains("navigation", StringComparison.OrdinalIgnoreCase);

    private static string? GetStatus(JsonElement result) => result.GetProperty("status").GetString();

    private static async Task<Exception> CreateExceptionAsync(IPage page, JsonElement result, string message)
    {
        if (GetStatus(result) == "unsupported")
        {
            return new NotSupportedException(
                "The page's Blazor doesn't report when it's ready for interaction. Use a version of Blazor that matches the version of Microsoft.AspNetCore.Components.Testing.");
        }

        var builder = new StringBuilder(message);
        if (result.TryGetProperty("pending", out var pending) && pending.GetArrayLength() > 0)
        {
            builder.Append(" Blazor still had to do this:");
            foreach (var work in pending.EnumerateArray())
            {
                builder.AppendLine().Append("  ").Append(work.GetString());
            }
        }

        if (BrowserConsoleExtensions.TryGetRecordedBrowserConsole(page.Context) is { } console)
        {
            var errors = (await console.GetMessagesAsync().ConfigureAwait(false))
                .Where(entry => entry.Level is BrowserConsoleLevel.Error)
                .TakeLast(MaxConsoleErrorsInExceptions)
                .ToArray();
            if (errors.Length > 0)
            {
                builder.AppendLine().Append(CultureInfo.InvariantCulture, $"The last {errors.Length} errors in the browser console:");
                foreach (var error in errors)
                {
                    builder.AppendLine().Append("  ").Append(error.ToString().ReplaceLineEndings(Environment.NewLine + "    "));
                }
            }
        }

        return new TimeoutException(builder.ToString());
    }

    private static TimeSpan GetRemaining(long deadline)
        => TimeSpan.FromSeconds((double)(deadline - Stopwatch.GetTimestamp()) / Stopwatch.Frequency);

    private static double ToMilliseconds(TimeSpan remaining) => Math.Max(0, Math.Floor(remaining.TotalMilliseconds));

    private static string FormatTimeout(TimeSpan timeout) => $"{timeout.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)} seconds";
}
