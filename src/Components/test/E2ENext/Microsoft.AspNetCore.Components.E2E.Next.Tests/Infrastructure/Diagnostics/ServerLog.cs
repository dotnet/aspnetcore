// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// What an app logged while a test ran: its framework events, its own logging, and its errors.
/// </summary>
/// <remarks>
/// <para>
/// Get it with <c>GetServerLog(server)</c> on the test base classes, for an app that the test started. The app process
/// records the entries, so tests can observe what happens on the server without access to its services. By default, the
/// log contains the entries that the app logged while it handled the test's requests and circuits
/// (<see cref="ServerLogScope.Test"/>), so other tests and the app's background work can't affect it. The test fails if
/// the app logs an error for it that the test doesn't expect (see <see cref="AllowErrorsAttribute"/>). To
/// observe what the app logs outside of requests, such as unobserved task exceptions, which the log records as errors,
/// give the test an app instance of its own (<see cref="AppStartOptions.Dedicated"/>): its log contains everything.
/// </para>
/// <para>
/// The results don't depend on timing. Reads and checks include everything that the app logged before the call. Waits
/// check what the app has already logged before they wait for new entries, and the app answers as soon as it logs a new
/// entry, so they don't poll. For a step that the test repeats, the <c>RunAndWaitFor…</c> methods only see what the app
/// logs from the start of the action.
/// </para>
/// <para>
/// The app records the levels that its logging configuration allows, usually <see cref="LogLevel.Information"/> and
/// above. To observe debug events, raise the level of their category with
/// <see cref="AppStartOptions.ServerLogLevels"/>.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// await page.ReloadAsync();
/// await serverLog.WaitForEventAsync("CircuitTerminatedGracefully");
///
/// // Each reload logs the same event, so each wait only sees what its reload causes.
/// await serverLog.RunAndWaitForEventAsync(() => page.ReloadAsync(), "CircuitTerminatedGracefully");
/// </code>
/// </example>
public sealed class ServerLog
{
    private const int MaxEntriesInExceptions = 20;

    private readonly IServerLogSource _source;
    private readonly string _session;
    private readonly SemaphoreSlim _readLock = new(1, 1);
    private readonly object _lock = new();
    private readonly List<ServerLogEntry> _entries = new();
    private readonly List<(string Description, Func<ServerLogEntry, bool> Predicate)> _allowedErrors = new();
    private readonly HashSet<ServerLogEntry> _reportedErrors = new();
    private long _cursor;
    private int _start;

    internal ServerLog(IServerLogSource source, string session, ServerLogScope scope, long cursor)
    {
        _source = source;
        _session = session;
        Scope = scope;
        _cursor = cursor;
    }

    /// <summary>Gets which entries the log contains.</summary>
    public ServerLogScope Scope { get; }

    /// <summary>
    /// Gets the entries that the app has logged since the log was last cleared (see <see cref="ClearAsync"/>).
    /// </summary>
    /// <returns>The entries, in the order that the app logged them.</returns>
    public async Task<IReadOnlyList<ServerLogEntry>> GetEntriesAsync()
    {
        await ReadAsync(TimeSpan.Zero).ConfigureAwait(false);
        lock (_lock)
        {
            return _entries.Skip(_start).ToArray();
        }
    }

    /// <summary>
    /// Clears the log, so that later reads, waits, and <see cref="AssertNoUnexpectedErrorsAsync"/> only see what the app
    /// logs from now on.
    /// </summary>
    /// <remarks>
    /// The check for unexpected errors at the end of the test still covers the whole test.
    /// </remarks>
    public async Task ClearAsync()
    {
        await ReadAsync(TimeSpan.Zero).ConfigureAwait(false);
        lock (_lock)
        {
            _start = _entries.Count;
        }
    }

    /// <summary>
    /// Waits until the app logs an entry whose message or exception contains <paramref name="text"/>, or returns the
    /// first such entry since the log was last cleared.
    /// </summary>
    /// <param name="text">The text to find.</param>
    /// <param name="timeout">How long to wait. The default is 15 seconds.</param>
    /// <returns>The entry.</returns>
    public Task<ServerLogEntry> WaitForEntryAsync(string text, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return WaitForAsync(entry => entry.Contains(text), $"an entry containing \"{text}\"", timeout);
    }

