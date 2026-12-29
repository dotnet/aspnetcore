// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

internal sealed record LogSource(string Url, string? Task = null, int? LogId = null);

internal static class LogExcerpt
{
    internal const int LogLines = 150;
    internal const int LogBytes = 64 * 1024;
    private const int MetadataBytes = 2 * 1024 * 1024;
    private const int ExcerptChars = 10000;
    private const int MaxLogs = 3;
    private static readonly Regex LogUrl = new(@"\Ahttps://([^/?#]+)(/[^?#]*)(?:\?([^#]*))?\z");
    private static readonly Regex AzdoPath = new(@"\A/dnceng-public/(public|cbb18261-c48f-4abb-8651-8cdcb5474649)/_build/results\z");
    private static readonly Regex HelixHost = new(@"\Ahelix[a-z0-9]+\.blob\.core\.windows\.net\z");
    private static readonly Regex HelixPath = new(@"\A/(?:[a-zA-Z0-9_.()-]+/)+console\.[a-zA-Z0-9.-]+\.log\z");
    private static readonly Regex TaskId = new(@"\A[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\z");
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
    });

    internal static LogSource? Identify(string? url)
    {
        if (string.IsNullOrEmpty(url) || Regex.IsMatch(url, @"[\x00-\x20\\]"))
        {
            return null;
        }
        var match = LogUrl.Match(url);
        if (!match.Success)
        {
            return null;
        }
        var host = match.Groups[1].Value;
        var path = match.Groups[2].Value;
        var query = match.Groups[3].Value;
        if (HelixHost.IsMatch(host) && HelixPath.IsMatch(path) && !path.Split('/').Any(part => part is "." or "..")
            && query is "" or "helixlogtype=result")
        {
            return new(url);
        }
        if (host != "dev.azure.com" || AzdoPath.Match(path) is not { Success: true } azure)
        {
            return null;
        }

        var fields = query.Split('&');
        if (fields.Length > 16)
        {
            return null;
        }
        var values = fields.Select(field => field.Split('=', 2)).Where(field => field.Length == 2 && field[1].Length > 0)
            .ToLookup(field => WebUtility.UrlDecode(field[0]), field => WebUtility.UrlDecode(field[1]), StringComparer.Ordinal);
        var builds = values["buildId"].ToArray();
        var tasks = values["t"].ToArray();
        if (values["view"].SequenceEqual(["logs"]) && builds.Length == 1 && Regex.IsMatch(builds[0], @"\A[1-9][0-9]{0,9}\z"))
        {
            var buildUrl = $"https://dev.azure.com/dnceng-public/{azure.Groups[1].Value}/_apis/build/builds/{builds[0]}";
            if (tasks.Length == 1 && TaskId.IsMatch(tasks[0]))
            {
                return new(buildUrl, tasks[0]);
            }

            var logs = values["l"].ToArray();
            if (tasks.Length == 0 && logs.Length == 1 && int.TryParse(logs[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0)
            {
                return new(buildUrl, LogId: id);
            }
        }

        return null;
    }

    private static async Task<(HttpStatusCode Status, string? Type, long? Length, ContentRangeHeaderValue? Range, byte[] Payload)>
        Request(HttpClient client, string url, HttpMethod method, int limit, string? accept = null, RangeHeaderValue? range = null)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Range = range;
        if (accept is not null)
        {
            request.Headers.Accept.ParseAdd(accept);
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        var headers = response.Content.Headers;
        if (headers.ContentEncoding.Any(encoding => encoding != "identity"))
        {
            throw new InvalidDataException("Unexpected content encoding.");
        }
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        var buffer = new byte[limit + 1];
        var count = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, timeout.Token);
        return (response.StatusCode, headers.ContentType?.MediaType, headers.ContentLength, headers.ContentRange, buffer[..count]);
    }

    private static async Task<JsonElement> AzureJson(HttpClient client, string url)
    {
        var result = await Request(client, url, HttpMethod.Get, MetadataBytes, accept: "application/json");
        if (result.Type != "application/json" || result.Payload.Length > MetadataBytes)
        {
            throw new InvalidDataException("Unexpected Azure DevOps metadata response.");
        }

        return JsonSerializer.Deserialize<JsonElement>(result.Payload);
    }

    internal static async Task<string> Fetch(LogSource source, HttpClient client)
    {
        string? type;
        byte[] payload;
        if (source.Task is null && source.LogId is null)
        {
            var head = await Request(client, source.Url, HttpMethod.Head, 0);
            var length = head.Length ?? throw new InvalidDataException("Missing Helix log length.");
            if (length == 0)
            {
                return "";
            }

            var start = Math.Max(length - LogBytes, 0);
            var tail = await Request(client, source.Url, HttpMethod.Get, LogBytes, range: new(start, length - 1));
            if (start != 0 && (tail.Status != HttpStatusCode.PartialContent || tail.Range?.ToString() != $"bytes {start}-{length - 1}/{length}"))
            {
                throw new InvalidDataException("Helix did not return the requested tail.");
            }
            (type, payload) = (tail.Type, tail.Payload);
            var lineEnd = Array.IndexOf(payload, (byte)'\n');
            if (start != 0 && lineEnd >= 0)
            {
                payload = payload[(lineEnd + 1)..];
            }
        }
        else
        {
            var id = source.LogId.GetValueOrDefault();
            if (source.Task is not null)
            {
                var timeline = await AzureJson(client, $"{source.Url}/timeline?api-version=7.1");
                var log = timeline.GetProperty("records").EnumerateArray().FirstOrDefault(record => record.Value("id") == source.Task
                    && record.TryGetProperty("log", out var value) && value.ValueKind == JsonValueKind.Object);
                if (log.ValueKind == JsonValueKind.Undefined || !log.GetProperty("log").GetProperty("id").TryGetInt32(out id) || id < 1)
                {
                    throw new InvalidDataException("Missing Azure DevOps task log ID.");
                }
            }
            var index = await AzureJson(client, $"{source.Url}/logs?api-version=7.1");
            var entry = index.GetProperty("value").EnumerateArray().FirstOrDefault(item => item.GetProperty("id").GetInt32() == id);
            if (entry.ValueKind == JsonValueKind.Undefined || !entry.GetProperty("lineCount").TryGetInt32(out var lines) || lines < 0)
            {
                throw new InvalidDataException("Missing Azure DevOps log line count.");
            }
            if (lines == 0)
            {
                return "";
            }

            var start = Math.Max(lines - LogLines + 1, 1);
            var tail = await Request(client, $"{source.Url}/logs/{id}?api-version=7.1&startLine={start}&endLine={lines}",
                HttpMethod.Get, LogBytes, accept: "text/plain");
            (type, payload) = (tail.Type, tail.Payload);
        }

        if (type != "text/plain" || payload.Length > LogBytes)
        {
            throw new InvalidDataException("Unexpected or oversized public log response.");
        }
        var excerpt = string.Join('\n', Triage.SplitLines(Encoding.UTF8.GetString(payload)).TakeLast(LogLines));
        return excerpt[Math.Max(excerpt.Length - ExcerptChars, 0)..];
    }

    internal static void CopyExcerpts(IEnumerable<Failure> previous, IEnumerable<Failure> current)
    {
        var excerpts = new Dictionary<LogSource, Failure>();
        foreach (var failure in previous)
        {
            if ((failure.LogExcerpt is not null || failure.LogExcerptStatus is not null) &&
                Identify(failure.Kind == "test" ? failure.ConsoleUrl : failure.DetailsUrl) is { } source)
            {
                excerpts.TryAdd(source, failure);
            }
        }

        foreach (var failure in current)
        {
            if (Identify(failure.Kind == "test" ? failure.ConsoleUrl : failure.DetailsUrl) is { } source &&
                excerpts.Remove(source, out var enriched))
            {
                failure.LogExcerpt = enriched.LogExcerpt;
                failure.LogExcerptStatus = enriched.LogExcerptStatus;
            }
        }
    }

    internal static async Task Enrich(IEnumerable<Failure> failures, HttpClient? client = null)
    {
        var seen = new HashSet<LogSource>();
        foreach (var failure in failures)
        {
            var url = failure.Kind == "test" ? failure.ConsoleUrl : failure.DetailsUrl;
            if (Identify(url) is not { } source || !seen.Add(source))
            {
                continue;
            }
            try
            {
                failure.LogExcerpt = await Fetch(source, client ?? Client);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException or OperationCanceledException
                or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                failure.LogExcerptStatus = "Public log excerpt unavailable.";
            }
            if (seen.Count == MaxLogs)
            {
                break;
            }
        }
    }
}
