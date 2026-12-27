#!/usr/bin/env dotnet
// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
#:include Lib/*.cs

var candidates = Triage.DiscoverPulls(Triage.GitHub);
if (candidates.Length == 0)
{
    Triage.Report("No eligible pull requests have the Copilot bot assigned.");
}

foreach (var number in candidates)
{
    try
    {
        Triage.Report($"PR #{number}: {Triage.Relay(number, Triage.GitHub, Triage.Rerun)}");
    }
    catch (Exception error) when (Triage.IsQueryError(error))
    {
        var reason = error is InvalidOperationException ? error.Message : "Could not verify the pull request or gate.";
        Triage.Report($"PR #{number}: {reason}");
    }
}
