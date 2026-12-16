// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

// Records what the app logs, in the app process, so that tests can read it through GET /_test/log (see ServerLog).
//
// Each entry is attributed to the test whose request logged it. Browser contexts send their session in a cookie with every
// request, including the WebSocket requests that carry circuits and the beacons that a page sends while it unloads.
// Requests from another app (see TestSessionForwardingFilter) send it in the X-Test-Session header. The middleware maps
// the request's trace
// identifier to the session, and the logger finds the request through the hosting log scope (RequestId), which also
// covers what the app logs on the request's circuit. Entries logged outside a request, such as by background work or
// finalizers, aren't attributed to a test, unless the app is dedicated to one (AppStartOptions.Dedicated): such an app
// attributes everything it logs to its test.
internal sealed class ServerLogRecorder(string? dedicatedTestSession = null)
{
    public const string SessionHeader = "X-Test-Session";
    public const string SessionCookie = "e2e-test-session";
    public const string EndpointPath = "/_test/log";
    public const string DedicatedTestSessionVariable = "E2E_DEDICATED_TEST_SESSION";

    // Bounds the memory that a long run uses. A test that reads entries that the app has already dropped fails with an
    // explanation instead of missing them.
    private const int Capacity = 100_000;
    private const int RequestSessionCapacity = 100_000;

    private readonly string? _dedicatedTestSession = string.IsNullOrEmpty(dedicatedTestSession) ? null : dedicatedTestSession;
    private readonly object _lock = new();
    private readonly List<Record> _records = new();
    private long _firstSequence = 1;
    private long _lastSequence;
    private TaskCompletionSource _added = NewSignal();

    private readonly ConcurrentDictionary<string, string> _requestSessions = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _requestSessionOrder = new();

    public void SetRequestSession(string requestId, string session)
    {
        if (_requestSessions.TryAdd(requestId, session))
        {
            _requestSessionOrder.Enqueue(requestId);
            while (_requestSessionOrder.Count > RequestSessionCapacity && _requestSessionOrder.TryDequeue(out var oldest))
            {
                _requestSessions.TryRemove(oldest, out _);
            }
        }
    }

    public void Add(LogLevel level, string category, EventId eventId, string message, string? exception, string? requestId, IReadOnlyList<KeyValuePair<string, string?>> properties)
    {
        var session = requestId is not null && _requestSessions.TryGetValue(requestId, out var requestSession)
            ? requestSession
            : _dedicatedTestSession;

        TaskCompletionSource added;
        lock (_lock)
        {
            _records.Add(new Record(++_lastSequence, DateTimeOffset.UtcNow, level, category, eventId, message, exception, requestId, properties) { Session = session });
            if (_records.Count > Capacity)
            {
                var removed = Capacity / 10;
                _records.RemoveRange(0, removed);
                _firstSequence += removed;
            }

            added = _added;
            _added = NewSignal();
        }

        added.TrySetResult();
    }

    public async Task HandleReadAsync(HttpContext context)
    {
        var query = context.Request.Query;
        ServerLogRead read;
        if (string.Equals(query["cursor"], "true", StringComparison.OrdinalIgnoreCase))
        {
            read = GetCursor();
        }
        else if (long.TryParse(query["after"], NumberStyles.None, CultureInfo.InvariantCulture, out var after) &&
            int.TryParse(query["waitMs"], NumberStyles.None, CultureInfo.InvariantCulture, out var waitMs))
        {
            var appScope = string.Equals(query["scope"], "app", StringComparison.OrdinalIgnoreCase);
            try
            {
                read = await ReadAsync(after, query["session"].ToString(), appScope, TimeSpan.FromMilliseconds(waitMs), context.RequestAborted).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                // The test stopped reading.
                return;
            }
        }
        else
        {
            read = ServerLogRead.Failed(StatusCodes.Status400BadRequest, "Expected 'after' and 'waitMs' query parameters.");
        }

        context.Response.StatusCode = read.StatusCode;
        context.Response.ContentType = read.StatusCode is StatusCodes.Status200OK ? "application/json" : "text/plain";
        context.Response.Headers.CacheControl = "no-store";
        await context.Response.Body.WriteAsync(read.Body, context.RequestAborted).ConfigureAwait(false);
    }

    public ServerLogRead GetCursor()
    {
        long last;
        lock (_lock)
        {
            last = _lastSequence;
        }

        return ServerLogRead.Json(last, [], session: string.Empty);
    }

