// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components;

namespace BlazorE2E.Scenarios.MixedRenderModes;

// Services whose state the server persists for the render mode that each one is registered with.

public class InteractiveServerService
{
    [PersistentState] public string State { get; set; }

    [PersistentState(RestoreBehavior = RestoreBehavior.SkipInitialValue)] public string FilteredState { get; set; }
}

public class InteractiveWebAssemblyService
{
    [PersistentState] public string State { get; set; }

    [PersistentState(RestoreBehavior = RestoreBehavior.SkipInitialValue)] public string FilteredState { get; set; }
}

public class InteractiveAutoService
{
    [PersistentState] public string State { get; set; }

    [PersistentState(RestoreBehavior = RestoreBehavior.SkipInitialValue)] public string FilteredState { get; set; }
}
