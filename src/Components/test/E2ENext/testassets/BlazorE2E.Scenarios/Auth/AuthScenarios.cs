// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace BlazorE2E.Scenarios.Auth;

/// <summary>
/// The authorization rules and services of the auth scenarios, which the Blazor Web App registers on the server and in
/// WebAssembly, and the standalone app registers with the user from its host. The WebView host doesn't run them.
/// </summary>
public static class AuthScenarios
{
    public static IServiceCollection AddAuthScenarioServices(this IServiceCollection services)
    {
        services.AddAuthorizationCore(options =>
        {
            options.AddPolicy("NameMustStartWithB", policy =>
                policy.RequireAssertion(context => context.User.Identity?.Name?.StartsWith('B') ?? false));

            options.AddPolicy("SlowPolicyRequiringGate", policy => policy.AddRequirements(new SlowPolicyRequirement()));
        });

        services.AddScoped<AsyncAuthorizationGate>();
        services.AddScoped<IAuthorizationHandler, SlowPolicyHandler>();
        services.AddCascadingAuthenticationState();
        return services;
    }

    /// <summary>
    /// Whether the app's router renders the page through <c>AuthorizeRouteView</c>: the pages of the auth scenarios,
    /// which share one <c>AuthorizeRouteView</c> and its <see cref="AuthLayout"/>, as with an app's router.
    /// </summary>
    public static bool UsesAuthorizeRouteView(Type pageType) => pageType.Namespace == typeof(AuthLayout).Namespace;

    private sealed class SlowPolicyRequirement : IAuthorizationRequirement;

    // Succeeds when the page releases the scope's gate.
    private sealed class SlowPolicyHandler(AsyncAuthorizationGate gate) : AuthorizationHandler<SlowPolicyRequirement>
    {
        protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, SlowPolicyRequirement requirement)
        {
            if (await gate.WaitAsync())
            {
                context.Succeed(requirement);
            }
        }
    }
}
