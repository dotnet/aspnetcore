// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Endpoints;

// The page component for the app shell endpoint. The shell's content comes from the interactive
// router once the application starts in the browser, so the page itself renders nothing.
// A router that isn't interactive renders the page on the server, and it looks up the endpoint's
// route on the page type.
[Route(ServiceWorkerEndpoints.AppShellRoute)]
internal sealed class AppShellPage : IComponent
{
    public void Attach(RenderHandle renderHandle)
    {
    }

    public Task SetParametersAsync(ParameterView parameters) => Task.CompletedTask;
}
