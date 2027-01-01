// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Net.Http.Headers;

namespace Microsoft.AspNetCore.Authentication.Test.OpenIdConnect;

public class UserInfoJwtTests
{
    private const string Issuer = "https://issuer.example";
    private const string ClientId = "client";
    private const string Scheme = "oidc";

    [Theory]
    [InlineData(false, "interface-refresh")]
    [InlineData(true, "interface-refresh")]
    [InlineData(false, "refresh")]
    [InlineData(true, "refresh")]
    [InlineData(false, "last-known-good")]
    [InlineData(true, "last-known-good")]
    [InlineData(false, "valid")]
    [InlineData(true, "valid")]
    [InlineData(false, "no-exp")]
    [InlineData(true, "no-exp")]
    [InlineData(false, "encrypted")]
    [InlineData(true, "encrypted")]
    [InlineData(false, "hs256")]
    [InlineData(true, "hs256")]
    [InlineData(false, "json")]
    [InlineData(true, "json")]
    public async Task ValidResponseMapsClaims(bool legacy, string scenario)
    {
        var result = await SignInAsync(legacy, scenario);
        Assert.Null(result.Failure);
        Assert.Equal(1, result.Events);
        Assert.Equal("Alice", result.Principal?.FindFirst("name")?.Value);
    }

    [Theory]
    [InlineData(false, "interface-disabled")]
    [InlineData(true, "interface-disabled")]
    [InlineData(false, "interface-stale")]
    [InlineData(true, "interface-stale")]
    [InlineData(false, "interface-pinned")]
    [InlineData(true, "interface-pinned")]
    [InlineData(false, "interface-resolver")]
    [InlineData(true, "interface-resolver")]
    [InlineData(false, "interface-issuer")]
    [InlineData(true, "interface-issuer")]
    [InlineData(false, "explicit-issuer")]
    [InlineData(true, "explicit-issuer")]
    [InlineData(false, "resolver")]
    [InlineData(true, "resolver")]
    [InlineData(false, "signature")]
    [InlineData(true, "signature")]
    [InlineData(false, "unsigned")]
    [InlineData(true, "unsigned")]
    [InlineData(false, "issuer")]
    [InlineData(true, "issuer")]
    [InlineData(false, "audience")]
    [InlineData(true, "audience")]
    [InlineData(false, "subject")]
    [InlineData(true, "subject")]
    [InlineData(false, "encrypted-subject")]
    [InlineData(true, "encrypted-subject")]
    [InlineData(false, "expired")]
    [InlineData(true, "expired")]
    [InlineData(false, "malformed")]
    [InlineData(true, "malformed")]
    [InlineData(false, "hs256-no-key")]
    [InlineData(true, "hs256-no-key")]
    [InlineData(false, "hs256-wrong-key")]
    [InlineData(true, "hs256-wrong-key")]
    [InlineData(false, "pinned-key")]
    [InlineData(true, "pinned-key")]
    [InlineData(false, "require-exp")]
    [InlineData(true, "require-exp")]
    public async Task InvalidJwtDoesNotReachUserInformationReceived(bool legacy, string scenario)
    {
        var result = await SignInAsync(legacy, scenario);
        Assert.NotNull(result.Failure);
        Assert.Null(result.Principal);
        Assert.Equal(0, result.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task JsonSubjectMismatchIsValidatedAfterEventUnlessHandled(bool legacy)
    {
        var rejected = await SignInAsync(legacy, "json-subject");
        Assert.Equal(1, rejected.Events);
        Assert.IsAssignableFrom<OpenIdConnectProtocolException>(rejected.Failure);
        Assert.Null(rejected.Principal);

        var handled = await SignInAsync(legacy, "json-handled");
        Assert.Equal(1, handled.Events);
        Assert.Null(handled.Failure);
        Assert.Null(handled.Principal);
    }

    private static async Task<(ClaimsPrincipal? Principal, Exception? Failure, int Events)> SignInAsync(bool legacy, string scenario)
    {
        using var rsa = RSA.Create(2048);
        var signingKey = new RsaSecurityKey(rsa) { KeyId = "rsa" };
        var clientSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var userInfoKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(clientSecret));
        var encryptionKey = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        var configuration = new OpenIdConnectConfiguration
        {
            Issuer = Issuer,
            AuthorizationEndpoint = Issuer + "/authorize",
            TokenEndpoint = Issuer + "/token",
            UserInfoEndpoint = Issuer + "/userinfo",
        };
        configuration.SigningKeys.Add(new RsaSecurityKey(rsa.ExportParameters(false)) { KeyId = signingKey.KeyId });
        var tokens = new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false };
        var signing = new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256);
        // Only UserInfo uses the rotated key. The ID token must validate against the initial metadata.
        var interfaceOnly = scenario.StartsWith("interface-", StringComparison.Ordinal);
        using var rotatedRsa = interfaceOnly || scenario is "refresh" or "last-known-good" ? RSA.Create(2048) : null;
        var userInfoSigning = signing;
        if (rotatedRsa != null)
        {
            var rotatedKey = new RsaSecurityKey(rotatedRsa) { KeyId = "userinfo" };
            userInfoSigning = new SigningCredentials(rotatedKey, SecurityAlgorithms.RsaSha256);
        }

