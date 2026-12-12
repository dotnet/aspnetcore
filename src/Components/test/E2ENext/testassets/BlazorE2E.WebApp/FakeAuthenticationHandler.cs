// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace BlazorE2E.WebApp;

// The app's own sign-in, from the Selenium suite's test server: completely insecure, with no password, for tests only. A
// request with a username parameter signs in as that user, or out when it's empty, and the fake_username cookie keeps the
// user for later requests. The nameClaimType and roleClaimType parameters choose the principal's claim types, which the
// authentication state scenarios pass to WebAssembly.
internal sealed class FakeAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "FakeAuthentication";

    private const string CookieName = "fake_username";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var query = Request.Query;
        var username = query.TryGetValue("username", out var usernameParameter) ? usernameParameter.ToString() : Request.Cookies[CookieName];
        if (query.ContainsKey("username"))
        {
            if (string.IsNullOrEmpty(username))
            {
                Response.Cookies.Delete(CookieName);
            }
            else
            {
                // A session cookie, which ends with the test's browser context.
                Response.Cookies.Append(CookieName, username);
            }
        }

        if (string.IsNullOrEmpty(username))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var nameClaimType = query.TryGetValue("nameClaimType", out var nameClaimTypeParameter) ? nameClaimTypeParameter.ToString() : ClaimTypes.Name;
        var roleClaimType = query.TryGetValue("roleClaimType", out var roleClaimTypeParameter) ? roleClaimTypeParameter.ToString() : ClaimTypes.Role;
        Claim[] claims =
        [
            new(nameClaimType, username),
            new(roleClaimType, "test-role-1"),
            new(roleClaimType, "test-role-2"),
            new("test-claim", "Test claim value"),
        ];

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "FakeAuthenticationType", nameClaimType, roleClaimType));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }
}
