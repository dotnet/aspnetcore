// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

// Reads the entries that ServerLogRecorder records in the app process.
internal interface IServerLogSource
{
    string AppName { get; }

    // Gets the sequence number of the last entry that the app has logged.
    Task<long> GetCursorAsync(CancellationToken cancellationToken);

    // Gets the entries after 'after', or waits up to 'wait' for the first ones. The result includes everything that the
    // app logged before the app handled the call.
    Task<ServerLogPage> ReadAsync(long after, string session, ServerLogScope scope, TimeSpan wait, CancellationToken cancellationToken);
}

internal sealed record ServerLogPage(long Next, IReadOnlyList<ServerLogEntry> Entries);

internal sealed class ServerLogUnavailableException(string message) : InvalidOperationException(message);

internal sealed class HttpServerLogSource(AppInstance server) : IServerLogSource
{
    // Long reads wait on the app, so the client never times out on its own; the callers bound every read.
    private static readonly HttpClient s_client = new() { Timeout = Timeout.InfiniteTimeSpan };

    public string AppName => server.Name;

    public async Task<long> GetCursorAsync(CancellationToken cancellationToken)
        => (await GetAsync($"{server.DirectUrl}{ServerLogRecorder.EndpointPath}?cursor=true", cancellationToken).ConfigureAwait(false)).Next;

    public Task<ServerLogPage> ReadAsync(long after, string session, ServerLogScope scope, TimeSpan wait, CancellationToken cancellationToken)
        => GetAsync(
            $"{server.DirectUrl}{ServerLogRecorder.EndpointPath}?after={after.ToString(CultureInfo.InvariantCulture)}" +
            $"&session={Uri.EscapeDataString(session)}&scope={(scope is ServerLogScope.App ? "app" : "test")}" +
            $"&waitMs={((int)Math.Max(0, wait.TotalMilliseconds)).ToString(CultureInfo.InvariantCulture)}",
            cancellationToken);

    private async Task<ServerLogPage> GetAsync(string url, CancellationToken cancellationToken)
    {
        using var response = await s_client.GetAsync(url, cancellationToken).ConfigureAwait(false);

        // Without the test infrastructure, the app doesn't know the endpoint, and might answer with a page of its own.
        if (response.StatusCode is HttpStatusCode.NotFound ||
            (response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType != "application/json"))
        {
            throw new ServerLogUnavailableException(
                $"The app '{server.Name}' doesn't record a server log. The test infrastructure records it only in apps that " +
                "it starts with its startup hook, not in apps with a compiled (Native AOT) harness.");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Reading the server log of the app '{server.Name}' failed with {(int)response.StatusCode}: " +
                await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        return Parse(document.RootElement);
    }

    internal static ServerLogPage Parse(JsonElement root)
    {
        var entries = new List<ServerLogEntry>();
        foreach (var entry in root.GetProperty("entries").EnumerateArray())
        {
            var properties = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var property in entry.GetProperty("properties").EnumerateObject())
            {
                properties[property.Name] = property.Value.GetString();
            }

            entries.Add(new ServerLogEntry(
                entry.GetProperty("sequence").GetInt64(),
                entry.GetProperty("timestamp").GetDateTimeOffset(),
                Enum.Parse<LogLevel>(entry.GetProperty("level").GetString()!),
                entry.GetProperty("category").GetString()!,
                new EventId(entry.GetProperty("eventId").GetInt32(), entry.GetProperty("eventName").GetString()),
                entry.GetProperty("message").GetString()!,
                entry.GetProperty("exception").GetString(),
                entry.GetProperty("isFromTest").GetBoolean(),
                properties));
        }

        return new ServerLogPage(root.GetProperty("next").GetInt64(), entries);
    }
}
