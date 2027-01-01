// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

namespace BlazorE2E.StandaloneApp;

/// <summary>
/// Gets the user from the host (<c>api/user</c>, which BlazorE2E.StandaloneHost signs in), like the authentication state
/// provider of a WebAssembly app that ASP.NET Core hosts. From the Selenium suite's BasicTestApp.
/// </summary>
internal sealed class HostAuthenticationStateProvider(IWebAssemblyHostEnvironment environment) : AuthenticationStateProvider
{
    private readonly HttpClient _httpClient = new() { BaseAddress = new Uri(environment.BaseAddress) };

    public override async Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        var claims = await _httpClient.GetFromJsonAsync<UserClaim[]>("api/user");
        var identity = claims is { Length: > 0 }
            ? new ClaimsIdentity(claims.Select(claim => new Claim(claim.Type, claim.Value)), "Host authentication")
            : new ClaimsIdentity();

        return new AuthenticationState(new ClaimsPrincipal(identity));
    }

    private sealed record UserClaim(string Type, string Value);
}
