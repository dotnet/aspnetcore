// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.NotFoundApp;
using BlazorE2E.NotFoundApp.Components;

// A statically rendered Blazor Web App whose handling of "not found" each test chooses through the app's configuration
// (see NotFoundSettings): with or without re-execution, a NotFoundPage, Blazor's router, and more.
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents();

// The router with AuthorizeRouteView (NotFound:AuthorizedPage) authorizes the pages that it renders.
builder.Services.AddAuthorization();

var app = builder.Build();

var settings = NotFoundSettings.From(app.Configuration);
if (settings.ReExecution)
{
    app.UseStatusCodePagesWithReExecute(
        settings.ReExecutionStreams ? "/not-found-reexecute-streaming" : "/not-found-reexecute",
        createScopeForStatusCodePages: true);
}

app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>();

app.Run();