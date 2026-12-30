// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

#if !BUILD_LOOP_TESTS
return BuildLoop.Run(args);
#endif

internal static class BuildLoop
{
    private const string Usage = "Usage: scan-build-loop.cs -- [--session-state-dir DIR] [--repo OWNER/REPO] [--days N] [--format markdown|json] [--output FILE [--allow-repo-output]]";
    private static readonly TimeSpan FallbackWindow = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan HighCost = TimeSpan.FromMinutes(1);
    private static readonly Regex ShellTokens = new(
        """(?ms)@['"]\r?\n.*?^['"]@|"(?:`.|\\["\\]|[^"])*"|'(?:''|[^'])*'|#[^\r\n]*|&&|\|\||[;\r\n|&{}()]|[^\s;|&{}()'"]+""",
        RegexOptions.NonBacktracking);
    private static readonly Regex ContinuedLine = new(@"[`\\]\r?\n");
    private static readonly Regex ExitFooter = new(
        @"(?im)(?:^<shellId:\s*(?<id>[\w-]+)\s+completed with exit code\s+(?<code>-?\d+)>|^<exited with exit code\s+(?<code>-?\d+)>)\s*\z");
    private static readonly Regex ShellIdInOutput = new(
        @"(?im)^<?(?:(?:background[ ]+)?command[^\r\n]*?\b)?`?shell[ _]?id`?\s*[:=]\s*`?(?<id>[a-z0-9_-]+)(?=[`>\s).]|\z)");
    private static readonly Regex FailedTestSummary = new(
        @"(?im)^\s*(?:Failed![^\r\n]*\bFailed:\s*[1-9][0-9]*|Test summary:[^\r\n]*\bfailed:\s*[1-9][0-9]*|(?:Tests failed:\s*|Failed:\s*)[1-9][0-9]*\s*$)");
    private static readonly Regex MissingNativePrerequisite = new(
        @"(?im)(?:\b(?:unable to|could not|cannot|failed to) (?:find|locate) (?:an? |the )?(?:MSBuild|Visual Studio)\b|\b(?:MSBuild|Visual Studio)[^\r\n]{0,40}\b(?:not found|not installed)\b|\b(?:could not find|cannot find|missing) cmake\b|\bcmake\b[^\r\n]{0,35}\b(?:command not found|not installed|not found|is required)\b)");
    private static readonly Regex MissingGitSubmodule = new(
        @"(?i)\b(?:submodules?\b[^\r\n]{0,60}\b(?:uninitialized|not initialized|not been initialized|not found|could not be found|(?:are|is) missing)|(?:uninitialized|missing) (?:native )?submodules?|MessagePack-CSharp source files are missing)\b");
    private static readonly Regex ActivationError = new(
        @"(?i)\bactivate\.(?:sh|ps1)\b[^\r\n]{0,80}\b(?:no such file|not found|not recognized|permission denied)\b");
    private static readonly Regex BuildFailedSummary = new(@"(?im)^\s*(?:Build FAILED\.|The build failed\. Fix the build errors and run again\.)\s*$");
    private static readonly Regex GlobalSdkMissing = new(
        @"(?im)\b(?:(?:the \.NET )?SDK could not be found|(?:the )?SDK [^\r\n]{0,200}specified[^\r\n]{0,100}could not be found)\b");
    private static readonly Regex CompilerError = new(@"\berror\s+CS\d{4}\b", RegexOptions.IgnoreCase);
    private static readonly Regex DiagnosticCode = new(
        @"\b(?:error|fatal error)\s+(?<code>(?:NETSDK|MSB|NU|VSTEST|LNK)[0-9]{4})\s*:",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex AreaBuildScript = new(@"(?:^|/)src/([^/]+)/build\.(?:cmd|sh|ps1)$");

    // Report strings use fixed tags, typed diagnostic codes, and allowlisted command templates.
    private static readonly Bucket SharedSdk = new("Cold-worktree bootstrap", "Shared .NET SDK provisioning", "#71297");
    private static readonly Bucket Assets = new("Node/JS/Assets", "Internal.Assets build or restore");
    private static readonly Bucket ColdRestore = new("Cold-worktree bootstrap", "Missing restore assets (NETSDK1004)");
    private static readonly Bucket GenerateFiles = new("Cold-worktree bootstrap", "Missing GenerateFiles import (MSB4019)", "Intentional GenerateFiles contract");
    private static readonly Bucket Native = new("Native/IIS/VS", "Native components, IIS assets, or VS toolset");
    private static readonly Bucket Node = new("Node/JS/Assets", "Node build or missing JS assets");
    private static readonly Bucket TestHost = new("Cold-worktree bootstrap", "Missing testhost runtime");
    private static readonly Bucket Submodule = new("Cold-worktree bootstrap", "Missing Git submodule");
    private static readonly Bucket Sdk = new("Cold-worktree bootstrap", "SDK or bootstrap prerequisites");
    private static readonly Bucket Imports = new("Cold-worktree bootstrap", "Other missing MSBuild import (MSB4019)");
    private static readonly Bucket Flags = new("Script/flag friction", "Build wrapper parameter rejected");
    private static readonly Bucket NodeFallback = new("Node/JS/Assets", "Fallback to Node work after a targeted command");
    private static readonly Bucket NativeFallback = new("Native/IIS/VS", "Fallback to native work after a targeted command");
    private static readonly Bucket RestoreFallback = new("Cold-worktree bootstrap", "Fallback to full restore after a targeted command");
    private static readonly Bucket UnknownQuic = new("Uncategorized high-cost", "Unclassified QUIC or MsQuic failure");
    private static readonly Bucket UnknownOpenSsl = new("Uncategorized high-cost", "Unclassified OpenSSL failure");
    private static readonly Bucket UnknownKestrel = new("Uncategorized high-cost", "Unclassified Kestrel failure");
    private static readonly Bucket Unknown = new("Uncategorized high-cost", "Unclassified build/test/restore failure");

    internal static int Run(string[] args)
    {
        if (args is ["--help"] or ["-h"])
        {
            Console.WriteLine(Usage);
            return 0;
        }

        if (!TryParse(args, out var options))
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        try
        {
            var defaultState = DefaultState();
            var destination = options.Output is null ? null : ResolveOutput(options.Output, defaultState, options.State, options.AllowRepoOutput);
            var report = Scan(options.State, options.Repo, options.Days, DateTimeOffset.UtcNow);
            var text = Render(report, options.Json);
            if (destination is null)
            {
                Console.Write(text);
            }
            else
            {
                using var output = new StreamWriter(new FileStream(destination, FileMode.CreateNew, FileAccess.Write));
                output.Write(text);
            }

            return 0;
        }
        catch (OutputPathException ex)
        {
            Console.Error.WriteLine(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Console.Error.WriteLine("Could not read the session-state directory or create a new report file. Check the paths and permissions.");
        }

        return 1;
    }

    private static string DefaultState() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".copilot", "session-state");

    private static bool TryParse(string[] args, out Options options)
    {
        options = new(DefaultState(), "dotnet/aspnetcore", 30, false, null, false);
        for (var i = 0; i < args.Length; i++)
        {
            var flag = args[i];
            if (flag == "--allow-repo-output")
            {
                options = options with { AllowRepoOutput = true };
                continue;
            }

            if (++i == args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith("--", StringComparison.Ordinal))
            {
                return false;
            }

            var value = args[i];
            switch (flag)
            {
                case "--session-state-dir": options = options with { State = value }; break;
                case "--repo" when Regex.IsMatch(value, @"\A[\w.-]+/[\w.-]+\z"): options = options with { Repo = value }; break;
                case "--days" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var days) && days > 0 && days <= 36500:
                    options = options with { Days = days }; break;
                case "--format" when value is "markdown" or "json": options = options with { Json = value == "json" }; break;
                case "--output": options = options with { Output = value }; break;
                default: return false;
            }
        }

        return true;
    }

