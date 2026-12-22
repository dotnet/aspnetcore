// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Endpoints;

// Marks the endpoint that renders the app shell. Interactive components are not prerendered on this endpoint.
internal sealed class AppShellMetadata
{
    public static readonly AppShellMetadata Instance = new();
}
