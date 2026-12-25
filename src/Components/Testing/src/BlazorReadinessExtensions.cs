// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Waits until Blazor is ready for a test to interact with a page.
/// </summary>
/// <remarks>
/// A server can render a page, for example with prerendering, before Blazor makes it interactive. Until the interactive
/// renderer has rendered a component, Blazor ignores the clicks and other events of its elements, so a test that
/// interacts with them too early fails at random. These methods observe what Blazor does in the page, so they don't
/// depend on timing.
/// </remarks>
/// <example>
/// <code>
/// await page.GotoAsync(url);
/// var increment = page.GetByRole(AriaRole.Button, new() { Name = "Increment" });
/// await increment.WaitForInteractiveAsync();
/// await increment.ClickAsync();
/// </code>
/// </example>
public static class BlazorReadinessExtensions
{
    // Waits in the page until Blazor handles the events of the element, the element leaves the document, or the time is
    // up, and then explains what Blazor still has to do.
    private const string WaitUntilInteractiveScript = """
        (element, timeoutMs) => new Promise(resolve => {
          // The start comment of an interactive root component, before Blazor has found it ('Blazor:{...}') and after
          // ('bl-root'). Blazor replaces its text with '!' when its renderer renders the component for the first time.
          const unrenderedRootComment = /^(?:bl-root|\s*Blazor:\s*\{.*"type"\s*:.*)$/s;
          const componentKinds = { server: 'Server', webassembly: 'WebAssembly', auto: 'Auto' };
          const reconnectionClasses = [
            'components-reconnect-show', 'components-reconnect-retrying', 'components-reconnect-failed',
            'components-reconnect-paused', 'components-reconnect-resume-failed', 'components-reconnect-rejected',
          ];
          let isDone = false;

          // While the circuit is disconnected, Blazor shows its reconnection UI and ignores the events of the components
          // that the circuit renders. The UI has this ID unless the app configures another one.
          function getReconnectionState() {
            const display = document.getElementById('components-reconnect-modal');
            if (!display) {
              return null;
            }

            return reconnectionClasses.find(name => display.classList.contains(name)) ??
              (display.shadowRoot?.querySelector('.components-reconnect-visible') ? 'components-reconnect-visible' : null);
          }

          // Blazor dispatches an event to the handlers that an interactive renderer added to the element and its
          // ancestors, which it keeps in a property of each element.
          function isInteractive() {
            if (getReconnectionState()) {
              return false;
            }

            for (let node = element; node; node = node.parentNode ?? node.host) {
              if (Object.keys(node).some(key => key.startsWith('_blazorEvents_'))) {
                return true;
              }
            }

            return false;
          }

          // Blazor keeps the descriptor of a root component in the text of its start comment until it finds the
          // component, and in a property of the comment after.
          function getDescriptor(comment) {
            const text = comment.textContent;
            if (/^\s*Blazor:/.test(text)) {
              try {
                return JSON.parse(text.substring(text.indexOf('{')));
              } catch {
                return null;
              }
            }

            for (const symbol of Object.getOwnPropertySymbols(comment)) {
              const value = comment[symbol];
              if (value && typeof value === 'object' && value.start === comment && typeof value.type === 'string') {
                return value;
              }
            }

            return null;
          }

          function describePendingWork() {
            if (document.readyState === 'loading') {
              return ['The page is loading.'];
            }

            if (!window.Blazor) {
              return [Array.from(document.scripts).some(script => /\/_framework\/blazor\.[^/]*js/.test(script.src))
                ? 'The Blazor script hasn\'t run.'
                : 'The page has no Blazor script.'];
            }

            const pending = [];
            const walker = document.createTreeWalker(document, NodeFilter.SHOW_COMMENT);
            for (let comment = walker.nextNode(); comment; comment = walker.nextNode()) {
              if (unrenderedRootComment.test(comment.textContent)) {
                const descriptor = getDescriptor(comment);
                const kind = componentKinds[descriptor?.type];
                const name = descriptor?.typeName ? ` '${descriptor.typeName}'` : '';
                pending.push(kind
                  ? `The ${kind} component${name} hasn't rendered interactively.`
                  : 'An interactive root component hasn\'t rendered.');
              }
            }

            const reconnection = getReconnectionState();
            if (reconnection) {
              pending.push(`The circuit is disconnected, and Blazor shows its reconnection UI (${reconnection}).`);
            }

            const errorUi = document.getElementById('blazor-error-ui');
            if (errorUi && getComputedStyle(errorUi).display !== 'none') {
              pending.push('Blazor shows its error UI.');
            }

            return pending;
          }

          function finish(result) {
            isDone = true;
            observer.disconnect();
            clearInterval(interval);
            clearTimeout(timer);
            resolve(result);
          }

          function check() {
            if (isDone) {
              return;
            }

            if (!element.isConnected) {
              finish({ status: 'detached' });
            } else if (isInteractive()) {
              finish({ status: 'interactive' });
            }
          }

          // Rendering the element and the reconnection UI change the document. The interval covers a render that adds
          // the element's event handlers without changing the document.
          const observer = new MutationObserver(check);
          observer.observe(document, { subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ['class', 'style'] });
          const interval = setInterval(check, 100);
          const timer = setTimeout(() => finish({ status: 'timeout', pending: describePendingWork() }), timeoutMs);
          check();
        })
        """;