    internal static string ResolveOutput(string path, string defaultState, string selectedState, bool allowRepoOutput)
    {
        var full = Path.GetFullPath(path);
        var parent = Path.GetDirectoryName(full) ?? throw new OutputPathException("A report must name a new file.");
        var physicalParent = ResolveDirectory(parent);
        foreach (var state in new[] { defaultState, selectedState })
        {
            var statePath = Path.GetFullPath(state);
            if (IsWithin(parent, statePath) || IsWithin(physicalParent, ResolveDirectory(statePath)))
            {
                throw new OutputPathException("Reports cannot be written into session state.");
            }
        }

        if (!allowRepoOutput && (IsGitTree(parent) || IsGitTree(physicalParent)))
        {
            throw new OutputPathException("Reports cannot be written into a Git working tree without --allow-repo-output.");
        }

        return Path.Combine(physicalParent, Path.GetFileName(full));
    }

    internal static string ResolveDirectory(string path, int remainingLinks = 40)
    {
        if (remainingLinks == 0)
        {
            throw new OutputPathException("A report directory contains too many symbolic links.");
        }

        var dir = new DirectoryInfo(path);
        if (dir.Parent is null)
        {
            return dir.FullName;
        }

        var candidate = new DirectoryInfo(Path.Combine(ResolveDirectory(dir.Parent.FullName, remainingLinks), dir.Name));
        if (candidate.Exists && candidate.ResolveLinkTarget(returnFinalTarget: false) is { } target)
        {
            return ResolveDirectory(target.FullName, remainingLinks - 1);
        }

        return candidate.FullName;
    }

    private static bool IsWithin(string child, string parent)
    {
        var relative = Path.GetRelativePath(parent, child);
        return relative != ".." && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    private static bool IsGitTree(string path)
    {
        for (DirectoryInfo? dir = new(path); dir is not null; dir = dir.Parent)
        {
            var marker = Path.Combine(dir.FullName, ".git");
            if (File.Exists(marker) || Directory.Exists(marker))
            {
                return true;
            }
        }

        return false;
    }

    internal static Report Scan(string state, string repo, int days, DateTimeOffset now)
    {
        var cutoff = now.AddDays(-days);
        // Avoid streaming old transcripts. Keep a day of slack; event timestamps decide what enters the report.
        var staleBefore = cutoff.AddDays(-1).UtcDateTime;
        var sessions = 0;
        var unreadable = 0;
        var malformed = 0;
        var unmatched = 0;
        var observations = new List<Observation>();
        foreach (var directory in Directory.EnumerateDirectories(state))
        {
            try
            {
                var workspace = Path.Combine(directory, "workspace.yaml");
                var events = new FileInfo(Path.Combine(directory, "events.jsonl"));
                if (!events.Exists || events.LastWriteTimeUtc < staleBefore || !File.Exists(workspace) ||
                    ReadWorkspace(ReadLines(workspace), repo) is not { } context)
                {
                    continue;
                }

                var attempts = Parse(ReadLines(events.FullName), context, cutoff, now, ref malformed, ref unmatched);
                if (attempts.Count > 0)
                {
                    Analyze(attempts, ++sessions, observations);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                unreadable++;
            }
        }

        var rows = observations.GroupBy(o => o.Bucket).Select(group =>
        {
            var recoveries = group.Where(o => o.Recovery.HasValue).Select(o => o.Recovery!.Value.TotalSeconds).Order().ToArray();
            var bySession = group.GroupBy(o => o.Session).ToArray();
            var seconds = bySession.Sum(session => UnionSeconds(session.Select(o => o.Attempt)));
            return new Row(group.Key.Subsystem, group.Key.Label, group.Key.Known, seconds, bySession.Length,
                group.Count(o => !o.Attempt.Success || !o.Fallback), group.Count(o => o.Fallback), recoveries.Length,
                recoveries.Length == 0 ? null : (recoveries[(recoveries.Length - 1) / 2] + recoveries[recoveries.Length / 2]) / 2,
                TopClues(group.SelectMany(Signatures)), TopClues(group.Select(o => o.Attempt.Command.Shape)));
        }).OrderByDescending(row => row.WastedSeconds).ThenByDescending(row => row.AffectedSessions).ThenBy(row => row.Label, StringComparer.Ordinal).ToArray();

        return new(days, sessions, unreadable, malformed, unmatched, rows.Where(row => row.Known is null).ToArray(), rows.Where(row => row.Known is not null).ToArray());
    }

    private static Clue[] TopClues(IEnumerable<string> values) => values.GroupBy(value => value, StringComparer.Ordinal)
        .Select(group => new Clue(group.Key, group.Count()))
        .OrderByDescending(clue => clue.Count).ThenBy(clue => clue.Value, StringComparer.Ordinal).Take(5).ToArray();

    private static IEnumerable<string> Signatures(Observation observation)
    {
        var fallbackTag = observation.Fallback ? observation.Bucket switch
        {
            var bucket when bucket == NodeFallback => "NodeFallback",
            var bucket when bucket == NativeFallback => "NativeFallback",
            _ => "FullRestoreFallback"
        } : null;
        if (fallbackTag is not null)
        {
            yield return fallbackTag;
            if (observation.Attempt.Success)
            {
                yield break;
            }
        }

        var evidence = observation.Attempt.Evidence;
        foreach (var signature in evidence.Codes)
        {
            yield return signature;
        }

        if (evidence.Tag is { } tag)
        {
            yield return tag;
        }
        else if (fallbackTag is null && evidence.Codes.Length == 0)
        {
            yield return "UnclassifiedFailure";
        }
    }

    private static IEnumerable<string> ReadLines(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan);
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            yield return line;
        }
    }