    /// <summary>
    /// Waits until the app logs an entry whose message or exception matches <paramref name="text"/>, or returns the
    /// first such entry since the log was last cleared.
    /// </summary>
    /// <param name="text">The pattern for the entry.</param>
    /// <param name="timeout">How long to wait. The default is 15 seconds.</param>
    /// <returns>The entry.</returns>
    public Task<ServerLogEntry> WaitForEntryAsync(Regex text, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return WaitForAsync(entry => entry.Matches(text), $"an entry matching /{text}/", timeout);
    }

    /// <summary>
    /// Waits until the app logs an entry for which <paramref name="predicate"/> returns <see langword="true"/>, or
    /// returns the first such entry since the log was last cleared.
    /// </summary>
    /// <param name="predicate">The condition for the entry.</param>
    /// <param name="timeout">How long to wait. The default is 15 seconds.</param>
    /// <returns>The entry.</returns>
    public Task<ServerLogEntry> WaitForEntryAsync(Func<ServerLogEntry, bool> predicate, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return WaitForAsync(predicate, "an entry that matches the condition", timeout);
    }

    /// <summary>
    /// Waits until the app logs the event named <paramref name="eventName"/>, such as
    /// <c>CircuitTerminatedGracefully</c>, or returns the first one since the log was last cleared.
    /// </summary>
    /// <param name="eventName">The name of the event (<see cref="EventId.Name"/>).</param>
    /// <param name="timeout">How long to wait. The default is 15 seconds.</param>
    /// <returns>The entry.</returns>
    public Task<ServerLogEntry> WaitForEventAsync(string eventName, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(eventName);
        return WaitForAsync(entry => entry.EventId.Name == eventName, $"the event '{eventName}'", timeout);
    }

    /// <summary>
    /// Expects errors whose message or exception contains <paramref name="text"/>, and waits until the app logs one, or
    /// returns the first one since the log was last cleared.
    /// </summary>
    /// <remarks>
    /// Every error that contains <paramref name="text"/> is expected from now on, including ones that the app logged
    /// before (see <see cref="AllowErrors(string)"/>).
    /// </remarks>
    /// <param name="text">The text to find in the error.</param>
    /// <param name="timeout">How long to wait. The default is 15 seconds.</param>
    /// <returns>The error.</returns>
    public Task<ServerLogEntry> WaitForErrorAsync(string text, TimeSpan? timeout = null)
    {
        AllowErrors(text);
        return WaitForAsync(entry => IsError(entry) && entry.Contains(text), $"an error containing \"{text}\"", timeout);
    }

    /// <summary>
    /// Expects errors whose message or exception matches <paramref name="text"/>, and waits until the app logs one, or
    /// returns the first one since the log was last cleared.
    /// </summary>
    /// <remarks>
    /// Every error that matches <paramref name="text"/> is expected from now on, including ones that the app logged
    /// before (see <see cref="AllowErrors(Regex)"/>).
    /// </remarks>
    /// <param name="text">The pattern for the error.</param>
    /// <param name="timeout">How long to wait. The default is 15 seconds.</param>
    /// <returns>The error.</returns>
    public Task<ServerLogEntry> WaitForErrorAsync(Regex text, TimeSpan? timeout = null)
    {
        AllowErrors(text);
        return WaitForAsync(entry => IsError(entry) && entry.Matches(text), $"an error matching /{text}/", timeout);
    }

    /// <summary>
    /// Runs <paramref name="action"/>, and waits until the app logs an entry whose message or exception contains
    /// <paramref name="text"/>, from the start of the action.
    /// </summary>
    /// <remarks>
    /// Entries that the app logged before the action don't count, whether or not the log was cleared, so the method
    /// suits a step that the test repeats.
    /// </remarks>
    /// <param name="action">The action that makes the app log the entry.</param>
    /// <param name="text">The text to find.</param>
    /// <param name="timeout">How long to wait after the action. The default is 15 seconds.</param>
    /// <returns>The entry.</returns>
    public Task<ServerLogEntry> RunAndWaitForEntryAsync(Func<Task> action, string text, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return RunAndWaitForAsync(action, entry => entry.Contains(text), $"an entry containing \"{text}\"", timeout);
    }

