// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// The console of a browser context: what its pages and workers log to the console, and their uncaught exceptions.
/// </summary>
/// <remarks>
/// <para>
/// Get it with <see cref="BrowserConsoleExtensions.GetBrowserConsole(IBrowserContext)"/>. The contexts that the test
/// base classes create record their console from the start, and the test fails if the browser logs an error that the
/// test doesn't expect (see <see cref="AllowErrorsAttribute"/>).
/// </para>
/// <para>
/// The results don't depend on timing. Waits check what the console has already logged before they wait for new
/// messages. Reads and checks first make sure that everything that the pages logged before the call has arrived, so
/// they don't miss messages that are still on their way to the test. For a step that the test repeats, the
/// <c>RunAndWaitFor…</c> methods only see what the console logs from the start of the action.
/// </para>
/// <para>
/// Blazor logs to the console too: unhandled exceptions, errors that error boundaries catch, and the app's logging in
/// WebAssembly. The level of Blazor's own client-side logging comes from the options of <c>Blazor.start</c> (see
/// <see cref="BlazorStartExtensions"/>).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// await page.ClickAsync("#remove-counter");
/// await browserConsole.WaitForMessageAsync("Counter was disposed");
///
/// await page.ClickAsync("#throw");
/// await browserConsole.WaitForErrorAsync("InvalidOperationException");
///
/// // Each removal logs the same message, so each wait only sees what its click causes.
/// await browserConsole.RunAndWaitForMessageAsync(() => page.ClickAsync("#remove-counter"), "Connection disconnected.");
/// </code>
/// </example>
public sealed partial class BrowserConsole
{
    private static readonly TimeSpan s_flushTimeout = TimeSpan.FromSeconds(30);
    private const int MaxMessagesInExceptions = 20;

    private readonly object _lock = new();
    private readonly IBrowserContext _context;
    private readonly List<BrowserConsoleMessage> _messages = new();
    private readonly List<int> _clearPositions = new();
    private readonly List<Waiter> _waiters = new();
    private readonly List<(string Description, Func<BrowserConsoleMessage, bool> Predicate)> _allowedErrors = new();
    private readonly HashSet<BrowserConsoleMessage> _reportedErrors = new();
    private int _start;

    internal BrowserConsole(IBrowserContext context)
    {
        _context = context;
        context.Console += (_, message) => Add(new(
            BrowserConsoleMessage.GetLevel(message.Type),
            message.Type,
            message.Text,
            // Code without a URL, such as evaluated scripts, has a location like ':0:31'.
            string.IsNullOrEmpty(message.Location) || message.Location.StartsWith(':') ? null : message.Location,
            message.Page));
        context.WebError += (_, error) => Add(new(
            BrowserConsoleLevel.Error,
            BrowserConsoleMessage.UncaughtType,
            error.Error,
            error.Location is { Url.Length: > 0 } location ? $"{location.Url}:{location.Line}:{location.Column}" : null,
            error.Page));
    }

    /// <summary>
    /// Gets the messages that the console has logged since it was last cleared (see <see cref="ClearAsync"/>).
    /// </summary>
    /// <returns>The messages, in the order that they arrived.</returns>
    public async Task<IReadOnlyList<BrowserConsoleMessage>> GetMessagesAsync()
    {
        await FlushAsync().ConfigureAwait(false);
        lock (_lock)
        {
            return _messages.Skip(_start).ToArray();
        }
    }

    /// <summary>
    /// Clears the console, so that later reads, waits, and <see cref="AssertNoUnexpectedErrorsAsync"/> only see what
    /// the console logs from now on.
    /// </summary>
    /// <remarks>
    /// The check for unexpected errors at the end of the test still covers the whole test, and the console that is
    /// saved when a test fails still contains everything.
    /// </remarks>
    public async Task ClearAsync()
    {
        await FlushAsync().ConfigureAwait(false);
        lock (_lock)
        {
            _start = _messages.Count;
            _clearPositions.Add(_start);
        }
    }

    /// <summary>
    /// Waits until the console logs a message that contains <paramref name="text"/>, or returns the first such message
    /// since the console was last cleared.
    /// </summary>
    /// <param name="text">The text to find in the message.</param>
    /// <param name="timeout">How long to wait. The default is 15 seconds.</param>
    /// <returns>The message.</returns>
    public Task<BrowserConsoleMessage> WaitForMessageAsync(string text, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return WaitForAsync(message => message.Text.Contains(text, StringComparison.Ordinal), $"a message containing \"{text}\"", timeout);
    }

