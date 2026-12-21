#!/usr/bin/env dotnet
// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
#:include Lib/*.cs

var candidates = Triage.Select(Triage.Env("GITHUB_EVENT_NAME"), Triage.ReadEvent(), Triage.GitHub);
File.AppendAllText(Triage.Env("GITHUB_OUTPUT"),
    $"prs={Triage.Serialize(candidates)}\nhas_prs={(candidates.Length != 0 ? "true" : "false")}\n");
