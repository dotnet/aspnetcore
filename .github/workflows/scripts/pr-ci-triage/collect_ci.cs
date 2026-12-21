#!/usr/bin/env dotnet
// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
#:include Lib/*.cs

var (evidence, reason) = Triage.Collect(args[0], Environment.GetEnvironmentVariable("EXPECTED_SHA") ?? "", Triage.GitHub);
if (evidence is null)
{
    Console.WriteLine($"Skipping PR #{args[0]}: {reason}");
    return;
}

await LogExcerpt.Enrich(evidence.Failures);
Directory.CreateDirectory(args[1]);
File.WriteAllText(Path.Combine(args[1], "evidence.json"), Triage.Serialize(evidence, indented: true) + "\n");
File.WriteAllText(Path.Combine(args[1], "comment.md"), Triage.Render(evidence));
if (Environment.GetEnvironmentVariable("GITHUB_OUTPUT") is { Length: > 0 } output)
{
    File.AppendAllText(output, $"head_sha={evidence.Pr.HeadSha}\nbase_sha={evidence.Pr.BaseSha}\n");
}