        var userInfo = scenario switch
        {
            "json" => """{"sub":"alice","name":"Alice"}""",
            "json-subject" or "json-handled" => """{"sub":"bob","name":"Alice"}""",
            "malformed" => "not-a-token",
            _ => tokens.CreateToken(new SecurityTokenDescriptor
            {
                Issuer = scenario is "issuer" or "interface-issuer" ? Issuer + "/other" : Issuer,
                Audience = scenario == "audience" ? "other-client" : ClientId,
                Claims = new Dictionary<string, object>
                {
                    ["sub"] = scenario is "subject" or "encrypted-subject" ? "bob" : "alice",
                    ["name"] = "Alice",
                },
                Expires = scenario is "no-exp" or "require-exp" ? null : DateTime.UtcNow.AddHours(scenario == "expired" ? -1 : 1),
                SigningCredentials = scenario switch
                {
                    "unsigned" => null,
                    "signature" => new SigningCredentials(new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)), SecurityAlgorithms.HmacSha256),
                    "hs256" or "hs256-no-key" or "hs256-wrong-key" => new SigningCredentials(userInfoKey, SecurityAlgorithms.HmacSha256),
                    _ => userInfoSigning,
                },
                EncryptingCredentials = scenario is "encrypted" or "encrypted-subject"
                    ? new EncryptingCredentials(encryptionKey, SecurityAlgorithms.Aes256KW, SecurityAlgorithms.Aes256CbcHmacSha512)
                    : null,
            }),
        };

        ClaimsPrincipal? principal = null;
        Exception? failure = null;
        var events = 0;
        var validator = new RecordingProtocolValidator { RequireStateValidation = false };
        var isJson = scenario is "json" or "json-subject" or "json-handled";
        var backchannel = new UserInfoBackchannel(userInfo, isJson ? "application/json" : "application/jwt");
        using var client = new HttpClient(backchannel);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddAuthentication("cookies").AddCookie("cookies").AddOpenIdConnect(Scheme, options =>
        {
            options.ClientId = ClientId;
            options.ClientSecret = clientSecret;
            options.UseSecurityTokenValidator = legacy;
            options.ProtocolValidator = validator;
            if (rotatedRsa != null)
            {
                var publicKey = new RsaSecurityKey(rotatedRsa.ExportParameters(false)) { KeyId = userInfoSigning.Key.KeyId };
                var manager = new RotatingConfigurationManager(configuration, publicKey, scenario is not ("last-known-good" or "interface-stale"));
                options.ConfigurationManager = interfaceOnly ? new InterfaceConfigurationManager(manager) : manager;
                options.RefreshOnIssuerKeyNotFound = scenario != "interface-disabled";
                backchannel.OnUserInfoRequest = () => Assert.False(manager.RefreshRequested, "ID-token validation already requested a refresh.");
            }
            else
            {
                options.Configuration = configuration;
            }
            options.ResponseType = OpenIdConnectResponseType.Code;
            options.Backchannel = client;
            options.GetClaimsFromUserInfoEndpoint = true;
            options.TokenValidationParameters.LifetimeValidator = (_, expires, _, _) => expires > DateTime.UtcNow;
            options.TokenValidationParameters.ValidAlgorithms = [SecurityAlgorithms.RsaSha256];
            var userInfoParameters = options.UserInfoTokenValidationParameters;
            userInfoParameters.TokenDecryptionKey = encryptionKey;
            if (scenario is "hs256" or "hs256-wrong-key")
            {
                userInfoParameters.ValidAlgorithms = [SecurityAlgorithms.HmacSha256];
                userInfoParameters.IssuerSigningKey = scenario == "hs256" ? userInfoKey : new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
            }
            if (scenario is "pinned-key" or "interface-pinned")
            {
                userInfoParameters.IssuerSigningKey = userInfoKey;
            }
            if (scenario == "explicit-issuer")
            {
                userInfoParameters.ValidIssuer = Issuer + "/other";
            }
            if (scenario is "resolver" or "interface-resolver")
            {
                userInfoParameters.IssuerSigningKeyResolver = (_, _, _, _) => [userInfoKey];
            }
            if (scenario == "require-exp")
            {
                userInfoParameters.RequireExpirationTime = true;
            }
            options.Events.OnUserInformationReceived = context =>
            {
                events++;
                if (isJson)
                {
                    Assert.Null(validator.Response);
                }
                if (scenario == "json-handled")
                {
                    context.HandleResponse();
                }
                Assert.Equal("Alice", context.User.RootElement.GetProperty("name").GetString());
                return Task.CompletedTask;
            };
            options.Events.OnTicketReceived = context =>
            {
                principal = context.Principal;
                context.HandleResponse();
                return Task.CompletedTask;
            };
            options.Events.OnAuthenticationFailed = context =>
            {
                failure = context.Exception;
                context.HandleResponse();
                return Task.CompletedTask;
            };
        });

        await using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get(Scheme);
        var parameters = options.TokenValidationParameters;
        var lifetimeValidator = parameters.LifetimeValidator;
        var challenge = new DefaultHttpContext { RequestServices = provider };
        challenge.Request.Scheme = "https";
        challenge.Request.Host = new HostString("client.example");
        await challenge.ChallengeAsync(Scheme);
        var query = QueryHelpers.ParseQuery(new Uri(challenge.Response.Headers.Location.ToString()).Query);
        backchannel.IdToken = tokens.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = ClientId,
            Claims = new Dictionary<string, object> { ["sub"] = "alice", ["nonce"] = query["nonce"].ToString() },
            IssuedAt = DateTime.UtcNow,
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = signing,
        });

        await using var scope = provider.CreateAsyncScope();
        var callback = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        callback.Request.Method = HttpMethods.Get;
        callback.Request.Scheme = "https";
        callback.Request.Host = challenge.Request.Host;
        callback.Request.Path = options.CallbackPath;
        callback.Request.QueryString = QueryString.Create("state", query["state"].ToString()).Add("code", "code");
        callback.Request.Headers.Cookie = string.Join("; ", SetCookieHeaderValue.ParseList(challenge.Response.Headers.SetCookie.Select(value => value!).ToArray())
            .Select(cookie => $"{cookie.Name}={cookie.Value}"));
        var handler = await scope.ServiceProvider.GetRequiredService<IAuthenticationHandlerProvider>().GetHandlerAsync(callback, Scheme);
        Assert.True(await Assert.IsAssignableFrom<IAuthenticationRequestHandler>(handler).HandleRequestAsync());
        Assert.Equal(1, backchannel.UserInfoRequestCount);
        Assert.Same(parameters, options.TokenValidationParameters);
        Assert.Same(lifetimeValidator, parameters.LifetimeValidator);
        Assert.True(parameters.RequireExpirationTime);
        Assert.Null(parameters.IssuerSigningKeys);
        Assert.Null(parameters.ValidIssuers);
        Assert.Null(parameters.IssuerSigningKey);
        Assert.Null(parameters.TokenDecryptionKey);
        Assert.Equal(SecurityAlgorithms.RsaSha256, Assert.Single(parameters.ValidAlgorithms));
        if (scenario == "json-handled")
        {
            Assert.Null(validator.Response);
        }
        else if (scenario is "valid" or "json-subject")
        {
            Assert.Equal(userInfo, validator.Response);
        }
        else if (scenario is "refresh" or "last-known-good")
        {
            Assert.True(((RotatingConfigurationManager)options.ConfigurationManager!).RefreshRequested);
        }
        else if (options.ConfigurationManager is InterfaceConfigurationManager manager)
        {
            var expectedRefreshes = scenario is "interface-refresh" or "interface-stale" ? 1 : 0;
            Assert.Equal(expectedRefreshes, manager.RefreshCount);
            Assert.Equal(expectedRefreshes, manager.ReadsAfterRefresh);
            if (scenario == "interface-issuer")
            {
                Assert.IsType<SecurityTokenInvalidIssuerException>(failure);
            }
            else if (scenario is "interface-disabled" or "interface-stale")
            {
                Assert.IsType<SecurityTokenSignatureKeyNotFoundException>(failure);
            }
        }
        Assert.Equal(scenario == "explicit-issuer" ? Issuer + "/other" : null, options.UserInfoTokenValidationParameters.ValidIssuer);
        Assert.Null(options.UserInfoTokenValidationParameters.ConfigurationManager);
        Assert.Null(options.UserInfoTokenValidationParameters.ValidAudience);
        Assert.Null(options.UserInfoTokenValidationParameters.IssuerSigningKeys);
        return (principal, failure, events);
    }

    private sealed class RecordingProtocolValidator : OpenIdConnectProtocolValidator
    {
        public string? Response { get; private set; }

        public override void ValidateUserInfoResponse(OpenIdConnectProtocolValidationContext validationContext)
        {
            Response = validationContext.UserInfoEndpointResponse;
            base.ValidateUserInfoResponse(validationContext);
        }
    }

    private sealed class RotatingConfigurationManager : BaseConfigurationManager, IConfigurationManager<OpenIdConnectConfiguration>
    {
        private readonly OpenIdConnectConfiguration _stale;
        private readonly OpenIdConnectConfiguration _current;

        public RotatingConfigurationManager(OpenIdConnectConfiguration initial, SecurityKey rotatedKey, bool refreshSucceeds)
        {
            _stale = initial;
            var valid = new OpenIdConnectConfiguration
            {
                Issuer = initial.Issuer,
                AuthorizationEndpoint = initial.AuthorizationEndpoint,
                TokenEndpoint = initial.TokenEndpoint,
                UserInfoEndpoint = initial.UserInfoEndpoint,
                SigningKeys = { initial.SigningKeys.Single(), rotatedKey },
            };
            _current = refreshSucceeds ? valid : initial;
            if (!refreshSucceeds)
            {
                LastKnownGoodConfiguration = valid;
            }
        }

        public bool RefreshRequested { get; private set; }

        public override void RequestRefresh() => RefreshRequested = true;

        public Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancel)
            => Task.FromResult(RefreshRequested ? _current : _stale);

        public override async Task<BaseConfiguration> GetBaseConfigurationAsync(CancellationToken cancel)
            => await GetConfigurationAsync(cancel);
    }

    // Do not expose BaseConfigurationManager: the handler must perform the refresh itself.
    private sealed class InterfaceConfigurationManager(RotatingConfigurationManager inner) : IConfigurationManager<OpenIdConnectConfiguration>
    {
        public int RefreshCount { get; private set; }
        public int ReadsAfterRefresh { get; private set; }

        public void RequestRefresh()
        {
            RefreshCount++;
            inner.RequestRefresh();
        }

        public Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancel)
        {
            if (inner.RefreshRequested)
            {
                ReadsAfterRefresh++;
            }
            return inner.GetConfigurationAsync(cancel);
        }
    }

    private sealed class UserInfoBackchannel(string userInfo, string mediaType) : HttpMessageHandler
    {
        public string IdToken { get; set; } = default!;
        public int UserInfoRequestCount { get; private set; }
        public Action? OnUserInfoRequest { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/token")
            {
                return Task.FromResult(new HttpResponseMessage
                {
                    Content = JsonContent.Create(new { id_token = IdToken, access_token = "access", token_type = "Bearer" }),
                });
            }

            Assert.Equal("/userinfo", request.RequestUri.AbsolutePath);
            Assert.Equal("Bearer access", request.Headers.Authorization?.ToString());
            OnUserInfoRequest?.Invoke();
            UserInfoRequestCount++;
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(userInfo, Encoding.UTF8, mediaType) });
        }
    }
}