    /// <summary>
    /// Waits until Blazor dispatches the events of the element that <paramref name="locator"/> finds: an interactive
    /// component on the page has rendered it with an event handler on the element or one of its ancestors, and the
    /// circuit, if the page has one, is connected.
    /// </summary>
    /// <remarks>
    /// Use it before the test interacts with an element that the server rendered, for example with prerendering, or
    /// when only part of the page has to be interactive, for example while another component still waits for the
    /// WebAssembly runtime. The first interactive render can replace the element that the server rendered, so the
    /// method finds the element again until it's interactive. It doesn't check whether the element is enabled. While
    /// the circuit reconnects, no element is interactive.
    /// </remarks>
    /// <param name="locator">The locator of one element.</param>
    /// <param name="timeout">How long to wait. The default is 15 seconds.</param>
    /// <returns>A task that completes when the element is interactive.</returns>
    /// <exception cref="TimeoutException">
    /// The element isn't interactive in time. The message lists what Blazor still has to do.
    /// </exception>
    public static async Task WaitForInteractiveAsync(this ILocator locator, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(locator);

        var actualTimeout = timeout ?? WaitTimeouts.Default;
        var deadline = Stopwatch.GetTimestamp() + (long)(actualTimeout.TotalSeconds * Stopwatch.Frequency);
        while (true)
        {
            var result = await EvaluateUntilDoneAsync(locator, deadline).ConfigureAwait(false);
            switch (result.GetProperty("status").GetString())
            {
                case "interactive":
                    return;
                case "detached" when GetRemaining(deadline) > TimeSpan.Zero:
                    // The interactive render replaced the element, so find it again.
                    continue;
                default:
                    throw CreateTimeoutException(
                        result,
                        $"The element of {locator} wasn't interactive within {actualTimeout.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)} seconds.");
            }
        }
    }

    // Runs the wait in the page again when a navigation replaces the document that it runs in, until it finishes.
    private static async Task<JsonElement> EvaluateUntilDoneAsync(ILocator locator, long deadline)
    {
        while (true)
        {
            var remaining = GetRemaining(deadline);
            try
            {
                return await locator.EvaluateAsync<JsonElement>(
                    WaitUntilInteractiveScript,
                    Math.Max(0, Math.Floor(remaining.TotalMilliseconds)),
                    new() { Timeout = (float)Math.Max(1, remaining.TotalMilliseconds) }).ConfigureAwait(false);
            }
            catch (PlaywrightException exception) when (IsNavigation(exception) && GetRemaining(deadline) > TimeSpan.Zero)
            {
            }
            catch (TimeoutException) when (GetRemaining(deadline) <= TimeSpan.Zero)
            {
                // The locator didn't find its element in time.
                return JsonDocument.Parse("""{ "status": "timeout", "pending": [] }""").RootElement;
            }
        }
    }

    private static bool IsNavigation(PlaywrightException exception)
        => exception.Message.Contains("Execution context was destroyed", StringComparison.Ordinal) ||
            exception.Message.Contains("Cannot find context with specified id", StringComparison.Ordinal) ||
            exception.Message.Contains("navigation", StringComparison.OrdinalIgnoreCase);

    private static TimeoutException CreateTimeoutException(JsonElement result, string message)
    {
        var builder = new StringBuilder(message);
        if (result.TryGetProperty("pending", out var pending) && pending.GetArrayLength() > 0)
        {
            builder.Append(" Blazor still had to do this:");
            foreach (var work in pending.EnumerateArray())
            {
                builder.AppendLine().Append("  ").Append(work.GetString());
            }
        }

        return new TimeoutException(builder.ToString());
    }

    private static TimeSpan GetRemaining(long deadline)
        => TimeSpan.FromSeconds((double)(deadline - Stopwatch.GetTimestamp()) / Stopwatch.Frequency);
}
