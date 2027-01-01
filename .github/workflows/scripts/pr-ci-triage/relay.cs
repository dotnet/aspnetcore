#!/usr/bin/env dotnet
// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
#:include Lib/*.cs

var eventName = Triage.Env("GITHUB_EVENT_NAME");
var payload = eventName == "check_run" ? Triage.Json(File.ReadAllText(Triage.Env("GITHUB_EVENT_PATH"))) : default;
var head = Triage.RelayHead(eventName, payload);
var candidates = Triage.DiscoverPulls(Triage.GitHub, head);
if (candidates.Length == 0)
{
    Triage.Report("No eligible pull requests have the Copilot bot assigned.");
}

foreach (var number in candidates)
{
    try
    {
        Triage.Report($"PR #{number}: {Triage.Relay(number, Triage.GitHub, Triage.Rerun, head)}");
    }
    catch (Exception error) when (Triage.IsQueryError(error))
    {
        var reason = error is InvalidOperationException ? error.Message : "Could not verify the pull request or gate.";
        Triage.Report($"PR #{number}: {reason}");
    }
}