    /// <summary>
    /// Waits until the console logs a message that matches <paramref name="text"/>, or returns the first such message
    /// since the console was last cleared.
    /// </summary>
    /// <param name="text">The pattern for the message.</param>
    /// <param name="timeout">How long to wait. The default is 15 seconds.</param>
    /// <returns>The message.</returns>
    public Task<BrowserConsoleMessage> WaitForMessageAsync(Regex text, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return WaitForAsync(message => text.IsMatch(message.Text), $"a message matching /{text}/", timeout);
    }

    /// <summary>
    /// Waits until the console logs a message for which <paramref name="predicate"/> returns <see langword="true"/>,
    /// or returns the first such message since the console was last cleared.
    /// </summary>
    /// <param name="predicate">The condition for the message.</param>
    /// <param name="timeout">How long to wait. The default is 15 seconds.</param>
    /// <returns>The message.</returns>
    public Task<BrowserConsoleMessage> WaitForMessageAsync(Func<BrowserConsoleMessage, bool> predicate, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return WaitForAsync(predicate, "a message that matches the condition", timeout);
    }

    /// <summary>
    /// Expects errors that contain <paramref name="text"/>, and waits until the console logs one, or returns the first
    /// one since the console was last cleared.
    /// </summary>
    /// <remarks>
    /// Every error that contains <paramref name="text"/> is expected from now on, including ones that the console logged
    /// before (see <see cref="AllowErrors(string)"/>).
    /// </remarks>
    /// <param name="text">The text to find in the error.</param>
    /// <param name="timeout">How long to wait. The default is 15 seconds.</param>
    /// <returns>The error.</returns>
    public Task<BrowserConsoleMessage> WaitForErrorAsync(string text, TimeSpan? timeout = null)
    {
        AllowErrors(text);
        return WaitForAsync(
            message => message.Level is BrowserConsoleLevel.Error && message.Text.Contains(text, StringComparison.Ordinal),
            $"an error containing \"{text}\"",
            timeout);
    }

    /// <summary>
    /// Expects errors that match <paramref name="text"/>, and waits until the console logs one, or returns the first
    /// one since the console was last cleared.
    /// </summary>
    /// <remarks>
    /// Every error that matches <paramref name="text"/> is expected from now on, including ones that the console logged
    /// before (see <see cref="AllowErrors(Regex)"/>).
    /// </remarks>
    /// <param name="text">The pattern for the error.</param>
    /// <param name="timeout">How long to wait. The default is 15 seconds.</param>
    /// <returns>The error.</returns>
    public Task<BrowserConsoleMessage> WaitForErrorAsync(Regex text, TimeSpan? timeout = null)
    {
        AllowErrors(text);
        return WaitForAsync(
            message => message.Level is BrowserConsoleLevel.Error && text.IsMatch(message.Text),
            $"an error matching /{text}/",
            timeout);
    }

    /// <summary>
    /// Runs <paramref name="action"/>, and waits until the console logs a message that contains <paramref name="text"/>
    /// from the start of the action.
    /// </summary>
    /// <remarks>
    /// Messages that the console logged before the action don't count, whether or not the console was cleared, so the
    /// method suits a step that the test repeats.
    /// </remarks>
    /// <param name="action">The action that makes the page log the message.</param>
    /// <param name="text">The text to find in the message.</param>
    /// <param name="timeout">How long to wait after the action. The default is 15 seconds.</param>
    /// <returns>The message.</returns>
    public Task<BrowserConsoleMessage> RunAndWaitForMessageAsync(Func<Task> action, string text, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return RunAndWaitForAsync(action, message => message.Text.Contains(text, StringComparison.Ordinal), $"a message containing \"{text}\"", timeout);
    }

    /// <summary>
    /// Runs <paramref name="action"/>, and waits until the console logs a message that matches <paramref name="text"/>
    /// from the start of the action.
    /// </summary>
    /// <remarks>
    /// Messages that the console logged before the action don't count, whether or not the console was cleared.
    /// </remarks>
    /// <param name="action">The action that makes the page log the message.</param>
    /// <param name="text">The pattern for the message.</param>
    /// <param name="timeout">How long to wait after the action. The default is 15 seconds.</param>
    /// <returns>The message.</returns>
    public Task<BrowserConsoleMessage> RunAndWaitForMessageAsync(Func<Task> action, Regex text, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return RunAndWaitForAsync(action, message => text.IsMatch(message.Text), $"a message matching /{text}/", timeout);
    }