    /// <summary>
    /// Runs <paramref name="action"/>, and waits until the app logs an entry whose message or exception matches
    /// <paramref name="text"/>, from the start of the action.
    /// </summary>
    /// <remarks>
    /// Entries that the app logged before the action don't count, whether or not the log was cleared.
    /// </remarks>
    /// <param name="action">The action that makes the app log the entry.</param>
    /// <param name="text">The pattern for the entry.</param>
    /// <param name="timeout">How long to wait after the action. The default is 15 seconds.</param>
    /// <returns>The entry.</returns>
    public Task<ServerLogEntry> RunAndWaitForEntryAsync(Func<Task> action, Regex text, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return RunAndWaitForAsync(action, entry => entry.Matches(text), $"an entry matching /{text}/", timeout);
    }

    /// <summary>
    /// Runs <paramref name="action"/>, and waits until the app logs an entry for which <paramref name="predicate"/>
    /// returns <see langword="true"/>, from the start of the action.
    /// </summary>
    /// <remarks>
    /// Entries that the app logged before the action don't count, whether or not the log was cleared.
    /// </remarks>
    /// <param name="action">The action that makes the app log the entry.</param>
    /// <param name="predicate">The condition for the entry.</param>
    /// <param name="timeout">How long to wait after the action. The default is 15 seconds.</param>
    /// <returns>The entry.</returns>
    public Task<ServerLogEntry> RunAndWaitForEntryAsync(Func<Task> action, Func<ServerLogEntry, bool> predicate, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return RunAndWaitForAsync(action, predicate, "an entry that matches the condition", timeout);
    }

    /// <summary>
    /// Runs <paramref name="action"/>, and waits until the app logs the event named <paramref name="eventName"/>, such
    /// as <c>CircuitTerminatedGracefully</c>, from the start of the action.
    /// </summary>
    /// <remarks>
    /// Events that the app logged before the action don't count, whether or not the log was cleared.
    /// </remarks>
    /// <param name="action">The action that makes the app log the event.</param>
    /// <param name="eventName">The name of the event (<see cref="EventId.Name"/>).</param>
    /// <param name="timeout">How long to wait after the action. The default is 15 seconds.</param>
    /// <returns>The entry.</returns>
    public Task<ServerLogEntry> RunAndWaitForEventAsync(Func<Task> action, string eventName, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(eventName);
        return RunAndWaitForAsync(action, entry => entry.EventId.Name == eventName, $"the event '{eventName}'", timeout);
    }

    /// <summary>
    /// Expects errors whose message or exception contains <paramref name="text"/>, runs <paramref name="action"/>, and
    /// waits until the app logs such an error from the start of the action.
    /// </summary>
    /// <remarks>
    /// Errors that the app logged before the action don't count, whether or not the log was cleared. Every error that
    /// contains <paramref name="text"/> is expected from now on (see <see cref="AllowErrors(string)"/>).
    /// </remarks>
    /// <param name="action">The action that makes the app log the error.</param>
    /// <param name="text">The text to find in the error.</param>
    /// <param name="timeout">How long to wait after the action. The default is 15 seconds.</param>
    /// <returns>The error.</returns>
    public Task<ServerLogEntry> RunAndWaitForErrorAsync(Func<Task> action, string text, TimeSpan? timeout = null)
    {
        AllowErrors(text);
        return RunAndWaitForAsync(action, entry => IsError(entry) && entry.Contains(text), $"an error containing \"{text}\"", timeout);
    }

    /// <summary>
    /// Expects errors whose message or exception matches <paramref name="text"/>, runs <paramref name="action"/>, and
    /// waits until the app logs such an error from the start of the action.
    /// </summary>
    /// <remarks>
    /// Errors that the app logged before the action don't count, whether or not the log was cleared. Every error that
    /// matches <paramref name="text"/> is expected from now on (see <see cref="AllowErrors(Regex)"/>).
    /// </remarks>
    /// <param name="action">The action that makes the app log the error.</param>
    /// <param name="text">The pattern for the error.</param>
    /// <param name="timeout">How long to wait after the action. The default is 15 seconds.</param>
    /// <returns>The error.</returns>
    public Task<ServerLogEntry> RunAndWaitForErrorAsync(Func<Task> action, Regex text, TimeSpan? timeout = null)
    {
        AllowErrors(text);
        return RunAndWaitForAsync(action, entry => IsError(entry) && entry.Matches(text), $"an error matching /{text}/", timeout);
    }

    /// <summary>
    /// Expects errors whose message or exception contains <paramref name="text"/>, so that they don't fail the test. The
    /// app doesn't have to log them.
    /// </summary>
    /// <param name="text">The text to find in the error.</param>
    public void AllowErrors(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        AllowErrors($"errors containing \"{text}\"", entry => entry.Contains(text));
    }

