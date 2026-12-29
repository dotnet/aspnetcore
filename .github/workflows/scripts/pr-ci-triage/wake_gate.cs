#!/usr/bin/env dotnet
// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
#:include Lib/*.cs

using System.Globalization;

try
{
    var payload = Triage.Json(File.ReadAllText(Triage.Env("GITHUB_EVENT_PATH")));
    var decision = Evaluate();
    Triage.Report(decision.Reason);
    if (decision.Kind == ResultKind.Signal)
    {
        await LogExcerpt.Enrich(decision.Failures);
        var current = Evaluate();
        if (current.Kind != ResultKind.Signal)
        {
            Triage.Report(current.Reason);
            return 0;
        }

        foreach (var failure in current.Failures)
        {
            var enriched = decision.Failures.FirstOrDefault(previous => previous.Kind == failure.Kind &&
                (failure.Kind == "test" ? previous.ConsoleUrl == failure.ConsoleUrl : previous.DetailsUrl == failure.DetailsUrl));
            failure.LogExcerpt = enriched?.LogExcerpt;
            failure.LogExcerptStatus = enriched?.LogExcerptStatus;
        }
        Triage.WriteGateFailure(current, Console.Out);
        return Triage.WakeExitCode;
    }

    Decision Evaluate() => Triage.EvaluateGate(payload,
        long.Parse(Triage.Env("GITHUB_RUN_ID"), CultureInfo.InvariantCulture),
        int.Parse(Triage.Env("GITHUB_RUN_ATTEMPT"), CultureInfo.InvariantCulture),
        Triage.Env("GITHUB_TRIGGERING_ACTOR"), Triage.GitHub);
}
catch (Exception error) when (Triage.IsQueryError(error))
{
    Console.WriteLine("::warning::Could not verify Build Insights. The gate did not signal a failure.");
    Triage.Report("Could not verify Build Insights. The gate did not signal a failure.");
}

return 0;