    /// <summary>
    /// Runs <paramref name="action"/>, and waits until the console logs a message for which <paramref name="predicate"/>
    /// returns <see langword="true"/>, from the start of the action.
    /// </summary>
    /// <remarks>
    /// Messages that the console logged before the action don't count, whether or not the console was cleared.
    /// </remarks>
    /// <param name="action">The action that makes the page log the message.</param>
    /// <param name="predicate">The condition for the message.</param>
    /// <param name="timeout">How long to wait after the action. The default is 15 seconds.</param>
    /// <returns>The message.</returns>
    public Task<BrowserConsoleMessage> RunAndWaitForMessageAsync(Func<Task> action, Func<BrowserConsoleMessage, bool> predicate, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return RunAndWaitForAsync(action, predicate, "a message that matches the condition", timeout);
    }

    /// <summary>
    /// Expects errors that contain <paramref name="text"/>, runs <paramref name="action"/>, and waits until the console
    /// logs such an error from the start of the action.
    /// </summary>
    /// <remarks>
    /// Errors that the console logged before the action don't count, whether or not the console was cleared. Every error
    /// that contains <paramref name="text"/> is expected from now on (see <see cref="AllowErrors(string)"/>).
    /// </remarks>
    /// <param name="action">The action that makes the page log the error.</param>
    /// <param name="text">The text to find in the error.</param>
    /// <param name="timeout">How long to wait after the action. The default is 15 seconds.</param>
    /// <returns>The error.</returns>
    public Task<BrowserConsoleMessage> RunAndWaitForErrorAsync(Func<Task> action, string text, TimeSpan? timeout = null)
    {
        AllowErrors(text);
        return RunAndWaitForAsync(
            action,
            message => message.Level is BrowserConsoleLevel.Error && message.Text.Contains(text, StringComparison.Ordinal),
            $"an error containing \"{text}\"",
            timeout);
    }

    /// <summary>
    /// Expects errors that match <paramref name="text"/>, runs <paramref name="action"/>, and waits until the console
    /// logs such an error from the start of the action.
    /// </summary>
    /// <remarks>
    /// Errors that the console logged before the action don't count, whether or not the console was cleared. Every error
    /// that matches <paramref name="text"/> is expected from now on (see <see cref="AllowErrors(Regex)"/>).
    /// </remarks>
    /// <param name="action">The action that makes the page log the error.</param>
    /// <param name="text">The pattern for the error.</param>
    /// <param name="timeout">How long to wait after the action. The default is 15 seconds.</param>
    /// <returns>The error.</returns>
    public Task<BrowserConsoleMessage> RunAndWaitForErrorAsync(Func<Task> action, Regex text, TimeSpan? timeout = null)
    {
        AllowErrors(text);
        return RunAndWaitForAsync(
            action,
            message => message.Level is BrowserConsoleLevel.Error && text.IsMatch(message.Text),
            $"an error matching /{text}/",
            timeout);
    }

    /// <summary>
    /// Expects errors that contain <paramref name="text"/>, so that they don't fail the test. The console doesn't have
    /// to log them.
    /// </summary>
    /// <param name="text">The text to find in the error.</param>
    public void AllowErrors(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        AllowErrors($"errors containing \"{text}\"", message => message.Text.Contains(text, StringComparison.Ordinal));
    }

    /// <summary>
    /// Expects errors that match <paramref name="text"/>, so that they don't fail the test. The console doesn't have to
    /// log them.
    /// </summary>
    /// <param name="text">The pattern for the error.</param>
    public void AllowErrors(Regex text)
    {
        ArgumentNullException.ThrowIfNull(text);
        AllowErrors($"errors matching /{text}/", message => text.IsMatch(message.Text));
    }

    /// <summary>
    /// Expects errors for which <paramref name="predicate"/> returns <see langword="true"/>, so that they don't fail the
    /// test. The console doesn't have to log them.
    /// </summary>
    /// <param name="predicate">The condition for the error.</param>
    public void AllowErrors(Func<BrowserConsoleMessage, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        AllowErrors("errors that match a condition", predicate);
    }

    /// <summary>
    /// Throws if the console has logged an error that the test doesn't expect, since it was last cleared.
    /// </summary>
    /// <remarks>
    /// The check covers everything that the pages logged before the call. To check that an operation doesn't log an
    /// error, wait until the operation has finished before you call this method. Errors are expected if the test allows
    /// them (<see cref="AllowErrors(string)"/>, <see cref="AllowErrorsAttribute"/>) or waits for them
    /// (<see cref="WaitForErrorAsync(string, TimeSpan?)"/>). A failed request for <c>/favicon.ico</c> is always
    /// expected: a browser with a visible window requests it for a page that doesn't declare an icon.
    /// </remarks>
    public async Task AssertNoUnexpectedErrorsAsync()
    {
        await FlushAsync().ConfigureAwait(false);
        var errors = GetUnexpectedErrors(sinceClear: true);
        if (errors.Count > 0)
        {
            MarkReported(errors);
            throw new UnexpectedErrorsException(FormatUnexpectedErrors(errors));
        }
    }

