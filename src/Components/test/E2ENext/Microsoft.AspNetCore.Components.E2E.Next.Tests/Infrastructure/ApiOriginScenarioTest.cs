// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// A scenario test whose scenarios call an API on another origin: another instance of the Blazor Web App that serves the
/// API with CORS (<see cref="BlazorE2E.WebApp.ApiOrigin"/>). The browser reaches it at its direct URL, which is another
/// origin than the test proxy's.
/// </summary>
public abstract partial class ApiOriginScenarioTest : ScenarioTest
{
    private AppInstance? _apiOrigin;

    /// <summary>The base URL of the API, with a trailing slash.</summary>
    protected string ApiOriginUrl => (_apiOrigin ?? throw new InvalidOperationException("The API origin starts with the test's app.")).DirectUrl + "/";

    protected override async Task ConfigureAppAsync(TestOptions options)
    {
        await base.ConfigureAppAsync(options);
        _apiOrigin = await StartAppAsync<BlazorE2E.WebApp.AppRenderMode>(new AppStartOptions
        {
            Configuration = { [BlazorE2E.WebApp.ApiOrigin.ConfigurationKey] = "true" },
        });
    }
}
