#!/usr/bin/env dotnet
// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
#:include Lib/*.cs

return Triage.Wake(Triage.ReadEvent(), Triage.GitHub, Triage.DeleteLabel, Console.Out);
