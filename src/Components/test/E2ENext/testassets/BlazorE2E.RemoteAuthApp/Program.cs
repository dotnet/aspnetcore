// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using BlazorE2E.RemoteAuthApp.Components;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BlazorE2E.RemoteAuthApp;

/// <summary>
/// From the Selenium suite's RemoteAuthenticationStartup: a Blazor Web App whose WebAssembly components sign in with OIDC
/// (BlazorE2E.RemoteAuthApp.Client), and a fake identity provider for them at <c>/oidc</c>. The provider signs in Jane Doe,
/// one sign-in at a time, when the request has the extra query parameter that the components add.
/// </summary>
public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddRazorComponents().AddInteractiveWebAssemblyComponents();

        var app = builder.Build();
        app.UseAntiforgery();
        app.MapStaticAssets();
        app.MapRazorComponents<App>()
            .AddInteractiveWebAssemblyRenderMode()
            .AddAdditionalAssemblies(typeof(Client.Routes).Assembly);
        MapIdentityProvider(app.MapGroup("oidc"));

        app.Run();
    }

    private static void MapIdentityProvider(RouteGroupBuilder oidc)
    {
        var issuer = "";
        oidc.MapGet(".well-known/openid-configuration", (HttpRequest request, [FromHeader] string host) =>
        {
            issuer = $"{(request.IsHttps ? "https" : "http")}://{host}";
            return Results.Json(new
            {
                issuer,
                authorization_endpoint = $"{issuer}/oidc/authorize",
                token_endpoint = $"{issuer}/oidc/token",
            });
        });

        var lastCode = "";
        oidc.MapGet("authorize", (string redirect_uri, string? state, string? prompt, bool? preservedExtraQueryParams) =>
        {
            // The provider requires interaction, so a silent sign-in doesn't skip RedirectToLogin.
            if (prompt == "none")
            {
                return Results.Redirect($"{redirect_uri}?error=interaction_required&state={state}");
            }

            // RedirectToLogin adds it; it's lost if the trimmer removes the code that passes it.
            if (preservedExtraQueryParams != true)
            {
                return Results.Redirect($"{redirect_uri}?error=invalid_request&error_description=extraQueryParams%20not%20preserved&state={state}");
            }

            lastCode = Random.Shared.Next().ToString(CultureInfo.InvariantCulture);
            return Results.Redirect($"{redirect_uri}?code={lastCode}&state={state}");
        });

        var jwtHandler = new JsonWebTokenHandler();
        oidc.MapPost("token", ([FromForm] string code) =>
        {
            if (code != lastCode)
            {
                return Results.BadRequest("Bad code");
            }

            return Results.Json(new
            {
                token_type = "Bearer",
                scope = "openid profile",
                expires_in = 3600,
                id_token = jwtHandler.CreateToken(new SecurityTokenDescriptor
                {
                    Issuer = issuer,
                    Audience = "s6BhdRkqt3",
                    Claims = new Dictionary<string, object>
                    {
                        ["sub"] = "248289761001",
                        ["name"] = "Jane Doe",
                    },
                }),
            });
        }).DisableAntiforgery();
    }
}