    /// <summary>
    /// Expects errors whose message or exception matches <paramref name="text"/>, so that they don't fail the test. The
    /// app doesn't have to log them.
    /// </summary>
    /// <param name="text">The pattern for the error.</param>
    public void AllowErrors(Regex text)
    {
        ArgumentNullException.ThrowIfNull(text);
        AllowErrors($"errors matching /{text}/", entry => entry.Matches(text));
    }

    /// <summary>
    /// Expects errors for which <paramref name="predicate"/> returns <see langword="true"/>, so that they don't fail the
    /// test. The app doesn't have to log them.
    /// </summary>
    /// <param name="predicate">The condition for the error.</param>
    public void AllowErrors(Func<ServerLogEntry, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        AllowErrors("errors that match a condition", predicate);
    }

    /// <summary>
    /// Throws if the app has logged an error for the test that the test doesn't expect, since the log was last cleared.
    /// </summary>
    /// <remarks>
    /// Errors are <see cref="LogLevel.Error"/> and <see cref="LogLevel.Critical"/> entries that the app logged while it
    /// handled the test's requests (<see cref="ServerLogEntry.IsFromTest"/>). The check covers everything that the app
    /// logged before the call, so wait until the operation under test has finished before you call it. Errors are
    /// expected if the test allows them (<see cref="AllowErrors(string)"/>,
    /// <see cref="AllowErrorsAttribute"/>) or waits for them
    /// (<see cref="WaitForErrorAsync(string, TimeSpan?)"/>).
    /// </remarks>
    public async Task AssertNoUnexpectedErrorsAsync()
    {
        await ReadAsync(TimeSpan.Zero).ConfigureAwait(false);
        var errors = GetUnexpectedErrors(sinceClear: true);
        if (errors.Count > 0)
        {
            MarkReported(errors);
            throw new UnexpectedErrorsException(FormatUnexpectedErrors(_source.AppName, errors));
        }
    }

    internal void AllowAllErrors() => AllowErrors("all errors", _ => true);

    // The errors of the whole test that it doesn't expect, after reading everything that the app has logged.
    internal async Task<IReadOnlyList<ServerLogEntry>> GetUnexpectedErrorsAsync()
    {
        await ReadAsync(TimeSpan.Zero).ConfigureAwait(false);
        return GetUnexpectedErrors(sinceClear: false);
    }

    internal string AppName => _source.AppName;

    internal static UnexpectedErrorsReport CreateUnexpectedErrorsReport(string appName, IReadOnlyList<ServerLogEntry> errors)
        => new(
            FormatUnexpectedErrors(appName, errors),
            UnexpectedErrors.Summarize($"The app '{appName}'", errors.Select(error => error.ToString()).ToArray()));

    internal static string FormatUnexpectedErrors(string appName, IReadOnlyList<ServerLogEntry> errors)
    {
        var builder = new StringBuilder();
        builder.Append(CultureInfo.InvariantCulture, $"The app '{appName}' logged {errors.Count} unexpected {(errors.Count == 1 ? "error" : "errors")} for the test:");
        foreach (var error in errors)
        {
            builder.AppendLine().Append("  ").Append(Indent(error.ToString()));
        }

        builder.AppendLine().Append(
            $"If the test causes them on purpose, wait for them with {nameof(ServerLog)}.{nameof(WaitForErrorAsync)}, " +
            $"or allow them with {nameof(ServerLog)}.{nameof(AllowErrors)} or [AllowErrors].");
        return builder.ToString();
    }

