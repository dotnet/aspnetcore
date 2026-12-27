#!/usr/bin/env dotnet
// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
#:include Lib/*.cs

var optedIn = Triage.OptIn(Environment.GetEnvironmentVariable("BI_WAKE_PRS"));
if (optedIn.Count == 0)
{
    Triage.Report("No valid pull requests are opted in.");
}

foreach (var number in optedIn)
{
    try
    {
        Triage.Report($"PR #{number}: {Triage.Relay(number, optedIn, Triage.GitHub, Triage.Rerun)}");
    }
    catch (Exception error) when (Triage.IsQueryError(error))
    {
        var reason = error is InvalidOperationException ? error.Message : "Could not verify the pull request or gate.";
        Triage.Report($"PR #{number}: {reason}");
    }
}
