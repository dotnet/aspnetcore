// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity.Test;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Net.Http.Headers;

namespace Microsoft.AspNetCore.Identity.InMemory;

public class FunctionalTest : LoggedTest
{
    const string TestPassword = "[PLACEHOLDER]-1a";
    const string NewPassword = "[PLACEHOLDER]-2a";

    [Fact]
    public async Task CanChangePasswordOptions()
    {
        var server = await CreateServer(services => services.Configure<IdentityOptions>(options =>
        {
            options.Password.RequireUppercase = false;
            options.Password.RequireNonAlphanumeric = false;
            options.Password.RequireDigit = false;
        }));

        var transaction1 = await SendAsync(server, "http://example.com/createSimple");

        // Assert
        Assert.Equal(HttpStatusCode.OK, transaction1.Response.StatusCode);
        Assert.Null(transaction1.SetCookie);
    }

    [Fact]
    public async Task CookieContainsRoleClaim()
    {
        var server = await CreateServer(null, null, null, testCore: true);

        var transaction1 = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, transaction1.Response.StatusCode);
        Assert.Null(transaction1.SetCookie);

        var transaction2 = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, transaction2.Response.StatusCode);
        Assert.NotNull(transaction2.SetCookie);
        Assert.DoesNotContain("; expires=", transaction2.SetCookie);

        var transaction3 = await SendAsync(server, "http://example.com/me", transaction2.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(transaction3, ClaimTypes.Name));
        Assert.Equal("role", FindClaimValue(transaction3, ClaimTypes.Role));
        Assert.Null(transaction3.SetCookie);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CanCreateMeLoginAndCookieStopsWorkingAfterExpiration(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services =>
        {
            services.ConfigureApplicationCookie(options =>
            {
                options.TimeProvider = timeProvider;
                options.ExpireTimeSpan = TimeSpan.FromMinutes(10);
                options.SlidingExpiration = false;
            });
            services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.TimeProvider = timeProvider;
            });
        }, testCore: testCore);

        var transaction1 = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, transaction1.Response.StatusCode);
        Assert.Null(transaction1.SetCookie);

        var transaction2 = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, transaction2.Response.StatusCode);
        Assert.NotNull(transaction2.SetCookie);
        Assert.DoesNotContain("; expires=", transaction2.SetCookie);

        var transaction3 = await SendAsync(server, "http://example.com/me", transaction2.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(transaction3, ClaimTypes.Name));
        Assert.Null(transaction3.SetCookie);

        timeProvider.Advance(TimeSpan.FromMinutes(7));

        var transaction4 = await SendAsync(server, "http://example.com/me", transaction2.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(transaction4, ClaimTypes.Name));
        Assert.Null(transaction4.SetCookie);

        timeProvider.Advance(TimeSpan.FromMinutes(7));

        var transaction5 = await SendAsync(server, "http://example.com/me", transaction2.CookieNameValue);
        Assert.Null(FindClaimValue(transaction5, ClaimTypes.Name));
        Assert.Null(transaction5.SetCookie);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task CanCreateMeLoginAndSecurityStampExtendsExpiration(bool rememberMe, bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services =>
        {
            services.AddSingleton<TimeProvider>(timeProvider);
        }, testCore: testCore);

        var transaction1 = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, transaction1.Response.StatusCode);
        Assert.Null(transaction1.SetCookie);

        var transaction2 = await SendAsync(server, "http://example.com/pwdLogin/" + rememberMe);
        Assert.Equal(HttpStatusCode.OK, transaction2.Response.StatusCode);
        Assert.NotNull(transaction2.SetCookie);
        if (rememberMe)
        {
            Assert.Contains("; expires=", transaction2.SetCookie);
        }
        else
        {
            Assert.DoesNotContain("; expires=", transaction2.SetCookie);
        }

        var transaction3 = await SendAsync(server, "http://example.com/me", transaction2.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(transaction3, ClaimTypes.Name));
        Assert.Null(transaction3.SetCookie);

        // Make sure we don't get a new cookie yet
        timeProvider.Advance(TimeSpan.FromMinutes(10));
        var transaction4 = await SendAsync(server, "http://example.com/me", transaction2.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(transaction4, ClaimTypes.Name));
        Assert.Null(transaction4.SetCookie);

        // Go past SecurityStampValidation interval and ensure we get a new cookie
        timeProvider.Advance(TimeSpan.FromMinutes(21));

        var transaction5 = await SendAsync(server, "http://example.com/me", transaction2.CookieNameValue);
        Assert.NotNull(transaction5.SetCookie);
        Assert.Equal("hao", FindClaimValue(transaction5, ClaimTypes.Name));

        // Make sure new cookie is valid
        var transaction6 = await SendAsync(server, "http://example.com/me", transaction5.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(transaction6, ClaimTypes.Name));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CanAccessOldPrincipalDuringSecurityStampReplacement(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services =>
        {
            services.AddSingleton<TimeProvider>(timeProvider);
            services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.OnRefreshingPrincipal = c =>
                {
                    var newId = new ClaimsIdentity();
                    newId.AddClaim(new Claim("PreviousName", c.CurrentPrincipal.Identity.Name));
                    c.NewPrincipal.AddIdentity(newId);
                    return Task.FromResult(0);
                };
            });
        }, testCore: testCore);

        var transaction1 = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, transaction1.Response.StatusCode);
        Assert.Null(transaction1.SetCookie);

        var transaction2 = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, transaction2.Response.StatusCode);
        Assert.NotNull(transaction2.SetCookie);
        Assert.DoesNotContain("; expires=", transaction2.SetCookie);

        var transaction3 = await SendAsync(server, "http://example.com/me", transaction2.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(transaction3, ClaimTypes.Name));
        Assert.Null(transaction3.SetCookie);

        // Make sure we don't get a new cookie yet
        timeProvider.Advance(TimeSpan.FromMinutes(10));
        var transaction4 = await SendAsync(server, "http://example.com/me", transaction2.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(transaction4, ClaimTypes.Name));
        Assert.Null(transaction4.SetCookie);

        // Go past SecurityStampValidation interval and ensure we get a new cookie
        timeProvider.Advance(TimeSpan.FromMinutes(21));

        var transaction5 = await SendAsync(server, "http://example.com/me", transaction2.CookieNameValue);
        Assert.NotNull(transaction5.SetCookie);
        Assert.Equal("hao", FindClaimValue(transaction5, ClaimTypes.Name));
        Assert.Equal("hao", FindClaimValue(transaction5, "PreviousName"));

        // Make sure new cookie is valid
        var transaction6 = await SendAsync(server, "http://example.com/me", transaction5.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(transaction6, ClaimTypes.Name));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoFactorRememberCookieVerification(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services => services.AddSingleton<TimeProvider>(timeProvider), testCore: testCore);

        var transaction1 = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, transaction1.Response.StatusCode);
        Assert.Null(transaction1.SetCookie);

        var transaction2 = await SendAsync(server, "http://example.com/twofactorRememeber");
        Assert.Equal(HttpStatusCode.OK, transaction2.Response.StatusCode);

        var setCookie = transaction2.SetCookie;
        Assert.Contains(IdentityConstants.TwoFactorRememberMeScheme + "=", setCookie);
        Assert.Contains("; expires=", setCookie);

        var transaction3 = await SendAsync(server, "http://example.com/isTwoFactorRememebered", transaction2.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, transaction3.Response.StatusCode);

        // Wait for validation interval
        timeProvider.Advance(TimeSpan.FromMinutes(30));

        var transaction4 = await SendAsync(server, "http://example.com/isTwoFactorRememebered", transaction2.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, transaction4.Response.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoFactorRememberCookieClearedBySecurityStampChange(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services => services.AddSingleton<TimeProvider>(timeProvider), testCore: testCore);

        var transaction1 = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, transaction1.Response.StatusCode);
        Assert.Null(transaction1.SetCookie);

        var transaction2 = await SendAsync(server, "http://example.com/twofactorRememeber");
        Assert.Equal(HttpStatusCode.OK, transaction2.Response.StatusCode);

        var setCookie = transaction2.SetCookie;
        Assert.Contains(IdentityConstants.TwoFactorRememberMeScheme + "=", setCookie);
        Assert.Contains("; expires=", setCookie);

        var transaction3 = await SendAsync(server, "http://example.com/isTwoFactorRememebered", transaction2.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, transaction3.Response.StatusCode);

        var transaction4 = await SendAsync(server, "http://example.com/signoutEverywhere", transaction2.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, transaction4.Response.StatusCode);

        // Doesn't validate until after interval has passed
        var transaction5 = await SendAsync(server, "http://example.com/isTwoFactorRememebered", transaction2.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, transaction5.Response.StatusCode);

        // Wait for validation interval
        timeProvider.Advance(TimeSpan.FromMinutes(30) + TimeSpan.FromMilliseconds(1));

        var transaction6 = await SendAsync(server, "http://example.com/isTwoFactorRememebered", transaction2.CookieNameValue);
        Assert.Equal(HttpStatusCode.InternalServerError, transaction6.Response.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangingPasswordSignsOutOtherSessionsAfterValidationInterval(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services => services.AddSingleton<TimeProvider>(timeProvider), testCore: testCore);

        var transaction1 = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, transaction1.Response.StatusCode);

        var transaction2 = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, transaction2.Response.StatusCode);
        Assert.NotNull(transaction2.CookieNameValue);
        var currentSessionCookie = transaction2.CookieNameValue;

        var transaction3 = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, transaction3.Response.StatusCode);
        Assert.NotNull(transaction3.CookieNameValue);
        var otherSessionCookie = transaction3.CookieNameValue;

        var transaction4 = await SendAsync(server, "http://example.com/changePassword", currentSessionCookie);
        Assert.Equal(HttpStatusCode.OK, transaction4.Response.StatusCode);
        Assert.NotNull(transaction4.CookieNameValue);

        var transaction5 = await SendAsync(server, "http://example.com/me", otherSessionCookie);
        Assert.Equal("hao", FindClaimValue(transaction5, ClaimTypes.Name));

        timeProvider.Advance(TimeSpan.FromMinutes(30));

        var transaction6 = await SendAsync(server, "http://example.com/me", otherSessionCookie);
        Assert.Equal("hao", FindClaimValue(transaction6, ClaimTypes.Name));
        Assert.Null(transaction6.SetCookie);

        timeProvider.Advance(TimeSpan.FromMilliseconds(1));

        var transaction7 = await SendAsync(server, "http://example.com/me", otherSessionCookie);
        Assert.Null(FindClaimValue(transaction7, ClaimTypes.Name));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangingPasswordDoesNotRemoveExistingPasskeys(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services => services.AddSingleton<TimeProvider>(timeProvider), testCore: testCore);

        var transaction1 = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, transaction1.Response.StatusCode);

        var transaction2 = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, transaction2.Response.StatusCode);
        Assert.NotNull(transaction2.CookieNameValue);

        var transaction3 = await SendAsync(server, "http://example.com/addPasskey", transaction2.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, transaction3.Response.StatusCode);

        var transaction4 = await SendAsync(server, "http://example.com/passkeyCount", transaction2.CookieNameValue);
        Assert.Equal("1", transaction4.ResponseText);

        var transaction5 = await SendAsync(server, "http://example.com/changePassword", transaction2.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, transaction5.Response.StatusCode);
        Assert.NotNull(transaction5.CookieNameValue);

        var transaction6 = await SendAsync(server, "http://example.com/me", transaction5.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(transaction6, ClaimTypes.Name));

        var transaction7 = await SendAsync(server, "http://example.com/passkeyCount", transaction5.CookieNameValue);
        Assert.Equal("1", transaction7.ResponseText);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SessionsAreInvalidatedOnNextRequestWhenValidationIntervalIsZero(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services =>
        {
            services.AddSingleton<TimeProvider>(timeProvider);
            services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.ValidationInterval = TimeSpan.Zero;
            });
        }, testCore: testCore);

        var transaction1 = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, transaction1.Response.StatusCode);

        var transaction2 = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, transaction2.Response.StatusCode);
        Assert.NotNull(transaction2.CookieNameValue);
        var currentSessionCookie = transaction2.CookieNameValue;

        var transaction3 = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, transaction3.Response.StatusCode);
        Assert.NotNull(transaction3.CookieNameValue);
        var otherSessionCookie = transaction3.CookieNameValue;

        var transaction4 = await SendAsync(server, "http://example.com/changePassword", currentSessionCookie);
        Assert.Equal(HttpStatusCode.OK, transaction4.Response.StatusCode);
        Assert.NotNull(transaction4.CookieNameValue);

        timeProvider.Advance(TimeSpan.FromMilliseconds(1));

        var transaction5 = await SendAsync(server, "http://example.com/me", transaction4.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(transaction5, ClaimTypes.Name));

        var transaction6 = await SendAsync(server, "http://example.com/me", otherSessionCookie);
        Assert.Null(FindClaimValue(transaction6, ClaimTypes.Name));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PasskeyCeremonyStateSurvivesSecurityStampValidationWithZeroValidationInterval(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services =>
        {
            services.AddSingleton<IPasskeyHandler<PocoUser>>(new TestPasskeyHandler());
            services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.TimeProvider = timeProvider;
                options.ValidationInterval = TimeSpan.Zero;
            });
            services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme, options =>
            {
                options.TimeProvider = timeProvider;
            });
        }, testCore: testCore);

        var transaction1 = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, transaction1.Response.StatusCode);

        // Begin a passkey ceremony. This stashes ceremony state in the TwoFactorUserId cookie
        // using an empty principal (no user id / security stamp claim).
        var transaction2 = await SendAsync(server, "http://example.com/makePasskeyRequestOptions");
        Assert.Equal(HttpStatusCode.OK, transaction2.Response.StatusCode);
        Assert.Contains(IdentityConstants.TwoFactorUserIdScheme + "=", transaction2.SetCookie);

        // Advance past the (zero) validation interval so the security stamp validator runs
        // on the next request while the ceremony cookie is still within its 5 minute lifetime.
        timeProvider.Advance(TimeSpan.FromMinutes(1));

        // Retrieving the passkey ceremony state authenticates the TwoFactorUserId cookie, exactly
        // as RetrievePasskeyAuthenticationInfoAsync does. The empty ceremony principal must not be
        // rejected by the two-factor security stamp validator, otherwise the ceremony state is lost.
        var transaction3 = await SendAsync(server, "http://example.com/hasTwoFactorUserId", transaction2.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, transaction3.Response.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SlidingRenewalWithShortExpirationStillRevalidatesSecurityStamp(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services =>
        {
            services.AddSingleton<TimeProvider>(timeProvider);
            services.ConfigureApplicationCookie(options =>
            {
                options.ExpireTimeSpan = TimeSpan.FromMinutes(20);
                options.SlidingExpiration = true;
            });
            services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.ValidationInterval = TimeSpan.FromMinutes(30);
            });
        }, testCore: testCore);

        var create = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, create.Response.StatusCode);

        var sessionA = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, sessionA.Response.StatusCode);
        Assert.NotNull(sessionA.CookieNameValue);

        var sessionB = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, sessionB.Response.StatusCode);
        Assert.NotNull(sessionB.CookieNameValue);
        var activeCookie = sessionB.CookieNameValue;

        timeProvider.Advance(TimeSpan.FromMinutes(12));
        var renewal1 = await SendAsync(server, "http://example.com/me", activeCookie);
        Assert.Equal("hao", FindClaimValue(renewal1, ClaimTypes.Name));
        Assert.NotNull(renewal1.CookieNameValue);
        activeCookie = renewal1.CookieNameValue;

        var passwordChange = await SendAsync(server, "http://example.com/changePassword", sessionA.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, passwordChange.Response.StatusCode);

        timeProvider.Advance(TimeSpan.FromMinutes(12));
        var renewal2 = await SendAsync(server, "http://example.com/me", activeCookie);
        Assert.Equal("hao", FindClaimValue(renewal2, ClaimTypes.Name));
        Assert.NotNull(renewal2.CookieNameValue);
        activeCookie = renewal2.CookieNameValue;

        timeProvider.Advance(TimeSpan.FromMinutes(6));
        var atBoundary = await SendAsync(server, "http://example.com/me", activeCookie);
        Assert.Equal("hao", FindClaimValue(atBoundary, ClaimTypes.Name));
        if (atBoundary.CookieNameValue is not null)
        {
            activeCookie = atBoundary.CookieNameValue;
        }

        timeProvider.Advance(TimeSpan.FromSeconds(1));
        var afterInterval = await SendAsync(server, "http://example.com/me", activeCookie);
        Assert.Null(FindClaimValue(afterInterval, ClaimTypes.Name));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SlidingRenewalBetweenValidationIntervalAndDoubleValidationIntervalStillRevalidatesSecurityStamp(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services =>
        {
            services.AddSingleton<TimeProvider>(timeProvider);
            services.ConfigureApplicationCookie(options =>
            {
                options.ExpireTimeSpan = TimeSpan.FromMinutes(45);
                options.SlidingExpiration = true;
            });
            services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.ValidationInterval = TimeSpan.FromMinutes(30);
            });
        }, testCore: testCore);

        var create = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, create.Response.StatusCode);

        var login = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, login.Response.StatusCode);
        Assert.NotNull(login.CookieNameValue);

        var rotate = await SendAsync(server, "http://example.com/signoutEverywhere");
        Assert.Equal(HttpStatusCode.OK, rotate.Response.StatusCode);

        timeProvider.Advance(TimeSpan.FromMinutes(25));
        var renewal = await SendAsync(server, "http://example.com/me", login.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(renewal, ClaimTypes.Name));
        Assert.NotNull(renewal.CookieNameValue);

        timeProvider.Advance(TimeSpan.FromMinutes(6));
        var afterInterval = await SendAsync(server, "http://example.com/me", renewal.CookieNameValue);
        Assert.Null(FindClaimValue(afterInterval, ClaimTypes.Name));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SlidingRenewalClearsTrackingMetadataAfterSuccessfulSecurityStampValidation(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services =>
        {
            services.AddSingleton<TimeProvider>(timeProvider);
            services.ConfigureApplicationCookie(options =>
            {
                options.ExpireTimeSpan = TimeSpan.FromMinutes(20);
                options.SlidingExpiration = true;
            });
            services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.ValidationInterval = TimeSpan.FromMinutes(30);
            });
        }, testCore: testCore);

        var create = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, create.Response.StatusCode);

        var login = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, login.Response.StatusCode);
        var initialTicket = UnprotectCookieTicket(server, IdentityConstants.ApplicationScheme, login.CookieNameValue);
        Assert.Equal(2, initialTicket.Properties.Items.Count);

        timeProvider.Advance(TimeSpan.FromMinutes(12));
        var renewal1 = await SendAsync(server, "http://example.com/me", login.CookieNameValue);
        Assert.NotNull(renewal1.CookieNameValue);
        var renewedTicket1 = UnprotectCookieTicket(server, IdentityConstants.ApplicationScheme, renewal1.CookieNameValue);
        Assert.Equal(3, renewedTicket1.Properties.Items.Count);

        timeProvider.Advance(TimeSpan.FromMinutes(12));
        var renewal2 = await SendAsync(server, "http://example.com/me", renewal1.CookieNameValue);
        Assert.NotNull(renewal2.CookieNameValue);
        var renewedTicket2 = UnprotectCookieTicket(server, IdentityConstants.ApplicationScheme, renewal2.CookieNameValue);
        Assert.Equal(3, renewedTicket2.Properties.Items.Count);

        timeProvider.Advance(TimeSpan.FromMinutes(12));
        var validated = await SendAsync(server, "http://example.com/me", renewal2.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(validated, ClaimTypes.Name));
        Assert.NotNull(validated.CookieNameValue);
        var postValidationTicket = UnprotectCookieTicket(server, IdentityConstants.ApplicationScheme, validated.CookieNameValue);
        Assert.Equal(2, postValidationTicket.Properties.Items.Count);

        var rotate = await SendAsync(server, "http://example.com/signoutEverywhere");
        Assert.Equal(HttpStatusCode.OK, rotate.Response.StatusCode);

        timeProvider.Advance(TimeSpan.FromMinutes(12));
        var nextCycleRenewal = await SendAsync(server, "http://example.com/me", validated.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(nextCycleRenewal, ClaimTypes.Name));
        Assert.NotNull(nextCycleRenewal.CookieNameValue);

        timeProvider.Advance(TimeSpan.FromMinutes(19));
        var nextCycleAfterInterval = await SendAsync(server, "http://example.com/me", nextCycleRenewal.CookieNameValue);
        Assert.Null(FindClaimValue(nextCycleAfterInterval, ClaimTypes.Name));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task TwoFactorRememberClientSlidingRenewalStillRevalidatesSecurityStamp(bool testCore, bool validateDuringSlidingRenewal)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services =>
        {
            services.AddSingleton<TimeProvider>(timeProvider);
            services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorRememberMeScheme, options =>
            {
                options.ExpireTimeSpan = TimeSpan.FromMinutes(20);
                options.SlidingExpiration = true;
            });
            services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.ValidationInterval = TimeSpan.FromMinutes(30);
            });
        }, testCore: testCore);

        var create = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, create.Response.StatusCode);

        var remember = await SendAsync(server, "http://example.com/twofactorRememeber");
        Assert.Equal(HttpStatusCode.OK, remember.Response.StatusCode);
        Assert.NotNull(remember.CookieNameValue);

        var rotate = await SendAsync(server, "http://example.com/signoutEverywhere");
        Assert.Equal(HttpStatusCode.OK, rotate.Response.StatusCode);

        timeProvider.Advance(TimeSpan.FromMinutes(12));
        var check1 = await SendAsync(server, "http://example.com/isTwoFactorRememebered", remember.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, check1.Response.StatusCode);
        Assert.NotNull(check1.CookieNameValue);

        timeProvider.Advance(TimeSpan.FromMinutes(12));
        var check2 = await SendAsync(server, "http://example.com/isTwoFactorRememebered", check1.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, check2.Response.StatusCode);
        Assert.NotNull(check2.CookieNameValue);

        timeProvider.Advance(TimeSpan.FromMinutes(validateDuringSlidingRenewal ? 11 : 7));
        var checkAfterInterval = await SendAsync(server, "http://example.com/isTwoFactorRememebered", check2.CookieNameValue);
        Assert.Equal(HttpStatusCode.InternalServerError, checkAfterInterval.Response.StatusCode);

        var setCookies = checkAfterInterval.Response.Headers.GetValues("Set-Cookie").ToArray();
        Assert.Contains(setCookies, header => header.StartsWith(IdentityConstants.TwoFactorRememberMeScheme + "=; expires=", StringComparison.Ordinal));
        Assert.DoesNotContain(setCookies, header =>
            header.StartsWith(IdentityConstants.TwoFactorRememberMeScheme + "=", StringComparison.Ordinal)
            && !header.StartsWith(IdentityConstants.TwoFactorRememberMeScheme + "=;", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoFactorRememberClientSlidingRenewalClearsTrackingMetadataAfterValidation(bool testCore)
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(start);
        var server = await CreateServer(services =>
        {
            services.AddSingleton<TimeProvider>(timeProvider);
            services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorRememberMeScheme, options =>
            {
                options.ExpireTimeSpan = TimeSpan.FromMinutes(20);
                options.SlidingExpiration = true;
            });
            services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.ValidationInterval = TimeSpan.FromMinutes(30);
            });
        }, testCore: testCore);

        var create = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, create.Response.StatusCode);

        var remember = await SendAsync(server, "http://example.com/twofactorRememeber");
        Assert.Equal(HttpStatusCode.OK, remember.Response.StatusCode);
        var initialTicket = UnprotectCookieTicket(server, IdentityConstants.TwoFactorRememberMeScheme, remember.CookieNameValue);
        Assert.Equal(3, initialTicket.Properties.Items.Count);
        Assert.Equal(start.AddMinutes(20), initialTicket.Properties.ExpiresUtc);

        timeProvider.Advance(TimeSpan.FromMinutes(12));
        var check1 = await SendAsync(server, "http://example.com/isTwoFactorRememebered", remember.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, check1.Response.StatusCode);
        var renewedTicket1 = UnprotectCookieTicket(server, IdentityConstants.TwoFactorRememberMeScheme, check1.CookieNameValue);
        Assert.Equal(4, renewedTicket1.Properties.Items.Count);
        Assert.Equal(start.AddMinutes(32), renewedTicket1.Properties.ExpiresUtc);

        timeProvider.Advance(TimeSpan.FromMinutes(12));
        var check2 = await SendAsync(server, "http://example.com/isTwoFactorRememebered", check1.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, check2.Response.StatusCode);
        var renewedTicket2 = UnprotectCookieTicket(server, IdentityConstants.TwoFactorRememberMeScheme, check2.CookieNameValue);
        Assert.Equal(4, renewedTicket2.Properties.Items.Count);
        Assert.Equal(start.AddMinutes(44), renewedTicket2.Properties.ExpiresUtc);

        timeProvider.Advance(TimeSpan.FromMinutes(7));
        var validatedBeforeHalfLife = await SendAsync(server, "http://example.com/isTwoFactorRememebered", check2.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, validatedBeforeHalfLife.Response.StatusCode);
        Assert.Null(validatedBeforeHalfLife.SetCookie);

        timeProvider.Advance(TimeSpan.FromMinutes(4));
        var validatedWithSlidingRenewal = await SendAsync(server, "http://example.com/isTwoFactorRememebered", check2.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, validatedWithSlidingRenewal.Response.StatusCode);
        Assert.NotNull(validatedWithSlidingRenewal.CookieNameValue);
        var postValidationTicket = UnprotectCookieTicket(server, IdentityConstants.TwoFactorRememberMeScheme, validatedWithSlidingRenewal.CookieNameValue);
        Assert.Equal(3, postValidationTicket.Properties.Items.Count);
        Assert.False(postValidationTicket.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));
        Assert.Equal(start.AddMinutes(55), postValidationTicket.Properties.ExpiresUtc);
        Assert.Equal(initialTicket.Principal.Claims.Count(), postValidationTicket.Principal.Claims.Count());
        Assert.DoesNotContain(postValidationTicket.Principal.Claims, c => c.Type == ClaimTypes.Role);

        timeProvider.Advance(TimeSpan.FromMinutes(13));
        var expiredUnrenewedCookie = await SendAsync(server, "http://example.com/isTwoFactorRememebered", check2.CookieNameValue);
        Assert.Equal(HttpStatusCode.InternalServerError, expiredUnrenewedCookie.Response.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SlidingRenewalWithOneThirdExpirationToValidationRatioRevalidatesSecurityStamp(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services =>
        {
            services.AddSingleton<TimeProvider>(timeProvider);
            services.ConfigureApplicationCookie(options =>
            {
                options.ExpireTimeSpan = TimeSpan.FromMinutes(10);
                options.SlidingExpiration = true;
            });
            services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.ValidationInterval = TimeSpan.FromMinutes(30);
            });
        }, testCore: testCore);

        var create = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, create.Response.StatusCode);

        var login = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, login.Response.StatusCode);
        Assert.NotNull(login.CookieNameValue);
        var activeCookie = login.CookieNameValue;

        var rotate = await SendAsync(server, "http://example.com/signoutEverywhere");
        Assert.Equal(HttpStatusCode.OK, rotate.Response.StatusCode);

        for (var step = 1; step <= 5; step++)
        {
            timeProvider.Advance(TimeSpan.FromMinutes(6));
            var renewal = await SendAsync(server, "http://example.com/me", activeCookie);
            Assert.Equal("hao", FindClaimValue(renewal, ClaimTypes.Name));
            Assert.NotNull(renewal.CookieNameValue);
            activeCookie = renewal.CookieNameValue;

            var renewedTicket = UnprotectCookieTicket(server, IdentityConstants.ApplicationScheme, activeCookie);
            Assert.True(renewedTicket.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));
        }

        timeProvider.Advance(TimeSpan.FromSeconds(1));
        var afterInterval = await SendAsync(server, "http://example.com/me", activeCookie);
        Assert.Null(FindClaimValue(afterInterval, ClaimTypes.Name));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SlidingRenewalWithOneHalfExpirationToValidationRatioRevalidatesSecurityStamp(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services =>
        {
            services.AddSingleton<TimeProvider>(timeProvider);
            services.ConfigureApplicationCookie(options =>
            {
                options.ExpireTimeSpan = TimeSpan.FromMinutes(15);
                options.SlidingExpiration = true;
            });
            services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.ValidationInterval = TimeSpan.FromMinutes(30);
            });
        }, testCore: testCore);

        var create = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, create.Response.StatusCode);

        var login = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, login.Response.StatusCode);
        Assert.NotNull(login.CookieNameValue);
        var activeCookie = login.CookieNameValue;

        var rotate = await SendAsync(server, "http://example.com/signoutEverywhere");
        Assert.Equal(HttpStatusCode.OK, rotate.Response.StatusCode);

        for (var step = 1; step <= 3; step++)
        {
            timeProvider.Advance(TimeSpan.FromMinutes(8));
            var renewal = await SendAsync(server, "http://example.com/me", activeCookie);
            Assert.Equal("hao", FindClaimValue(renewal, ClaimTypes.Name));
            Assert.NotNull(renewal.CookieNameValue);
            activeCookie = renewal.CookieNameValue;

            var renewedTicket = UnprotectCookieTicket(server, IdentityConstants.ApplicationScheme, activeCookie);
            Assert.True(renewedTicket.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));
        }

        timeProvider.Advance(TimeSpan.FromMinutes(6));
        var atBoundary = await SendAsync(server, "http://example.com/me", activeCookie);
        Assert.Equal("hao", FindClaimValue(atBoundary, ClaimTypes.Name));
        Assert.Null(atBoundary.SetCookie);

        timeProvider.Advance(TimeSpan.FromSeconds(1));
        var afterInterval = await SendAsync(server, "http://example.com/me", activeCookie);
        Assert.Null(FindClaimValue(afterInterval, ClaimTypes.Name));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SlidingRenewalWithDoubleExpirationToValidationRatioNeverWritesTrackingMetadataAndRevalidates(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services =>
        {
            services.AddSingleton<TimeProvider>(timeProvider);
            services.ConfigureApplicationCookie(options =>
            {
                options.ExpireTimeSpan = TimeSpan.FromMinutes(60);
                options.SlidingExpiration = true;
            });
            services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.ValidationInterval = TimeSpan.FromMinutes(30);
            });
        }, testCore: testCore);

        var create = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, create.Response.StatusCode);

        var sessionStale = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, sessionStale.Response.StatusCode);
        Assert.NotNull(sessionStale.CookieNameValue);
        var initialStaleTicket = UnprotectCookieTicket(server, IdentityConstants.ApplicationScheme, sessionStale.CookieNameValue);
        Assert.Equal(2, initialStaleTicket.Properties.Items.Count);
        Assert.False(initialStaleTicket.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));

        var sessionValidLogin = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, sessionValidLogin.Response.StatusCode);
        var passwordChange = await SendAsync(server, "http://example.com/changePassword", sessionValidLogin.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, passwordChange.Response.StatusCode);
        Assert.NotNull(passwordChange.CookieNameValue);
        var initialValidTicket = UnprotectCookieTicket(server, IdentityConstants.ApplicationScheme, passwordChange.CookieNameValue);
        Assert.Equal(2, initialValidTicket.Properties.Items.Count);
        Assert.False(initialValidTicket.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));

        timeProvider.Advance(TimeSpan.FromMinutes(20));
        var beforeHalfLifeValid = await SendAsync(server, "http://example.com/me", passwordChange.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(beforeHalfLifeValid, ClaimTypes.Name));
        Assert.Null(beforeHalfLifeValid.SetCookie);
        var beforeHalfLifeStale = await SendAsync(server, "http://example.com/me", sessionStale.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(beforeHalfLifeStale, ClaimTypes.Name));
        Assert.Null(beforeHalfLifeStale.SetCookie);

        timeProvider.Advance(TimeSpan.FromMinutes(10));
        var atHalfLifeValid = await SendAsync(server, "http://example.com/me", passwordChange.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(atHalfLifeValid, ClaimTypes.Name));
        Assert.Null(atHalfLifeValid.SetCookie);
        var atHalfLifeStale = await SendAsync(server, "http://example.com/me", sessionStale.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(atHalfLifeStale, ClaimTypes.Name));
        Assert.Null(atHalfLifeStale.SetCookie);

        timeProvider.Advance(TimeSpan.FromMinutes(1));
        var afterIntervalValid = await SendAsync(server, "http://example.com/me", passwordChange.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(afterIntervalValid, ClaimTypes.Name));
        Assert.NotNull(afterIntervalValid.CookieNameValue);
        var renewedValidTicket = UnprotectCookieTicket(server, IdentityConstants.ApplicationScheme, afterIntervalValid.CookieNameValue);
        Assert.Equal(2, renewedValidTicket.Properties.Items.Count);
        Assert.False(renewedValidTicket.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));

        var afterIntervalStale = await SendAsync(server, "http://example.com/me", sessionStale.CookieNameValue);
        Assert.Null(FindClaimValue(afterIntervalStale, ClaimTypes.Name));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CustomOnCheckSlidingExpirationPreservesSecurityStampValidationWindow(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var customInvocations = 0;
        var server = await CreateServer(services =>
        {
            services.AddSingleton<TimeProvider>(timeProvider);
            services.ConfigureApplicationCookie(options =>
            {
                options.ExpireTimeSpan = TimeSpan.FromMinutes(60);
                options.SlidingExpiration = true;
                options.Events.OnCheckSlidingExpiration = context =>
                {
                    customInvocations++;
                    context.ShouldRenew = context.ElapsedTime > context.Options.ExpireTimeSpan / 4;
                    return Task.CompletedTask;
                };
            });
            services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.ValidationInterval = TimeSpan.FromMinutes(30);
            });
        }, testCore: testCore);

        var create = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, create.Response.StatusCode);

        var staleLogin = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, staleLogin.Response.StatusCode);
        Assert.NotNull(staleLogin.CookieNameValue);

        var validLogin = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, validLogin.Response.StatusCode);
        var passwordChange = await SendAsync(server, "http://example.com/changePassword", validLogin.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, passwordChange.Response.StatusCode);
        Assert.NotNull(passwordChange.CookieNameValue);
        customInvocations = 0;

        timeProvider.Advance(TimeSpan.FromMinutes(10));
        var beforeQuarter = await SendAsync(server, "http://example.com/me", staleLogin.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(beforeQuarter, ClaimTypes.Name));
        Assert.Null(beforeQuarter.SetCookie);
        Assert.Equal(1, customInvocations);

        timeProvider.Advance(TimeSpan.FromMinutes(6));
        var earlyStaleRenewal = await SendAsync(server, "http://example.com/me", staleLogin.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(earlyStaleRenewal, ClaimTypes.Name));
        Assert.NotNull(earlyStaleRenewal.CookieNameValue);
        var earlyStaleTicket = UnprotectCookieTicket(server, IdentityConstants.ApplicationScheme, earlyStaleRenewal.CookieNameValue);
        Assert.True(earlyStaleTicket.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));

        var earlyValidRenewal = await SendAsync(server, "http://example.com/me", passwordChange.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(earlyValidRenewal, ClaimTypes.Name));
        Assert.NotNull(earlyValidRenewal.CookieNameValue);
        var earlyValidTicket = UnprotectCookieTicket(server, IdentityConstants.ApplicationScheme, earlyValidRenewal.CookieNameValue);
        Assert.True(earlyValidTicket.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));
        Assert.Equal(3, customInvocations);

        timeProvider.Advance(TimeSpan.FromMinutes(14));
        var atBoundary = await SendAsync(server, "http://example.com/me", earlyStaleRenewal.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(atBoundary, ClaimTypes.Name));
        Assert.Null(atBoundary.SetCookie);
        Assert.Equal(4, customInvocations);

        timeProvider.Advance(TimeSpan.FromMinutes(1));
        var afterIntervalStale = await SendAsync(server, "http://example.com/me", earlyStaleRenewal.CookieNameValue);
        Assert.Null(FindClaimValue(afterIntervalStale, ClaimTypes.Name));

        var afterIntervalValid = await SendAsync(server, "http://example.com/me", earlyValidRenewal.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(afterIntervalValid, ClaimTypes.Name));
        Assert.NotNull(afterIntervalValid.CookieNameValue);
        var postValidationValidTicket = UnprotectCookieTicket(server, IdentityConstants.ApplicationScheme, afterIntervalValid.CookieNameValue);
        Assert.False(postValidationValidTicket.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));
        Assert.Equal(2, postValidationValidTicket.Properties.Items.Count);
        Assert.Equal(6, customInvocations);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CustomOnCheckSlidingExpirationVetoPreventsRenewalAndExpiresCookie(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var customInvocations = 0;
        var server = await CreateServer(services =>
        {
            services.AddSingleton<TimeProvider>(timeProvider);
            services.ConfigureApplicationCookie(options =>
            {
                options.ExpireTimeSpan = TimeSpan.FromMinutes(20);
                options.SlidingExpiration = true;
                options.Events.OnCheckSlidingExpiration = context =>
                {
                    customInvocations++;
                    context.ShouldRenew = false;
                    return Task.CompletedTask;
                };
            });
            services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.ValidationInterval = TimeSpan.FromMinutes(30);
            });
        }, testCore: testCore);

        var create = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, create.Response.StatusCode);

        var login = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, login.Response.StatusCode);
        Assert.NotNull(login.CookieNameValue);
        var initialTicket = UnprotectCookieTicket(server, IdentityConstants.ApplicationScheme, login.CookieNameValue);
        Assert.Equal(2, initialTicket.Properties.Items.Count);
        Assert.False(initialTicket.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));

        timeProvider.Advance(TimeSpan.FromMinutes(12));
        var vetoedPastHalfLife = await SendAsync(server, "http://example.com/me/" + IdentityConstants.ApplicationScheme, login.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(vetoedPastHalfLife, ClaimTypes.Name));
        Assert.Null(vetoedPastHalfLife.SetCookie);
        Assert.DoesNotContain(vetoedPastHalfLife.ResponseElement.Elements("extra"), elt => elt.Attribute("type").Value == SecurityStampValidator.LastValidatedKey);
        Assert.Equal(1, customInvocations);

        timeProvider.Advance(TimeSpan.FromMinutes(8));
        var atExactExpiration = await SendAsync(server, "http://example.com/me", login.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(atExactExpiration, ClaimTypes.Name));
        Assert.Null(atExactExpiration.SetCookie);
        Assert.Equal(2, customInvocations);

        timeProvider.Advance(TimeSpan.FromSeconds(1));
        var afterExpiration = await SendAsync(server, "http://example.com/me", login.CookieNameValue);
        Assert.Null(FindClaimValue(afterExpiration, ClaimTypes.Name));
        Assert.Null(afterExpiration.SetCookie);
        Assert.Equal(2, customInvocations);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DefaultExpirationNeverWritesTrackingMetadataToCookie(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services =>
        {
            services.AddSingleton<TimeProvider>(timeProvider);
        }, testCore: testCore);

        var create = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, create.Response.StatusCode);

        var login = await SendAsync(server, "http://example.com/pwdLogin/true");
        Assert.Equal(HttpStatusCode.OK, login.Response.StatusCode);
        var initialTicket = UnprotectCookieTicket(server, IdentityConstants.ApplicationScheme, login.CookieNameValue);
        Assert.Equal(3, initialTicket.Properties.Items.Count);
        Assert.False(initialTicket.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));

        var remember = await SendAsync(server, "http://example.com/twofactorRememeber");
        Assert.Equal(HttpStatusCode.OK, remember.Response.StatusCode);
        var initialRememberTicket = UnprotectCookieTicket(server, IdentityConstants.TwoFactorRememberMeScheme, remember.CookieNameValue);
        Assert.Equal(3, initialRememberTicket.Properties.Items.Count);
        Assert.False(initialRememberTicket.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));

        timeProvider.Advance(TimeSpan.FromMinutes(31));
        var afterValidation = await SendAsync(server, "http://example.com/me", login.CookieNameValue);
        Assert.NotNull(afterValidation.CookieNameValue);
        var afterValidationTicket = UnprotectCookieTicket(server, IdentityConstants.ApplicationScheme, afterValidation.CookieNameValue);
        Assert.Equal(3, afterValidationTicket.Properties.Items.Count);
        Assert.False(afterValidationTicket.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));

        var rememberAfterValidation = await SendAsync(server, "http://example.com/isTwoFactorRememebered", remember.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, rememberAfterValidation.Response.StatusCode);
        Assert.Null(rememberAfterValidation.SetCookie);

        timeProvider.Advance(TimeSpan.FromDays(8));
        var afterHalfLife = await SendAsync(server, "http://example.com/me", afterValidation.CookieNameValue);
        Assert.NotNull(afterHalfLife.CookieNameValue);
        var afterHalfLifeTicket = UnprotectCookieTicket(server, IdentityConstants.ApplicationScheme, afterHalfLife.CookieNameValue);
        Assert.Equal(3, afterHalfLifeTicket.Properties.Items.Count);
        Assert.False(afterHalfLifeTicket.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));

        var rememberAfterHalfLife = await SendAsync(server, "http://example.com/isTwoFactorRememebered", remember.CookieNameValue);
        Assert.Equal(HttpStatusCode.OK, rememberAfterHalfLife.Response.StatusCode);
        Assert.NotNull(rememberAfterHalfLife.CookieNameValue);
        var rememberAfterHalfLifeTicket = UnprotectCookieTicket(server, IdentityConstants.TwoFactorRememberMeScheme, rememberAfterHalfLife.CookieNameValue);
        Assert.Equal(3, rememberAfterHalfLifeTicket.Properties.Items.Count);
        Assert.False(rememberAfterHalfLifeTicket.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SlidingRenewalDoesNotPersistRequestOnlyClaimsAddedInOnValidatePrincipal(bool testCore)
    {
        var timeProvider = new FakeTimeProvider();
        var server = await CreateServer(services =>
        {
            services.AddSingleton<TimeProvider>(timeProvider);
            services.ConfigureApplicationCookie(options =>
            {
                options.ExpireTimeSpan = TimeSpan.FromMinutes(20);
                options.SlidingExpiration = true;
                options.Events.OnValidatePrincipal = async context =>
                {
                    await SecurityStampValidator.ValidatePrincipalAsync(context);
                    if (context.Principal?.Identity is ClaimsIdentity identity)
                    {
                        identity.AddClaim(new Claim("request-only", "ephemeral"));
                    }
                };
            });
            services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.ValidationInterval = TimeSpan.FromMinutes(30);
            });
        }, testCore: testCore);

        var create = await SendAsync(server, "http://example.com/createMe");
        Assert.Equal(HttpStatusCode.OK, create.Response.StatusCode);

        var login = await SendAsync(server, "http://example.com/pwdLogin/false");
        Assert.Equal(HttpStatusCode.OK, login.Response.StatusCode);
        Assert.NotNull(login.CookieNameValue);

        timeProvider.Advance(TimeSpan.FromMinutes(12));
        var renewal1 = await SendAsync(server, "http://example.com/me", login.CookieNameValue);
        Assert.Equal("hao", FindClaimValue(renewal1, ClaimTypes.Name));
        Assert.Equal("ephemeral", FindClaimValue(renewal1, "request-only"));
        Assert.NotNull(renewal1.CookieNameValue);

        var renewedTicket = UnprotectCookieTicket(server, IdentityConstants.ApplicationScheme, renewal1.CookieNameValue);
        Assert.True(renewedTicket.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));
        Assert.DoesNotContain(renewedTicket.Principal.Claims, c => c.Type == "request-only");
    }

    private static AuthenticationTicket UnprotectCookieTicket(TestServer server, string scheme, string cookieNameValue)
    {
        var options = server.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(scheme);
        var separatorIndex = cookieNameValue.IndexOf('=');
        var rawValue = Uri.UnescapeDataString(cookieNameValue[(separatorIndex + 1)..]);
        var ticket = options.TicketDataFormat.Unprotect(rawValue);
        Assert.NotNull(ticket);

        return ticket;
    }

    private sealed class TestPasskeyHandler : IPasskeyHandler<PocoUser>
    {
        public Task<PasskeyRequestOptionsResult> MakeRequestOptionsAsync(PocoUser user, HttpContext httpContext)
            => Task.FromResult(new PasskeyRequestOptionsResult
            {
                RequestOptionsJson = "{}",
                AssertionState = "test-assertion-state",
            });

        public Task<PasskeyCreationOptionsResult> MakeCreationOptionsAsync(PasskeyUserEntity userEntity, HttpContext httpContext)
            => throw new NotSupportedException();

        public Task<PasskeyAttestationResult> PerformAttestationAsync(PasskeyAttestationContext context)
            => throw new NotSupportedException();

        public Task<PasskeyAssertionResult<PocoUser>> PerformAssertionAsync(PasskeyAssertionContext context)
            => throw new NotSupportedException();
    }

    private static string FindClaimValue(Transaction transaction, string claimType)
    {
        var claim = transaction.ResponseElement.Elements("claim").SingleOrDefault(elt => elt.Attribute("type").Value == claimType);
        if (claim == null)
        {
            return null;
        }
        return claim.Attribute("value").Value;
    }

    private async Task<TestServer> CreateServer(Action<IServiceCollection> configureServices = null, Func<HttpContext, Task> testpath = null, Uri baseAddress = null, bool testCore = false)
    {
        var host = new HostBuilder()
            .ConfigureWebHost(builder =>
                builder.Configure(app =>
                {
                    app.UseAuthentication();
                    app.Use(async (context, next) =>
                    {
                        var req = context.Request;
                        var res = context.Response;
                        var userManager = context.RequestServices.GetRequiredService<UserManager<PocoUser>>();
                        var roleManager = context.RequestServices.GetRequiredService<RoleManager<PocoRole>>();
                        var signInManager = context.RequestServices.GetRequiredService<SignInManager<PocoUser>>();
                        PathString remainder;
                        if (req.Path == new PathString("/normal"))
                        {
                            res.StatusCode = 200;
                        }
                        else if (req.Path == new PathString("/createMe"))
                        {
                            var user = new PocoUser("hao");
                            var result = await userManager.CreateAsync(user, TestPassword);
                            if (result.Succeeded)
                            {
                                result = await roleManager.CreateAsync(new PocoRole("role"));
                            }
                            if (result.Succeeded)
                            {
                                result = await userManager.AddToRoleAsync(user, "role");
                            }
                            res.StatusCode = result.Succeeded ? 200 : 500;
                        }
                        else if (req.Path == new PathString("/createSimple"))
                        {
                            var result = await userManager.CreateAsync(new PocoUser("simple"), "aaaaaa");
                            res.StatusCode = result.Succeeded ? 200 : 500;
                        }
                        else if (req.Path == new PathString("/signoutEverywhere"))
                        {
                            var user = await userManager.FindByNameAsync("hao");
                            var result = await userManager.UpdateSecurityStampAsync(user);
                            res.StatusCode = result.Succeeded ? 200 : 500;
                        }
                        else if (req.Path == new PathString("/changePassword"))
                        {
                            var user = await userManager.FindByNameAsync("hao");
                            var result = await userManager.ChangePasswordAsync(user, TestPassword, NewPassword);
                            if (result.Succeeded)
                            {
                                await signInManager.RefreshSignInAsync(user);
                            }
                            res.StatusCode = result.Succeeded ? 200 : 500;
                        }
                        else if (req.Path == new PathString("/addPasskey"))
                        {
                            var user = await userManager.GetUserAsync(context.User);
                            if (user is null)
                            {
                                res.StatusCode = 401;
                                return;
                            }

                            var passkey = new UserPasskeyInfo(
                                Guid.NewGuid().ToByteArray(),
                                [],
                                DateTimeOffset.UnixEpoch,
                                0,
                                [],
                                false,
                                false,
                                false,
                                [],
                                []);
                            var result = await userManager.AddOrUpdatePasskeyAsync(user, passkey);
                            res.StatusCode = result.Succeeded ? 200 : 500;
                        }
                        else if (req.Path == new PathString("/passkeyCount"))
                        {
                            var user = await userManager.FindByNameAsync("hao");
                            var passkeys = await userManager.GetPasskeysAsync(user);
                            await res.WriteAsync(passkeys.Count.ToString(CultureInfo.InvariantCulture));
                        }
                        else if (req.Path.StartsWithSegments(new PathString("/pwdLogin"), out remainder))
                        {
                            var isPersistent = bool.Parse(remainder.Value.AsSpan(1));
                            var result = await signInManager.PasswordSignInAsync("hao", TestPassword, isPersistent, false);
                            res.StatusCode = result.Succeeded ? 200 : 500;
                        }
                        else if (req.Path == new PathString("/twofactorRememeber"))
                        {
                            var user = await userManager.FindByNameAsync("hao");
                            await signInManager.RememberTwoFactorClientAsync(user);
                            res.StatusCode = 200;
                        }
                        else if (req.Path == new PathString("/isTwoFactorRememebered"))
                        {
                            var user = await userManager.FindByNameAsync("hao");
                            var result = await signInManager.IsTwoFactorClientRememberedAsync(user);
                            res.StatusCode = result ? 200 : 500;
                        }
                        else if (req.Path == new PathString("/hasTwoFactorUserId"))
                        {
                            var result = await context.AuthenticateAsync(IdentityConstants.TwoFactorUserIdScheme);
                            res.StatusCode = result.Succeeded ? 200 : 500;
                        }
                        else if (req.Path == new PathString("/makePasskeyRequestOptions"))
                        {
                            var user = await userManager.FindByNameAsync("hao");
                            await signInManager.MakePasskeyRequestOptionsAsync(user);
                            res.StatusCode = 200;
                        }
                        else if (req.Path == new PathString("/me"))
                        {
                            await DescribeAsync(res, AuthenticateResult.Success(new AuthenticationTicket(context.User, null, "Application")));
                        }
                        else if (req.Path.StartsWithSegments(new PathString("/me"), out remainder))
                        {
                            var auth = await context.AuthenticateAsync(remainder.Value.Substring(1));
                            await DescribeAsync(res, auth);
                        }
                        else if (req.Path == new PathString("/testpath") && testpath != null)
                        {
                            await testpath(context);
                        }
                        else
                        {
                            await next(context);
                        }
                    });
                })
                .ConfigureServices(services =>
                {
                    if (testCore)
                    {
                        services.AddIdentityCore<PocoUser>()
                            .AddRoles<PocoRole>()
                            .AddSignInManager()
                            .AddDefaultTokenProviders();
                        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
                    }
                    else
                    {
                        services.AddIdentity<PocoUser, PocoRole>().AddDefaultTokenProviders();
                    }
                    var store = new InMemoryStore<PocoUser, PocoRole>();
                    services.AddSingleton<IUserStore<PocoUser>>(store);
                    services.AddSingleton<IRoleStore<PocoRole>>(store);
                    configureServices?.Invoke(services);
                    AddTestLogging(services);
                })
                .UseTestServer())
            .Build();
        await host.StartAsync();
        var server = host.GetTestServer();
        server.BaseAddress = baseAddress;
        return server;
    }

    private static async Task DescribeAsync(HttpResponse res, AuthenticateResult result)
    {
        res.StatusCode = 200;
        res.ContentType = "text/xml";
        var xml = new XElement("xml");
        if (result != null && result.Principal != null)
        {
            xml.Add(result.Principal.Claims.Select(claim => new XElement("claim", new XAttribute("type", claim.Type), new XAttribute("value", claim.Value))));
        }
        if (result != null && result.Properties != null)
        {
            xml.Add(result.Properties.Items.Select(extra => new XElement("extra", new XAttribute("type", extra.Key), new XAttribute("value", extra.Value))));
        }
        using (var memory = new MemoryStream())
        {
            using (var writer = XmlWriter.Create(memory, new XmlWriterSettings { Encoding = Encoding.UTF8 }))
            {
                xml.WriteTo(writer);
            }
            await res.Body.WriteAsync(memory.ToArray(), 0, memory.ToArray().Length);
        }
    }

    private static async Task<Transaction> SendAsync(TestServer server, string uri, string cookieHeader = null, bool ajaxRequest = false)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (!string.IsNullOrEmpty(cookieHeader))
        {
            request.Headers.Add("Cookie", cookieHeader);
        }
        if (ajaxRequest)
        {
            request.Headers.Add(HeaderNames.XRequestedWith, "XMLHttpRequest");
        }
        var transaction = new Transaction
        {
            Request = request,
            Response = await server.CreateClient().SendAsync(request),
        };
        if (transaction.Response.Headers.Contains("Set-Cookie"))
        {
            transaction.SetCookie = transaction.Response.Headers.GetValues("Set-Cookie").FirstOrDefault();
        }
        if (!string.IsNullOrEmpty(transaction.SetCookie))
        {
            transaction.CookieNameValue = transaction.SetCookie.Split(new[] { ';' }, 2).First();
        }
        transaction.ResponseText = await transaction.Response.Content.ReadAsStringAsync();

        if (transaction.Response.Content != null &&
            transaction.Response.Content.Headers.ContentType != null &&
            transaction.Response.Content.Headers.ContentType.MediaType == "text/xml")
        {
            transaction.ResponseElement = XElement.Parse(transaction.ResponseText);
        }
        return transaction;
    }

    private class Transaction
    {
        public HttpRequestMessage Request { get; set; }
        public HttpResponseMessage Response { get; set; }

        public string SetCookie { get; set; }
        public string CookieNameValue { get; set; }

        public string ResponseText { get; set; }
        public XElement ResponseElement { get; set; }
    }
}
