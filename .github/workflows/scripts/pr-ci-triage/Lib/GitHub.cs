// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Text.Json;

internal delegate JsonElement GitHubRequest(string resource, bool paginate = false);

internal static partial class Triage
{
    internal static string Env(string name) =>
        Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException($"Missing {name}.");

    internal static JsonElement Json(string value) => JsonSerializer.Deserialize<JsonElement>(value);

    internal static string? Value(this JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) ? value.GetString() : null;

    internal static JsonElement GitHub(string resource, bool paginate = false) =>
        Json(Request(resource, paginate ? ["--paginate", "--slurp"] : []));

    internal static void Rerun(long runId) => Request($"actions/runs/{runId}/rerun", ["--method", "POST"]);

    private static string Request(string resource, string[] options)
    {
        var info = new ProcessStartInfo("gh")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in (string[])["api", $"repos/{Env("GITHUB_REPOSITORY")}/{resource}", .. options])
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start gh.");
        var stderr = process.StandardError.ReadToEndAsync();
        var response = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        stderr.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"GitHub could not complete the request for {resource} (exit {process.ExitCode}).");
        }

        return response;
    }

    internal static bool IsQueryError(Exception error) => error is InvalidOperationException or KeyNotFoundException
        or JsonException or IOException or System.ComponentModel.Win32Exception or FormatException or OverflowException;
}