    internal void AllowAllErrors() => AllowErrors("all errors", _ => true);

    // The errors of the whole test that it doesn't expect, after the pages have delivered everything they logged.
    internal async Task<IReadOnlyList<BrowserConsoleMessage>> GetUnexpectedErrorsAsync()
    {
        await FlushAsync().ConfigureAwait(false);
        return GetUnexpectedErrors(sinceClear: false);
    }

    // The same, without waiting for the pages, for when they can't respond.
    internal IReadOnlyList<BrowserConsoleMessage> GetReceivedUnexpectedErrors() => GetUnexpectedErrors(sinceClear: false);

    internal static UnexpectedErrorsReport CreateUnexpectedErrorsReport(IReadOnlyList<BrowserConsoleMessage> errors)
        => new(FormatUnexpectedErrors(errors), UnexpectedErrors.Summarize("The browser", errors.Select(error => error.ToString()).ToArray()));

    internal static string FormatUnexpectedErrors(IReadOnlyList<BrowserConsoleMessage> errors)
    {
        var builder = new StringBuilder();
        builder.Append(CultureInfo.InvariantCulture, $"The browser logged {errors.Count} unexpected {(errors.Count == 1 ? "error" : "errors")}:");
        foreach (var error in errors)
        {
            builder.AppendLine().Append("  ").Append(Indent(error.ToString()));
        }

        builder.AppendLine().Append(
            $"If the test causes them on purpose, wait for them with {nameof(BrowserConsole)}.{nameof(WaitForErrorAsync)}, " +
            $"or allow them with {nameof(BrowserConsole)}.{nameof(AllowErrors)} or [AllowErrors].");
        return builder.ToString();
    }

    // Everything that the console logged, with the points where the test cleared it, for the artifacts of a failed test.
    internal string FormatAll()
    {
        var builder = new StringBuilder();
        lock (_lock)
        {
            for (var i = 0; i <= _messages.Count; i++)
            {
                foreach (var _ in _clearPositions.Where(position => position == i))
                {
                    builder.AppendLine("---- cleared ----");
                }

                if (i < _messages.Count)
                {
                    var message = _messages[i];
                    var page = message.Page is { } messagePage ? $" [{messagePage.Url}]" : string.Empty;
                    var unexpected = message.Level is BrowserConsoleLevel.Error && !IsAllowed(message) ? " (unexpected)" : string.Empty;
                    builder.Append(CultureInfo.InvariantCulture, $"{TestTimeline.FormatTime(message.ReceivedAt)}{page}{unexpected} ")
                        .AppendLine(message.ToString());
                }
            }
        }

        return builder.ToString();
    }

    // Everything that the console logged, including what the test cleared, for the timeline of a failed test.
    internal IReadOnlyList<BrowserConsoleMessage> GetAllMessages()
    {
        lock (_lock)
        {
            return _messages.ToArray();
        }
    }

    private void AllowErrors(string description, Func<BrowserConsoleMessage, bool> predicate)
    {
        lock (_lock)
        {
            _allowedErrors.Add((description, predicate));
        }
    }

    private void Add(BrowserConsoleMessage message)
    {
        List<Waiter>? matched = null;
        lock (_lock)
        {
            _messages.Add(message);
            foreach (var waiter in _waiters)
            {
                if (waiter.Matches(message))
                {
                    (matched ??= new()).Add(waiter);
                }
            }

            if (matched is not null)
            {
                _waiters.RemoveAll(matched.Contains);
            }
        }

        if (matched is not null)
        {
            foreach (var waiter in matched)
            {
                waiter.Complete(message);
            }
        }
    }

    // The messages that the pages logged before the action are on the test's side after the flush, so they come before
    // the mark.
    private async Task<BrowserConsoleMessage> RunAndWaitForAsync(
        Func<Task> action, Func<BrowserConsoleMessage, bool> predicate, string description, TimeSpan? timeout)
    {
        ArgumentNullException.ThrowIfNull(action);
        await FlushAsync().ConfigureAwait(false);
        int mark;
        lock (_lock)
        {
            mark = _messages.Count;
        }

        await action().ConfigureAwait(false);
        return await WaitForAsync(predicate, $"{description} after the action", timeout, mark).ConfigureAwait(false);
    }