    // Everything that the log has read, for the artifacts of a failed test.
    internal async Task<string> FormatAllAsync()
    {
        await ReadAsync(TimeSpan.Zero).ConfigureAwait(false);
        var builder = new StringBuilder();
        lock (_lock)
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                if (i == _start && i > 0)
                {
                    builder.AppendLine("---- cleared ----");
                }

                var entry = _entries[i];
                var marker = Scope is ServerLogScope.App && entry.IsFromTest ? "(test) " : string.Empty;
                var unexpected = IsError(entry) && entry.IsFromTest && !IsAllowed(entry) ? "(unexpected) " : string.Empty;
                builder.Append(TestTimeline.FormatTime(entry.Timestamp)).Append(' ')
                    .Append(marker).Append(unexpected).AppendLine(entry.ToString());
            }
        }

        return builder.ToString();
    }

    // Everything that the log has read, including what the test cleared, for the timeline of a failed test.
    internal async Task<IReadOnlyList<ServerLogEntry>> GetAllEntriesAsync()
    {
        await ReadAsync(TimeSpan.Zero).ConfigureAwait(false);
        lock (_lock)
        {
            return _entries.ToArray();
        }
    }

    private static bool IsError(ServerLogEntry entry) => entry.Level is LogLevel.Error or LogLevel.Critical;

    private void AllowErrors(string description, Func<ServerLogEntry, bool> predicate)
    {
        lock (_lock)
        {
            _allowedErrors.Add((description, predicate));
        }
    }

    private bool IsAllowed(ServerLogEntry entry) => _allowedErrors.Any(allowed => allowed.Predicate(entry));

    private List<ServerLogEntry> GetUnexpectedErrors(bool sinceClear)
    {
        lock (_lock)
        {
            return _entries
                .Skip(sinceClear ? _start : 0)
                .Where(entry => IsError(entry) && entry.IsFromTest && !IsAllowed(entry) && !_reportedErrors.Contains(entry))
                .ToList();
        }
    }

    // A check that the test called has reported the errors, so the checks after the test don't report them again.
    private void MarkReported(IEnumerable<ServerLogEntry> errors)
    {
        lock (_lock)
        {
            _reportedErrors.UnionWith(errors);
        }
    }

    // Reading first puts the entries that the app logged before the action before the mark.
    private async Task<ServerLogEntry> RunAndWaitForAsync(
        Func<Task> action, Func<ServerLogEntry, bool> predicate, string description, TimeSpan? timeout)
    {
        ArgumentNullException.ThrowIfNull(action);
        await ReadAsync(TimeSpan.Zero).ConfigureAwait(false);
        int mark;
        lock (_lock)
        {
            mark = _entries.Count;
        }

        await action().ConfigureAwait(false);
        return await WaitForAsync(predicate, $"{description} after the action", timeout, mark).ConfigureAwait(false);
    }

    private async Task<ServerLogEntry> WaitForAsync(Func<ServerLogEntry, bool> predicate, string description, TimeSpan? timeout, int from = 0)
    {
        var actualTimeout = timeout ?? WaitTimeouts.Default;
        var deadline = DateTime.UtcNow + actualTimeout;
        int checkedCount;
        lock (_lock)
        {
            checkedCount = Math.Max(from, _start);
        }

        while (true)
        {
            lock (_lock)
            {
                for (; checkedCount < _entries.Count; checkedCount++)
                {
                    if (predicate(_entries[checkedCount]))
                    {
                        return _entries[checkedCount];
                    }
                }
            }

            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                throw new TimeoutException(
                    $"The app '{_source.AppName}' didn't log {description} within {actualTimeout.TotalSeconds:0.###} seconds.{FormatRecentEntries()}");
            }

            await ReadAsync(remaining).ConfigureAwait(false);
        }
    }

    // Reads the entries that the app logged after the last read. With a wait, the app answers as soon as it logs one.
    private async Task ReadAsync(TimeSpan wait)
    {
        await _readLock.WaitAsync().ConfigureAwait(false);
        try
        {
            // The app answers when the wait ends, so the extra time only covers the round trip.
            using var cancellation = new CancellationTokenSource(wait + TimeSpan.FromSeconds(30));
            var page = await _source.ReadAsync(_cursor, _session, Scope, wait, cancellation.Token).ConfigureAwait(false);
            lock (_lock)
            {
                _entries.AddRange(page.Entries);
                _cursor = page.Next;
            }
        }
        finally
        {
            _readLock.Release();
        }
    }

    private string FormatRecentEntries()
    {
        lock (_lock)
        {
            var count = _entries.Count - _start;
            if (count == 0)
            {
                return $" The {(Scope is ServerLogScope.Test ? "test's server log" : "server log")} has no entries since it was last cleared.";
            }

            var builder = new StringBuilder();
            builder.Append(CultureInfo.InvariantCulture, $" The last {Math.Min(count, MaxEntriesInExceptions)} of {count} entries since the log was last cleared:");
            foreach (var entry in _entries.Skip(Math.Max(_start, _entries.Count - MaxEntriesInExceptions)))
            {
                builder.AppendLine().Append("  ").Append(Indent(entry.ToString()));
            }

            return builder.ToString();
        }
    }

    private static string Indent(string text) => text.ReplaceLineEndings(Environment.NewLine + "    ");
}