    private static Workspace? ReadWorkspace(IEnumerable<string> lines, string repo)
    {
        string? repository = null;
        var root = "";
        var cwd = "";
        foreach (var line in lines)
        {
            var separator = line.IndexOf(':');
            if (separator < 0 || line[..separator] is not ("repository" or "cwd" or "git_root"))
            {
                continue;
            }

            var key = line[..separator];
            var value = line[(separator + 1)..].Trim();
            if (value.StartsWith('"') && value.EndsWith('"') && value.Length >= 2)
            {
                try
                {
                    value = JsonSerializer.Deserialize<string>(value) ?? "";
                }
                catch (JsonException)
                {
                    continue;
                }
            }
            else
            {
                value = value.Split(" #", 2, StringSplitOptions.None)[0].TrimEnd().Trim('\'');
            }

            switch (key)
            {
                case "repository": repository ??= value; break;
                case "git_root": root = value; break;
                case "cwd": cwd = value; break;
            }
        }

        if (repository is null)
        {
            return null;
        }

        foreach (var prefix in new[] { "https://github.com/", "http://github.com/", "ssh://git@github.com/", "git@github.com:" })
        {
            if (repository.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                repository = repository[prefix.Length..];
                break;
            }
        }

        repository = repository.TrimEnd('/');
        if (repository.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            repository = repository[..^4];
        }

        root = root.Length > 0 ? root : cwd;
        return string.Equals(repository, repo, StringComparison.OrdinalIgnoreCase) ? new(root, cwd.Length > 0 ? cwd : root) : null;
    }

    private static List<Attempt> Parse(IEnumerable<string> lines, Workspace context, DateTimeOffset cutoff, DateTimeOffset now, ref int malformed, ref int unmatched)
    {
        var starts = new Dictionary<string, Invocation>(StringComparer.Ordinal);
        var polls = new Dictionary<string, string>(StringComparer.Ordinal);
        var running = new Dictionary<string, Pending>(StringComparer.Ordinal);
        var attempts = new List<Attempt>();
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            // Copilot writes compact JSON. Avoid parsing large, unrelated transcript events.
            if (line.StartsWith("{\"type\":\"", StringComparison.Ordinal) &&
                (!line.StartsWith("{\"type\":\"tool.execution_", StringComparison.Ordinal) ||
                    (starts.Count == 0 && polls.Count == 0 && line.StartsWith("{\"type\":\"tool.execution_complete\"", StringComparison.Ordinal))))
            {
                continue;
            }

            try
            {
                using var json = JsonDocument.Parse(line);
                var evt = json.RootElement;
                var type = Text(evt, "type");
                if (type is not ("tool.execution_start" or "tool.execution_complete")
                    || !Read(evt, "timestamp").TryParseTimestamp(out var time) || time > now)
                {
                    continue;
                }

                var data = Read(evt, "data");
                if (Text(data, "toolCallId") is not { Length: > 0 } id)
                {
                    continue;
                }

                if (type == "tool.execution_start")
                {
                    var tool = Text(data, "toolName");
                    var args = Read(data, "arguments");
                    if (tool is "powershell" or "shell" or "bash")
                    {
                        if (Text(args, "command") is { } command &&
                            ParseCommand(command, CombineDirectory(context.Cwd, Text(args, "workdir") ?? Text(args, "cwd") ?? ""), context.Root) is { } classified)
                        {
                            starts[id] = new(time, classified);
                        }
                    }
                    else if (tool is "read_powershell" or "read_bash" or "read_shell")
                    {
                        if ((Text(args, "shellId") ?? Text(args, "shell_id")) is { } shell)
                        {
                            polls[id] = shell;
                        }
                    }

                    continue;
                }

                var isStart = starts.Remove(id, out var invocation);
                var isPoll = polls.Remove(id, out var polledShell) && running.ContainsKey(polledShell);
                if (!isStart && !isPoll)
                {
                    continue;
                }

                var result = Read(data, "result");
                var output = Text(result, "content") ?? "";
                var footer = ExitFooter.Match(output);
                var shellId = Text(Read(result, "structuredContent"), "shellId");
                if (string.IsNullOrEmpty(shellId))
                {
                    shellId = footer.Success ? footer.Groups["id"].Value : ShellIdInOutput.Match(output).Groups["id"].Value;
                }
                var exit = Integer(Read(data, "shellExecution"), "exitCode") ?? Integer(Read(result, "structuredContent"), "exitCode")
                    ?? Integer(result, "exitCode") ?? (footer.Success &&
                        int.TryParse(footer.Groups["code"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code) ? code : null);
                var evidence = Diagnose(output, invocation?.Command ?? running[polledShell!].Invocation.Command);
                if (isStart && exit is null && shellId.Length > 0 && Read(data, "success").ValueKind != JsonValueKind.False)
                {
                    running[shellId] = new(invocation!, evidence);
                    continue;
                }

                if (!isStart)
                {
                    var pending = running[polledShell!];
                    invocation = pending.Invocation;
                    evidence = CombineEvidence(pending.Evidence, evidence);
                    if (exit is null)
                    {
                        running[polledShell!] = pending with { Evidence = evidence };
                        continue;
                    }

                    running.Remove(polledShell!);
                }

                var toolFailed = Read(data, "success").ValueKind == JsonValueKind.False;
                if (time >= cutoff && time >= invocation!.Start && (exit.HasValue || toolFailed || evidence.Bucket is not null))
                {
                    var success = exit.HasValue ? exit == 0 : !toolFailed && (invocation.Command.Family == "activate" || evidence.Bucket is null);
                    attempts.Add(new(invocation.Start, time, invocation.Command, success, evidence));
                }
            }
            catch (JsonException)
            {
                malformed++;
            }
        }

        unmatched += starts.Values.Count(start => start.Start >= cutoff) + running.Values.Count(pending => pending.Invocation.Start >= cutoff);
        return attempts.OrderBy(a => a.Start).ToList();
    }