    private async Task<BrowserConsoleMessage> WaitForAsync(Func<BrowserConsoleMessage, bool> predicate, string description, TimeSpan? timeout, int from = 0)
    {
        var waiter = new Waiter(predicate);
        lock (_lock)
        {
            for (var i = Math.Max(from, _start); i < _messages.Count; i++)
            {
                if (predicate(_messages[i]))
                {
                    return _messages[i];
                }
            }

            _waiters.Add(waiter);
        }

        var actualTimeout = timeout ?? WaitTimeouts.Default;
        try
        {
            return await waiter.Task.WaitAsync(actualTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException(
                $"The browser didn't log {description} within {actualTimeout.TotalSeconds:0.###} seconds.{FormatRecentMessages()}");
        }
        finally
        {
            lock (_lock)
            {
                _waiters.Remove(waiter);
            }
        }
    }

    private List<BrowserConsoleMessage> GetUnexpectedErrors(bool sinceClear)
    {
        lock (_lock)
        {
            return _messages
                .Skip(sinceClear ? _start : 0)
                .Where(message => message.Level is BrowserConsoleLevel.Error && !IsAllowed(message) && !_reportedErrors.Contains(message))
                .ToList();
        }
    }

    // A check that the test called has reported the errors, so the checks after the test don't report them again.
    private void MarkReported(IEnumerable<BrowserConsoleMessage> errors)
    {
        lock (_lock)
        {
            _reportedErrors.UnionWith(errors);
        }
    }

    private bool IsAllowed(BrowserConsoleMessage message)
        => IsFailedFaviconRequest(message) || _allowedErrors.Any(allowed => allowed.Predicate(message));

    // A browser with a visible window requests /favicon.ico for a page that doesn't declare an icon, and logs an error
    // when the app has none. A headless browser doesn't request it, so the error depends on how the browser runs, not on
    // the app.
    private static bool IsFailedFaviconRequest(BrowserConsoleMessage message)
        => message.Type == "error" &&
            message.Text.StartsWith("Failed to load resource", StringComparison.Ordinal) &&
            message.Location is { } location &&
            Uri.TryCreate(TrailingLineAndColumn().Replace(location, string.Empty), UriKind.Absolute, out var url) &&
            url.AbsolutePath == "/favicon.ico";

    [GeneratedRegex(@"(:\d+){1,2}$")]
    private static partial Regex TrailingLineAndColumn();

    private string FormatRecentMessages()
    {
        lock (_lock)
        {
            var count = _messages.Count - _start;
            if (count == 0)
            {
                return " The console hasn't logged anything since it was last cleared.";
            }

            var builder = new StringBuilder();
            builder.Append(CultureInfo.InvariantCulture, $" The last {Math.Min(count, MaxMessagesInExceptions)} of {count} messages since the console was last cleared:");
            foreach (var message in _messages.Skip(Math.Max(_start, _messages.Count - MaxMessagesInExceptions)))
            {
                builder.AppendLine().Append("  ").Append(Indent(message.ToString()));
            }

            return builder.ToString();
        }
    }

    // A round trip to each page: the page has delivered everything that it logged before the call when it answers.
    private async Task FlushAsync()
    {
        foreach (var page in _context.Pages.ToArray())
        {
            await FlushAsync(page).ConfigureAwait(false);
        }
    }

    private static async Task FlushAsync(IPage page)
    {
        for (var attempt = 1; ; attempt++)
        {
            if (page.IsClosed)
            {
                return;
            }

            try
            {
                await page.EvaluateAsync("() => undefined").WaitAsync(s_flushTimeout).ConfigureAwait(false);
                return;
            }
            catch (PlaywrightException) when (page.IsClosed)
            {
                return;
            }
            catch (PlaywrightException exception) when (attempt < 3 && exception.Message.Contains("Execution context was destroyed", StringComparison.Ordinal))
            {
                // The page navigated while it answered. The next attempt waits for the new document.
            }
            catch (TimeoutException)
            {
                throw new TimeoutException(
                    $"The page at '{page.Url}' didn't respond within {s_flushTimeout.TotalSeconds} seconds, so it can't be known what it logged to the console.");
            }
        }
    }

    private static string Indent(string text) => text.ReplaceLineEndings(Environment.NewLine + "    ");

    private sealed class Waiter(Func<BrowserConsoleMessage, bool> predicate)
    {
        private readonly TaskCompletionSource<BrowserConsoleMessage> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<BrowserConsoleMessage> Task => _completion.Task;

        public bool Matches(BrowserConsoleMessage message)
        {
            try
            {
                return predicate(message);
            }
            catch (Exception exception)
            {
                _completion.TrySetException(exception);
                return false;
            }
        }

        public void Complete(BrowserConsoleMessage message) => _completion.TrySetResult(message);
    }
}