    // Gets the entries after 'after', or waits up to 'wait' for the first ones that the app logs. In the test scope, only
    // the entries of the given session count; in the app scope, all of them.
    public async Task<ServerLogRead> ReadAsync(long after, string session, bool appScope, TimeSpan wait, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + wait;
        while (true)
        {
            var matches = new List<Record>();
            bool dropped;
            long next;
            Task added;
            lock (_lock)
            {
                dropped = after < _firstSequence - 1;
                for (var index = (int)Math.Max(after - _firstSequence + 1, 0); !dropped && index < _records.Count; index++)
                {
                    var record = _records[index];
                    if (record.Session is null && record.RequestId is not null &&
                        _requestSessions.TryGetValue(record.RequestId, out var lateSession))
                    {
                        // The hosting layer logs the start of a request before the middleware sees its session.
                        record.Session = lateSession;
                    }

                    if (appScope || (session.Length > 0 && record.Session == session))
                    {
                        matches.Add(record);
                    }
                }

                next = _lastSequence;
                added = _added.Task;
            }

            if (dropped)
            {
                return ServerLogRead.Failed(
                    StatusCodes.Status410Gone,
                    $"The app dropped the log entries after {after} to stay within {Capacity} entries.");
            }

            var remaining = deadline - DateTime.UtcNow;
            if (matches.Count > 0 || remaining <= TimeSpan.Zero)
            {
                return ServerLogRead.Json(next, matches, session);
            }

            try
            {
                await added.WaitAsync(remaining, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
            }

            after = next;
        }
    }

    // The response to a read of the server log.
    internal sealed class ServerLogRead(int statusCode, ReadOnlyMemory<byte> body)
    {
        public int StatusCode { get; } = statusCode;

        public ReadOnlyMemory<byte> Body { get; } = body;

        public static ServerLogRead Failed(int statusCode, string message) => new(statusCode, System.Text.Encoding.UTF8.GetBytes(message));

        public static ServerLogRead Json(long next, List<Record> records, string session)
        {
            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteNumber("next", next);
                writer.WriteStartArray("entries");
                foreach (var record in records)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("sequence", record.Sequence);
                    writer.WriteString("timestamp", record.Timestamp);
                    writer.WriteString("level", record.Level.ToString());
                    writer.WriteString("category", record.Category);
                    writer.WriteNumber("eventId", record.EventId.Id);
                    writer.WriteString("eventName", record.EventId.Name);
                    writer.WriteString("message", record.Message);
                    writer.WriteString("exception", record.Exception);
                    writer.WriteBoolean("isFromTest", session.Length > 0 && record.Session == session);
                    writer.WriteStartObject("properties");
                    foreach (var (key, value) in record.Properties)
                    {
                        writer.WriteString(key, value);
                    }

                    writer.WriteEndObject();
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            return new(StatusCodes.Status200OK, buffer.WrittenMemory);
        }
    }
    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal sealed record Record(
        long Sequence,
        DateTimeOffset Timestamp,
        LogLevel Level,
        string Category,
        EventId EventId,
        string Message,
        string? Exception,
        string? RequestId,
        IReadOnlyList<KeyValuePair<string, string?>> Properties)
    {
        public string? Session { get; set; }
    }
}

// The logger provider that feeds ServerLogRecorder. Apps choose what it records with the standard logging configuration,
// for example 'Logging:ComponentsTesting:LogLevel:Microsoft.AspNetCore.Components.Server' = 'Debug', which
// AppStartOptions.ServerLogLevels sets. Without such settings, it records what the app's general log levels allow.
[ProviderAlias(Alias)]
internal sealed class ServerLogProvider(ServerLogRecorder recorder) : ILoggerProvider, ISupportExternalScope
{
    public const string Alias = "ComponentsTesting";

    private readonly ServerLogRecorder _recorder = recorder;
    private IExternalScopeProvider? _scopeProvider;

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopeProvider = scopeProvider;

    public void Dispose()
    {
    }

    private sealed class Logger(ServerLogProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
            => provider._scopeProvider?.Push(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var request = new RequestScope();
            provider._scopeProvider?.ForEachScope(static (scope, request) => request.Read(scope), request);

            // The test infrastructure's own requests, such as reads of this log, aren't part of what the app does.
            if (request.Path is { } path && path.StartsWith("/_test/", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var properties = state is IEnumerable<KeyValuePair<string, object?>> values
                ? values
                    .Where(value => value.Key != "{OriginalFormat}")
                    .Select(value => new KeyValuePair<string, string?>(value.Key, Convert.ToString(value.Value, CultureInfo.InvariantCulture)))
                    .ToArray()
                : [];

            provider._recorder.Add(logLevel, category, eventId, formatter(state, exception), exception?.ToString(), request.Id, properties);
        }
    }

    // Reads the request from the scope that the hosting layer starts for each request.
    private sealed class RequestScope
    {
        public string? Id { get; private set; }

        public string? Path { get; private set; }

        public void Read(object? scope)
        {
            if (scope is not IEnumerable<KeyValuePair<string, object?>> values)
            {
                return;
            }

            foreach (var (key, value) in values)
            {
                if (key == "RequestId" && value is string id)
                {
                    Id = id;
                }
                else if (key == "RequestPath" && value is string path)
                {
                    Path = path;
                }
            }
        }
    }
}