    private static JsonElement Read(JsonElement json, string property) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(property, out var value) ? value : default;

    private static string? Text(JsonElement json, string property) => Read(json, property) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static int? Integer(JsonElement json, string property) =>
        Read(json, property) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var number) ? number : null;

    private static bool TryParseTimestamp(this JsonElement value, out DateTimeOffset time)
    {
        time = default;
        return value.ValueKind == JsonValueKind.String && value.TryGetDateTimeOffset(out time);
    }

    private static Command? ParseCommand(string command, string directory, string root)
    {
        var segment = new List<string>();
        var builds = new List<Command>();
        var directories = new Stack<string>();
        var trailingOtherCommand = false;
        var trailingReadOnly = true;
        var tokenEnd = -1;
        foreach (Match match in ShellTokens.Matches(ContinuedLine.Replace(command, "")))
        {
            var token = match.Value;
            if (token[0] == '#')
            {
                continue;
            }

            if (token is ";" or "\r" or "\n" or "&&" or "||" or "|" or "{" or "}" or "(" or ")" || (token == "&" && segment.Count > 0))
            {
                FlushSegment();
                tokenEnd = -1;
            }
            else
            {
                var part = token.Trim('\'', '"').Replace('\\', '/');
                if (segment.Count > 0 && token != "&" && segment[^1] != "&" && tokenEnd == match.Index)
                {
                    segment[^1] += part;
                }
                else
                {
                    segment.Add(part);
                }

                tokenEnd = match.Index + match.Length;
            }
        }

        FlushSegment();
        if (builds.Count == 0)
        {
            return null;
        }

        var last = builds[^1];
        return last with
        {
            SkipsNode = builds.Any(b => b.SkipsNode),
            SkipsNative = builds.Any(b => b.SkipsNative),
            Shape = last.Family == "activate" && trailingOtherCommand ? last.Shape + "; <command>" : last.Shape,
            Ambiguous = trailingOtherCommand || builds.Count(b => b.Family != "activate") > 1,
            ReadOnlyAfterActivation = last.Family == "activate" && trailingOtherCommand && trailingReadOnly
        };

        void FlushSegment()
        {
            if (segment.Count == 0)
            {
                return;
            }

            if (ClassifySegment(segment, directory.Replace('\\', '/'), root) is { } build)
            {
                builds.Add(build with { Directory = directory.Replace('\\', '/') });
                trailingOtherCommand = false;
                trailingReadOnly = true;
            }
            else if (segment[0].ToLowerInvariant() is "cd" or "set-location" or "push-location" && segment.Count >= 2)
            {
                if (segment[0].Equals("push-location", StringComparison.OrdinalIgnoreCase))
                {
                    directories.Push(directory);
                }

                var next = segment[^1];
                directory = CombineDirectory(directory, next);
            }
            else if (segment[0].Equals("pop-location", StringComparison.OrdinalIgnoreCase) && directories.TryPop(out var previous))
            {
                directory = previous;
            }
            else
            {
                trailingOtherCommand = true;
                trailingReadOnly &= segment[0].ToLowerInvariant() is "cat" or "type" or "get-content" or "select-string" or "grep" or "rg" or "git" or "gh" or "echo" or "write-output";
            }

            segment.Clear();
        }
    }

    private static string CombineDirectory(string directory, string next)
    {
        if (directory.Length == 0 || IsRootedDirectory(next) || next.StartsWith('~') || next.StartsWith('$'))
        {
            return next;
        }

        return next.Length == 0 ? directory : directory + "/" + next;
    }

    private static bool IsRootedDirectory(string directory) => directory.StartsWith('/') || directory.StartsWith('\\') ||
        (directory.Length >= 3 && char.IsAsciiLetter(directory[0]) && directory[1] == ':' && directory[2] is '/' or '\\');

    // Recorded paths can come from an OS other than the one running the scanner.
    private static string NormalizeDirectory(string directory)
    {
        directory = directory.Replace('\\', '/');
        var prefix = directory.StartsWith("//", StringComparison.Ordinal) ? "//" : directory.StartsWith('/') ? "/" : "";
        var segments = new List<string>();
        foreach (var part in directory.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".." && segments.Count > 0 && segments[^1] != ".." && !segments[^1].EndsWith(':'))
            {
                segments.RemoveAt(segments.Count - 1);
            }
            else if (part != ".")
            {
                segments.Add(part);
            }
        }

        return prefix + string.Join('/', segments);
    }

    private static bool IsCheckoutDirectory(string directory, string root)
    {
        if (directory.StartsWith('~') || directory.StartsWith('$'))
        {
            return false;
        }

        if (root.Length == 0)
        {
            return !IsRootedDirectory(directory) && !NormalizeDirectory(directory).StartsWith("..", StringComparison.Ordinal);
        }

        root = NormalizeDirectory(root);
        directory = NormalizeDirectory(directory);
        var comparison = root.Length >= 2 && root[1] == ':' || root.StartsWith("//", StringComparison.Ordinal)
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return directory.Equals(root, comparison) || directory.StartsWith(root.TrimEnd('/') + "/", comparison);
    }

    private static Command? ClassifySegment(List<string> tokens, string directory, string root)
    {
        var index = 0;
        while (index < tokens.Count && (tokens[index] is "&" or "." or "source" || Regex.IsMatch(tokens[index], @"^\w+=")))
        {
            index++;
        }

        if (index < tokens.Count && tokens[index] is "time" or "/usr/bin/time")
        {
            index++;
            while (index < tokens.Count && tokens[index] is "-p" or "-l" or "-v" or "--")
            {
                index++;
            }
        }

        if (index == tokens.Count)
        {
            return null;
        }

        var executable = tokens[index++].ToLowerInvariant();
        var name = executable.Split('/')[^1];
        if (name.EndsWith(".exe", StringComparison.Ordinal) || name is "npm.cmd" or "yarn.cmd")
        {
            name = name[..^4];
        }

        if (name is "bash" or "sh" or "pwsh" or "powershell" or "cmd")
        {
            while (index < tokens.Count && tokens[index].ToLowerInvariant() is "-file" or "-noprofile" or "-noninteractive" or "/c")
            {
                index++;
            }

            if (index == tokens.Count)
            {
                return null;
            }

            executable = tokens[index++].ToLowerInvariant();
            name = executable.Split('/')[^1];
        }

        var args = tokens.Skip(index).Select(t => t.ToLowerInvariant()).ToArray();
        var verb = args.FirstOrDefault();
        var target = args.FirstOrDefault(IsProject) ?? "";
        target = target.StartsWith("./", StringComparison.Ordinal) ? target[2..] : target;
        var targeted = target.Length > 0 && !(target.EndsWith(".sln", StringComparison.Ordinal) || target.EndsWith(".slnx", StringComparison.Ordinal));
        targeted |= HasFlag("projects");
        var skipsNode = HasFlag("nobuildnodejs");
        var skipsNative = HasFlag("nobuildnative");
        var family = name switch
        {
            "dotnet" when verb is "build" or "test" or "restore" or "msbuild" => "dotnet " + verb,
            "msbuild" => "msbuild",
            "vswhere" => "vswhere",
            "npm" or "yarn" when verb is "ci" or "install" or "run" or "run-script" or "build" or "test" or "restore" or null => name + " " + verb,
            "activate.ps1" or "activate.sh" when executable == name || executable.StartsWith("./", StringComparison.Ordinal) || Path.IsPathFullyQualified(tokens[index - 1]) => "activate",
            "restore.cmd" or "restore.sh" or "restore.ps1" when executable == name || executable == "./" + name || Path.IsPathFullyQualified(tokens[index - 1]) => "restore wrapper",
            "build.cmd" or "build.sh" or "build.ps1" when executable == "./" + name || executable == name || Regex.IsMatch(executable, @"(?:^|/)(?:eng|src/[^/]+)/build\.(?:cmd|sh|ps1)$") => "build wrapper",
            _ => null
        };

        if (family is null || family == "npm " || (verb is "run" or "run-script" && args.Length == 1))
        {
            return null;
        }

        if (name is "npm" or "yarn")
        {
            for (var i = 1; i < args.Length; i++)
            {
                var separator = args[i].IndexOf('=');
                var flag = separator < 0 ? args[i] : args[i][..separator];
                if (flag is "--prefix" or "--cwd")
                {
                    var value = separator >= 0 ? tokens[index + i][(separator + 1)..] : i + 1 < args.Length ? tokens[index + ++i] : "";
                    directory = CombineDirectory(directory, value);
                }
            }

            if (!IsCheckoutDirectory(directory, root))
            {
                return null;
            }
        }

        if (family == "build wrapper")
        {
            var scriptPath = IsRootedDirectory(executable) ? executable : NormalizeDirectory(CombineDirectory(directory.ToLowerInvariant(), executable));
            var area = AreaBuildScript.Match(scriptPath);
            if (area.Success)
            {
                targeted = true;
                target = area.Groups[1].Value;
                executable = scriptPath;
            }
        }

        var reason = name is "npm" or "yarn" ? NodeFallback
            : family == "restore wrapper" || (!targeted && (family == "dotnet restore" || HasFlag("restore") || args.Contains("/t:restore"))) ? RestoreFallback
            : target.EndsWith(".vcxproj", StringComparison.Ordinal) ||
                (family == "build wrapper" && !skipsNative && (HasFlag("buildnative") || (name != "build.sh" && !targeted && !skipsNode))) ? NativeFallback
            : null;
        var runsTests = family == "dotnet test" || (family == "build wrapper" && (HasFlag("test") || (name == "build.sh" && args.Contains("-t"))));
        return new(family, target, targeted || skipsNode || skipsNative, skipsNode, skipsNative, reason, CommandShape(family, executable, name, args), RunsTests: runsTests);

        bool HasFlag(string name) => args.Any(arg => arg.StartsWith('-') && FlagKey(arg) == name);
        static bool IsProject(string token) => !token.StartsWith('-') && !token.StartsWith("/p:", StringComparison.Ordinal) &&
            !token.StartsWith("/t:", StringComparison.Ordinal) && IsProjectArgument(token);
    }

    private static string FlagKey(string flag) => flag.TrimStart('-', '/').Replace("-", "", StringComparison.Ordinal);

    private static string CommandShape(string family, string executable, string name, string[] args)
    {
        var script = name switch
        {
            "build.cmd" => "build.cmd",
            "build.sh" => "build.sh",
            "build.ps1" => "build.ps1",
            "restore.cmd" => "restore.cmd",
            "restore.sh" => "restore.sh",
            "restore.ps1" => "restore.ps1",
            "activate.ps1" => "activate.ps1",
            "activate.sh" => "activate.sh",
            _ => ""
        };
        var isNode = name is "npm" or "yarn";
        var dotnet = family.StartsWith("dotnet ", StringComparison.Ordinal);
        var tokens = new List<string>
        {
            family == "build wrapper" ? (AreaBuildScript.IsMatch(executable) ? "src/<area>/" :
                executable.EndsWith("/eng/" + script, StringComparison.Ordinal) || executable == "eng/" + script ? "eng/" : "") + script
            : script.Length != 0 ? script
            : family.TrimEnd()
        };
        var firstArgument = dotnet || isNode ? 1 : 0;
        if (isNode && args.Length > 1 && args[0] is "run" or "run-script")
        {
            tokens.Add(args[1] switch
            {
                "build" => "build",
                "test" => "test",
                "restore" => "restore",
                _ => "<val>"
            });
            firstArgument++;
        }

        for (var i = firstArgument; i < args.Length; i++)
        {
            if (tokens.Count == 17)
            {
                tokens.Add("...");
                break;
            }

            var arg = args[i];
            var separator = arg.IndexOfAny(['=', ':']);
            var flag = separator < 0 ? arg : arg[..separator];
            var wrapperBoolean = family is "build wrapper" or "restore wrapper" && flag.StartsWith('-') ? FlagKey(flag) switch
            {
                "nobuildnative" => ("-NoBuildNative", "--no-build-native"),
                "nobuildnodejs" => ("-NoBuildNodeJS", "--no-build-nodejs"),
                "nobuildmanaged" => ("-NoBuildManaged", "--no-build-managed"),
                "nobuildjava" => ("-NoBuildJava", "--no-build-java"),
                "buildnative" => ("-BuildNative", "--build-native"),
                "buildnodejs" => ("-BuildNodeJS", "--build-nodejs"),
                "buildmanaged" => ("-BuildManaged", "--build-managed"),
                "buildjava" => ("-BuildJava", "--build-java"),
                "build" => ("-Build", "--build"),
                "nobuild" => ("-NoBuild", "--no-build"),
                "restore" => ("-Restore", "--restore"),
                "norestore" => ("-NoRestore", "--no-restore"),
                "test" => ("-Test", "--test"),
                "notest" => ("-NoTest", "--no-test"),
                _ => default
            } : default;
            var boolean = (script.EndsWith(".sh", StringComparison.Ordinal) || flag.StartsWith("--", StringComparison.Ordinal) ||
                (flag.Length > 1 && flag.AsSpan(1).Contains('-'))
                ? wrapperBoolean.Item2 : wrapperBoolean.Item1)
                ?? flag switch
                {
                    "--no-build" => "--no-build",
                    "--no-restore" => "--no-restore",
                    "--no-dependencies" => "--no-dependencies",
                    "-nologo" or "/nologo" => "-nologo",
                    _ => null
                };
            if (boolean is not null)
            {
                tokens.Add(separator < 0 ? boolean : boolean + " <val>");
                continue;
            }

            var (option, placeholder) = flag switch
            {
                "-projects" or "--projects" => (script.EndsWith(".sh", StringComparison.Ordinal) || flag == "--projects" ? "--projects" : "-projects", "<proj>"),
                "--project" => ("--project", "<proj>"),
                "--filter" => ("--filter", "<val>"),
                "-configuration" => ("-configuration", "<val>"),
                "-c" or "--configuration" => ("--configuration", "<val>"),
                "-f" or "--framework" => ("--framework", "<val>"),
                "-r" or "--runtime" => ("--runtime", "<val>"),
                "-t" or "/t" or "--target" => ("-t", "<val>"),
                "-p" or "/p" or "--property" => ("-p", "<val>"),
                "-o" or "--output" => ("--output", "<path>"),
                "--prefix" or "--cwd" when isNode => (flag == "--prefix" ? "--prefix" : "--cwd", "<path>"),
                _ => (null, null)
            };
            if (option is not null)
            {
                tokens.Add(option + " " + placeholder);
                if (separator < 0 && i + 1 < args.Length)
                {
                    i++;
                }

                continue;
            }

            tokens.Add(arg.StartsWith('-') ? "<val>" : IsProjectArgument(arg) ? "<proj>" : arg.Contains('/') ? "<path>" : "<val>");
        }

        return string.Join(' ', tokens);
    }

    private static bool IsProjectArgument(string value) =>
        Regex.IsMatch(value, @"\.(?:csproj|fsproj|vbproj|vcxproj|proj|sln|slnx)$");

    private static Evidence Diagnose(string output, Command command)
    {
        bool Has(string value) => output.Contains(value, StringComparison.OrdinalIgnoreCase);

        var activationError = command.Family == "activate" && ActivationError.IsMatch(output);
        if (command.ReadOnlyAfterActivation)
        {
            return new(activationError ? Sdk : null, Unknown, false, false, false, [], activationError ? "ActivationFailed" : null);
        }

        bool IsDiagnostic(string marker)
        {
            if (!Has(marker))
            {
                return false;
            }

            foreach (var line in output.AsSpan().EnumerateLines())
            {
                if (line.Contains(marker, StringComparison.OrdinalIgnoreCase) &&
                    !line.Contains("missing a readme", StringComparison.OrdinalIgnoreCase) &&
                    (line.Contains("error ", StringComparison.OrdinalIgnoreCase) || line.Contains("error:", StringComparison.OrdinalIgnoreCase) ||
                    line.Contains("failed", StringComparison.OrdinalIgnoreCase) || line.Contains("cannot", StringComparison.OrdinalIgnoreCase) ||
                    line.TrimStart().StartsWith("missing ", StringComparison.OrdinalIgnoreCase) || line.Contains(" is missing", StringComparison.OrdinalIgnoreCase) ||
                    line.Contains("invalid", StringComparison.OrdinalIgnoreCase) || line.Contains("not found", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }

            return false;
        }

        var bucket = Has("MSB4019") && IsDiagnostic("GenerateFiles") ? GenerateFiles
            : Has("MSB1001") || (command.Family == "build wrapper" && (Has("parameter cannot be found") || Has("ParameterBindingException") ||
                Has("ParameterBindingValidationException") || Has("NamedParameterNotFound") || Has("unknown argument") || Has("unknown option"))) ? Flags
            : MissingGitSubmodule.IsMatch(output) ? Submodule
            : IsDiagnostic("ValidateNativeComponentsBuilt") || IsDiagnostic("UseIisNativeAssets") || Has("Microsoft.Cpp.Default.props") || Has("MSB8020") ||
                Has("C++ toolset") || IsDiagnostic("vswhere") || command.Family == "vswhere" || MissingNativePrerequisite.IsMatch(output) ? Native
            : IsDiagnostic("Internal.Assets") ? Assets
            : IsDiagnostic("ASPNETCORE_SHARED_DOTNET_DIR") ? SharedSdk
            : Has("NETSDK1004") ? ColdRestore
            : Has("testhost") && (Has("hostfxr") || Has("install or update .NET") || Has("framework was not found") || Has("runtime was not found") ||
                Has("No frameworks were found") || Has("compatible framework version")) ? TestHost
            : Has("NETSDK1226") || Has("NETSDK1045") || Has("A compatible .NET SDK was not found") || GlobalSdkMissing.IsMatch(output) ||
                activationError || (command.Family == "activate" && !command.Ambiguous && Has("NET Core has not been installed")) ? Sdk
            : IsDiagnostic("BuildNodeJS") || (Has("MSB3030") && (IsDiagnostic(".js") || IsDiagnostic(".css") || IsDiagnostic("node_modules") || IsDiagnostic("wwwroot"))) ||
                (!command.Ambiguous && (command.Family.StartsWith("npm ", StringComparison.Ordinal) || command.Family.StartsWith("yarn ", StringComparison.Ordinal))) ? Node
            : Has("MSB4019") ? Imports
            : null;
        var unknown = Has("msquic") || Has("quicexception") ? UnknownQuic
            : Has("openssl") ? UnknownOpenSsl
            : command.Target.Contains("kestrel", StringComparison.Ordinal) || Has("kestrel") ? UnknownKestrel
            : Unknown;
        var tag = bucket == Flags ? "ParameterBinding"
            : bucket == Submodule ? "MissingSubmodule"
            : bucket == TestHost ? "MissingTesthostRuntime"
            : bucket == SharedSdk ? "SharedDotnet"
            : bucket == Assets ? "InternalAssets"
            : bucket == GenerateFiles ? "GenerateFiles"
            : bucket == Native ? "NativeToolset"
            : bucket == Node ? "NodeBuild"
            : activationError ? "ActivationFailed"
            : bucket == Sdk && !Has("NETSDK") ? "MissingSdk"
            : unknown == UnknownQuic ? "QUIC"
            : unknown == UnknownOpenSsl ? "OpenSSL"
            : unknown == UnknownKestrel ? "Kestrel"
            : null;
        var codes = DiagnosticCode.Matches(output).Select(match => match.Groups["code"].Value)
            .Where(code => code.All(char.IsAsciiLetterOrDigit)).Select(code => code.ToUpperInvariant()).Distinct(StringComparer.Ordinal).ToArray();
        return new(bucket, unknown, CompilerError.IsMatch(output), command.RunsTests && FailedTestSummary.IsMatch(output),
            command.Family == "activate" && command.Ambiguous && BuildFailedSummary.IsMatch(output), codes, tag);
    }

    private static Evidence CombineEvidence(Evidence first, Evidence last) =>
        new(last.Bucket ?? first.Bucket, last.UnknownBucket == Unknown ? first.UnknownBucket : last.UnknownBucket,
            first.CompilerError || last.CompilerError, first.TestFailure || last.TestFailure, first.BuildFailure || last.BuildFailure,
            first.Codes.Union(last.Codes, StringComparer.Ordinal).ToArray(), last.Tag ?? first.Tag);

    private static void Analyze(List<Attempt> attempts, int session, List<Observation> observations)
    {
        Attempt? targeted = null;
        foreach (var attempt in attempts)
        {
            var command = attempt.Command;
            var duration = attempt.End - attempt.Start;
            // MSBuild wrappers can echo a failing test exit without reporting an independent build failure.
            var hasBuildCode = attempt.Evidence.Codes.Any(code => code is not ("MSB3073" or "MSB4181"));
            if (attempt.Evidence.TestFailure && attempt.Evidence.Bucket is null && !hasBuildCode)
            {
                continue;
            }

            var bucket = !attempt.Success
                ? attempt.Evidence.Bucket ?? (!attempt.Evidence.CompilerError &&
                    (!command.Ambiguous || (command.Family == "activate" && (hasBuildCode || attempt.Evidence.BuildFailure))) &&
                    duration >= HighCost ? attempt.Evidence.UnknownBucket : null)
                : null;
            var fallback = command.Fallback;
            if (targeted is not null && targeted.End <= attempt.Start && attempt.Start - targeted.End <= FallbackWindow && fallback is not null &&
                duration >= HighCost && !command.Ambiguous &&
                (!command.Targeted || (fallback == NodeFallback && targeted.Command.SkipsNode) || (fallback == NativeFallback && targeted.Command.SkipsNative) ||
                    (fallback == NativeFallback && command.Target.EndsWith(".vcxproj", StringComparison.Ordinal))))
            {
                observations.Add(new(fallback, session, attempt, true, null));
            }
            else if (bucket is not null)
            {
                var next = attempts.Where(a => a.Success && a.Evidence.Bucket != Sdk && a.Start >= attempt.End && a.End > attempt.End &&
                        a.Command.Family == command.Family && a.Command.Target == command.Target && a.Command.Directory == command.Directory && !a.Command.Ambiguous)
                    .MinBy(a => a.End);
                observations.Add(new(bucket, session, attempt, false, next is null ? null : next.End - attempt.End));
            }

            if (command.Targeted && (fallback is null || command.SkipsNode || command.SkipsNative))
            {
                targeted = attempt;
            }
        }
    }

    private static double UnionSeconds(IEnumerable<Attempt> attempts)
    {
        var seconds = 0d;
        var end = DateTimeOffset.MinValue;
        foreach (var attempt in attempts.OrderBy(a => a.Start))
        {
            var start = attempt.Start > end ? attempt.Start : end;
            if (attempt.End > start)
            {
                seconds += (attempt.End - start).TotalSeconds;
            }

            if (attempt.End > end)
            {
                end = attempt.End;
            }
        }

        return seconds;
    }

    internal static string Render(Report report, bool json)
    {
        if (json)
        {
            return JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }) + Environment.NewLine;
        }

        var text = new StringBuilder("# ASP.NET Core build-loop audit\n\n");
        text.AppendLine(FormattableString.Invariant($"Window: {report.Days} days. Sessions with timed build-loop commands: {report.Sessions}."));
        text.AppendLine(FormattableString.Invariant($"Skipped: {report.Unreadable} unreadable sessions, {report.Malformed} malformed event lines, {report.Unmatched} unpaired or unfinished invocations."));
        text.AppendLine("\nWall time is summed per cluster, merging overlaps within each session and cluster; compound calls and polled completions can overestimate command time. Recovery is measured from failure completion to the next comparable success in the same session. Unknown failures and possible fallbacks are reported only at one minute or more.\n");
        AddTable("Net-new friction", report.NetNew);
        AddTable("Known / recently addressed", report.Known);
        return text.ToString();

        void AddTable(string title, Row[] rows)
        {
            text.Append("## ").AppendLine(title).AppendLine();
            if (rows.Length == 0)
            {
                text.AppendLine("None observed.\n");
                return;
            }

            text.AppendLine("| Subsystem | Cluster | Wasted time (min) | Sessions | Failures | Fallbacks | Median recovery (min; samples) | Top signatures | Top command shapes |");
            text.AppendLine("|---|---|---:|---:|---:|---:|---:|---|---|");
            foreach (var row in rows)
            {
                var recovery = row.MedianRecoverySeconds is double seconds ? FormattableString.Invariant($"{seconds / 60:F1}; {row.RecoverySamples}") : "-";
                var label = row.Known is null ? row.Label : $"{row.Label} ({row.Known})";
                text.AppendLine(FormattableString.Invariant($"| {row.Subsystem} | {label} | {row.WastedSeconds / 60:F1} | {row.AffectedSessions} | {row.Failures} | {row.Fallbacks} | {recovery} | {FormatClues(row.TopSignatures)} | {FormatClues(row.TopCommandShapes)} |"));
            }

            static string FormatClues(Clue[] clues) => string.Join(", ", clues.Select(clue => FormattableString.Invariant($"`{clue.Value}` ({clue.Count})")));

            text.AppendLine();
        }
    }

    private sealed record Options(string State, string Repo, int Days, bool Json, string? Output, bool AllowRepoOutput);
    private sealed record Workspace(string Root, string Cwd);
    private sealed record Bucket(string Subsystem, string Label, string? Known = null);
    private sealed record Command(string Family, string Target, bool Targeted, bool SkipsNode, bool SkipsNative, Bucket? Fallback, string Shape,
        bool Ambiguous = false, string Directory = "", bool RunsTests = false, bool ReadOnlyAfterActivation = false);
    private sealed record Invocation(DateTimeOffset Start, Command Command);
    private sealed record Pending(Invocation Invocation, Evidence Evidence);
    private sealed record Evidence(Bucket? Bucket, Bucket UnknownBucket, bool CompilerError, bool TestFailure, bool BuildFailure, string[] Codes, string? Tag);
    private sealed record Attempt(DateTimeOffset Start, DateTimeOffset End, Command Command, bool Success, Evidence Evidence);
    private sealed record Observation(Bucket Bucket, int Session, Attempt Attempt, bool Fallback, TimeSpan? Recovery);
    internal sealed record Clue(string Value, int Count);
    internal sealed record Row(string Subsystem, string Label, string? Known, double WastedSeconds, int AffectedSessions, int Failures, int Fallbacks, int RecoverySamples, double? MedianRecoverySeconds, Clue[] TopSignatures, Clue[] TopCommandShapes);
    internal sealed record Report(int Days, int Sessions, int Unreadable, int Malformed, int Unmatched, Row[] NetNew, Row[] Known);
    internal sealed class OutputPathException(string message) : Exception(message);
}
