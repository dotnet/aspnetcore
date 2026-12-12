// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class TestSignInTests
{
    [Fact]
    public void KeepsTheNameIdentifierOfATestUser()
    {
        var user = new TestUser("bob") { Claims = { new(ClaimTypes.NameIdentifier, "42") } };

        Assert.True(TestSignIn.TryDeserialize(TestSignIn.Serialize(user), out _, out var principal));

        Assert.Equal("42", Assert.Single(principal.FindAll(ClaimTypes.NameIdentifier)).Value);
        Assert.Equal("bob", principal.Identity.Name);
    }

    [Theory]
    [InlineData("not base64url!")]
    [InlineData("W10")]                  // []
    [InlineData("eyJ1c2VyIjoiIn0")]      // {"user":""}
    [InlineData("eyJuYW1lIjoiYm9iIn0")]  // {"name":"bob"}, without roles and claims
    public void RejectsCookiesThatItDidNotWrite(string value)
    {
        Assert.False(TestSignIn.TryDeserialize(value, out _, out _));
    }

    // An app with one scheme can rely on it being the default for everything, which the test scheme would end.
    [Fact]
    public async Task KeepsAnAppsOnlySchemeAsItsDefaultExceptForAuthentication()
    {
        using var services = BuildServices(authentication => authentication.AddScheme<AuthenticationSchemeOptions, AppHandler>("App", configureOptions: null));
        var schemes = services.GetRequiredService<IAuthenticationSchemeProvider>();

        Assert.Equal(TestSignIn.SchemeName, (await schemes.GetDefaultAuthenticateSchemeAsync())?.Name);
        Assert.Equal("App", (await schemes.GetDefaultChallengeSchemeAsync())?.Name);
        Assert.Equal("App", (await schemes.GetDefaultForbidSchemeAsync())?.Name);
        Assert.Equal("App", (await schemes.GetDefaultSignInSchemeAsync())?.Name);
        Assert.Equal("App", (await schemes.GetDefaultSignOutSchemeAsync())?.Name);
    }

    [Fact]
    public async Task LeavesAnAppWithoutADefaultSchemeWithoutOneExceptForAuthentication()
    {
        using var services = BuildServices(authentication => authentication
            .AddScheme<AuthenticationSchemeOptions, AppHandler>("App", configureOptions: null)
            .AddScheme<AuthenticationSchemeOptions, AppHandler>("Other", configureOptions: null));
        var schemes = services.GetRequiredService<IAuthenticationSchemeProvider>();

        Assert.Equal(TestSignIn.SchemeName, (await schemes.GetDefaultAuthenticateSchemeAsync())?.Name);
        Assert.Null(await schemes.GetDefaultChallengeSchemeAsync());
    }

    private static ServiceProvider BuildServices(Action<AuthenticationBuilder> configureAuthentication)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        configureAuthentication(services.AddAuthentication());
        TestSignIn.AddTo(services);
        return services.BuildServiceProvider();
    }

    private sealed class AppHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(AuthenticateResult.NoResult());
    }
}
