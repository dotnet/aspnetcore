// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Microsoft.AspNetCore.Identity.Test;

public class SecurityStampTest
{
    private class NoopHandler : IAuthenticationHandler
    {
        public Task<AuthenticateResult> AuthenticateAsync()
        {
            throw new NotImplementedException();
        }

        public Task ChallengeAsync(AuthenticationProperties properties)
        {
            throw new NotImplementedException();
        }

        public Task ForbidAsync(AuthenticationProperties properties)
        {
            throw new NotImplementedException();
        }

        public Task<bool> HandleRequestAsync()
        {
            throw new NotImplementedException();
        }

        public Task InitializeAsync(AuthenticationScheme scheme, HttpContext context)
        {
            throw new NotImplementedException();
        }

        public Task SignInAsync(ClaimsPrincipal user, AuthenticationProperties properties)
        {
            throw new NotImplementedException();
        }

        public Task SignOutAsync(AuthenticationProperties properties)
        {
            throw new NotImplementedException();
        }
    }

    [Fact]
    public async Task OnValidatePrincipalThrowsWithEmptyServiceCollection()
    {
        var httpContext = new Mock<HttpContext>();
        httpContext.Setup(c => c.RequestServices).Returns(new ServiceCollection().BuildServiceProvider());
        var id = new ClaimsPrincipal(new ClaimsIdentity(IdentityConstants.ApplicationScheme));
        var ticket = new AuthenticationTicket(id, new AuthenticationProperties { IssuedUtc = DateTimeOffset.UtcNow }, IdentityConstants.ApplicationScheme);
        var context = new CookieValidatePrincipalContext(httpContext.Object, new AuthenticationSchemeBuilder(IdentityConstants.ApplicationScheme) { HandlerType = typeof(NoopHandler) }.Build(), new CookieAuthenticationOptions(), ticket);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => SecurityStampValidator.ValidatePrincipalAsync(context));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnValidatePrincipalTestSuccess(bool isPersistent)
    {
        var user = new PocoUser("test");
        var httpContext = new Mock<HttpContext>();

        await RunApplicationCookieTest(user, httpContext, /*shouldStampValidate*/true, async () =>
        {
            var id = new ClaimsIdentity(IdentityConstants.ApplicationScheme);
            id.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id));
            var principal = new ClaimsPrincipal(id);
            var properties = new AuthenticationProperties { IssuedUtc = DateTimeOffset.UtcNow.AddSeconds(-1), IsPersistent = isPersistent };
            var ticket = new AuthenticationTicket(principal,
                properties,
                IdentityConstants.ApplicationScheme);

            var context = new CookieValidatePrincipalContext(httpContext.Object, new AuthenticationSchemeBuilder(IdentityConstants.ApplicationScheme) { HandlerType = typeof(NoopHandler) }.Build(), new CookieAuthenticationOptions(), ticket);
            Assert.NotNull(context.Properties);
            Assert.NotNull(context.Options);
            Assert.NotNull(context.Principal);
            await SecurityStampValidator.ValidatePrincipalAsync(context);
            Assert.NotNull(context.Principal);
        });
    }

    private async Task RunApplicationCookieTest(PocoUser user, Mock<HttpContext> httpContext, bool shouldStampValidate, Func<Task> testCode)
    {
        var userManager = MockHelpers.MockUserManager<PocoUser>();
        var claimsManager = new Mock<IUserClaimsPrincipalFactory<PocoUser>>();
        var identityOptions = new Mock<IOptions<IdentityOptions>>();
        identityOptions.Setup(a => a.Value).Returns(new IdentityOptions());
        var options = new Mock<IOptions<SecurityStampValidatorOptions>>();
        options.Setup(a => a.Value).Returns(new SecurityStampValidatorOptions { ValidationInterval = TimeSpan.Zero });
        var contextAccessor = new Mock<IHttpContextAccessor>();
        contextAccessor.Setup(a => a.HttpContext).Returns(httpContext.Object);
        var signInManager = new Mock<SignInManager<PocoUser>>(userManager.Object,
            contextAccessor.Object, claimsManager.Object, identityOptions.Object, null, new Mock<IAuthenticationSchemeProvider>().Object, new DefaultUserConfirmation<PocoUser>());
        signInManager.Setup(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(shouldStampValidate ? user : default).Verifiable();

        if (shouldStampValidate)
        {
            var id = new ClaimsIdentity(IdentityConstants.ApplicationScheme);
            id.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id));
            var principal = new ClaimsPrincipal(id);
            signInManager.Setup(s => s.CreateUserPrincipalAsync(user)).ReturnsAsync(principal).Verifiable();
        }

        var authService = new Mock<IAuthenticationService>();
        authService.Setup(c => c.SignOutAsync(httpContext.Object, IdentityConstants.TwoFactorRememberMeScheme, /*properties*/null)).Returns(Task.CompletedTask).Verifiable();
        var schemeProvider = new Mock<IAuthenticationSchemeProvider>();
        schemeProvider.Setup(s => s.GetSchemeAsync(IdentityConstants.TwoFactorRememberMeScheme))
            .ReturnsAsync(new AuthenticationSchemeBuilder(IdentityConstants.TwoFactorRememberMeScheme) { HandlerType = typeof(NoopHandler) }.Build());
        var services = new ServiceCollection();
        services.AddSingleton(options.Object);
        services.AddSingleton(signInManager.Object);
        services.AddSingleton<ISecurityStampValidator>(new SecurityStampValidator<PocoUser>(options.Object, signInManager.Object, new LoggerFactory()));
        services.AddSingleton(authService.Object);
        services.AddSingleton(schemeProvider.Object);
        httpContext.Setup(c => c.RequestServices).Returns(services.BuildServiceProvider());

        await testCode.Invoke();
        signInManager.VerifyAll();
    }

    [Fact]
    public async Task OnValidateIdentityRejectsWhenValidateSecurityStampFails()
    {
        var user = new PocoUser("test");
        var httpContext = new Mock<HttpContext>();

        await RunApplicationCookieTest(user, httpContext, /*shouldStampValidate*/false, async () =>
        {
            var id = new ClaimsIdentity(IdentityConstants.ApplicationScheme);
            id.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id));
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(id),
                new AuthenticationProperties { IssuedUtc = DateTimeOffset.UtcNow.AddSeconds(-1) },
                IdentityConstants.ApplicationScheme);

            var context = new CookieValidatePrincipalContext(httpContext.Object, new AuthenticationSchemeBuilder(IdentityConstants.ApplicationScheme) { HandlerType = typeof(NoopHandler) }.Build(), new CookieAuthenticationOptions(), ticket);
            Assert.NotNull(context.Properties);
            Assert.NotNull(context.Options);
            Assert.NotNull(context.Principal);
            await SecurityStampValidator.ValidatePrincipalAsync(context);
            Assert.Null(context.Principal);
        });
    }

    [Fact]
    public async Task OnValidateIdentityAcceptsWhenStoreDoesNotSupportSecurityStamp()
    {
        var user = new PocoUser("test");
        var httpContext = new Mock<HttpContext>();

        var userManager = MockHelpers.MockUserManager<PocoUser>();

        var claimsManager = new Mock<IUserClaimsPrincipalFactory<PocoUser>>();
        var identityOptions = new Mock<IOptions<IdentityOptions>>();
        identityOptions.Setup(a => a.Value).Returns(new IdentityOptions());
        var options = new Mock<IOptions<SecurityStampValidatorOptions>>();
        options.Setup(a => a.Value).Returns(new SecurityStampValidatorOptions { ValidationInterval = TimeSpan.Zero });
        var contextAccessor = new Mock<IHttpContextAccessor>();
        contextAccessor.Setup(a => a.HttpContext).Returns(httpContext.Object);
        var signInManager = new SignInManager<PocoUser>(userManager.Object,
            contextAccessor.Object, claimsManager.Object, identityOptions.Object, null, new Mock<IAuthenticationSchemeProvider>().Object, new DefaultUserConfirmation<PocoUser>());
        userManager.Setup(u => u.GetUserAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(user).Verifiable();
        claimsManager.Setup(c => c.CreateAsync(user)).ReturnsAsync(new ClaimsPrincipal()).Verifiable();

        var services = new ServiceCollection();
        services.AddSingleton(options.Object);
        services.AddSingleton(signInManager);
        services.AddSingleton<ISecurityStampValidator>(new SecurityStampValidator<PocoUser>(options.Object, signInManager, new LoggerFactory()));
        httpContext.Setup(c => c.RequestServices).Returns(services.BuildServiceProvider());

        var tid = new ClaimsIdentity(IdentityConstants.ApplicationScheme);
        tid.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id));
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(tid),
            new AuthenticationProperties { IssuedUtc = DateTimeOffset.UtcNow.AddSeconds(-1) },
            IdentityConstants.ApplicationScheme);

        var context = new CookieValidatePrincipalContext(httpContext.Object, new AuthenticationSchemeBuilder(IdentityConstants.ApplicationScheme) { HandlerType = typeof(NoopHandler) }.Build(), new CookieAuthenticationOptions(), ticket);
        Assert.NotNull(context.Properties);
        Assert.NotNull(context.Options);
        Assert.NotNull(context.Principal);
        await SecurityStampValidator.ValidatePrincipalAsync(context);
        Assert.NotNull(context.Principal);

        userManager.VerifyAll();
        claimsManager.VerifyAll();
    }

    [Fact]
    public async Task OnValidateIdentityRejectsWhenNoIssuedUtc()
    {
        var user = new PocoUser("test");
        var httpContext = new Mock<HttpContext>();
        var userManager = MockHelpers.MockUserManager<PocoUser>();
        var identityOptions = new Mock<IOptions<IdentityOptions>>();
        identityOptions.Setup(a => a.Value).Returns(new IdentityOptions());
        var claimsManager = new Mock<IUserClaimsPrincipalFactory<PocoUser>>();
        var options = new Mock<IOptions<SecurityStampValidatorOptions>>();
        options.Setup(a => a.Value).Returns(new SecurityStampValidatorOptions { ValidationInterval = TimeSpan.Zero });
        var contextAccessor = new Mock<IHttpContextAccessor>();
        contextAccessor.Setup(a => a.HttpContext).Returns(httpContext.Object);
        var signInManager = new Mock<SignInManager<PocoUser>>(userManager.Object,
            contextAccessor.Object, claimsManager.Object, identityOptions.Object, null, new Mock<IAuthenticationSchemeProvider>().Object, new DefaultUserConfirmation<PocoUser>());
        signInManager.Setup(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(default(PocoUser)).Verifiable();
        var authService = new Mock<IAuthenticationService>();
        authService.Setup(c => c.SignOutAsync(httpContext.Object, IdentityConstants.TwoFactorRememberMeScheme, /*properties*/null)).Returns(Task.CompletedTask).Verifiable();
        var schemeProvider = new Mock<IAuthenticationSchemeProvider>();
        schemeProvider.Setup(s => s.GetSchemeAsync(IdentityConstants.TwoFactorRememberMeScheme))
            .ReturnsAsync(new AuthenticationSchemeBuilder(IdentityConstants.TwoFactorRememberMeScheme) { HandlerType = typeof(NoopHandler) }.Build());
        var services = new ServiceCollection();
        services.AddSingleton(options.Object);
        services.AddSingleton(signInManager.Object);
        services.AddSingleton<ISecurityStampValidator>(new SecurityStampValidator<PocoUser>(options.Object, signInManager.Object, new LoggerFactory()));
        services.AddSingleton(authService.Object);
        services.AddSingleton(schemeProvider.Object);
        httpContext.Setup(c => c.RequestServices).Returns(services.BuildServiceProvider());
        var id = new ClaimsIdentity(IdentityConstants.ApplicationScheme);
        id.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id));

        var ticket = new AuthenticationTicket(new ClaimsPrincipal(id),
            new AuthenticationProperties(),
            IdentityConstants.ApplicationScheme);
        var context = new CookieValidatePrincipalContext(httpContext.Object, new AuthenticationSchemeBuilder(IdentityConstants.ApplicationScheme) { HandlerType = typeof(NoopHandler) }.Build(), new CookieAuthenticationOptions(), ticket);
        Assert.NotNull(context.Properties);
        Assert.NotNull(context.Options);
        Assert.NotNull(context.Principal);
        await SecurityStampValidator.ValidatePrincipalAsync(context);
        Assert.Null(context.Principal);
        signInManager.VerifyAll();
        authService.Verify(c => c.SignOutAsync(httpContext.Object, IdentityConstants.TwoFactorRememberMeScheme, /*properties*/null), Times.Once);
    }

    [Fact]
    public async Task OnValidateIdentityDoesNotSignOutTwoFactorRememberMeWhenSchemeNotRegistered()
    {
        var user = new PocoUser("test");
        var httpContext = new Mock<HttpContext>();
        var userManager = MockHelpers.MockUserManager<PocoUser>();
        var identityOptions = new Mock<IOptions<IdentityOptions>>();
        identityOptions.Setup(a => a.Value).Returns(new IdentityOptions());
        var claimsManager = new Mock<IUserClaimsPrincipalFactory<PocoUser>>();
        var options = new Mock<IOptions<SecurityStampValidatorOptions>>();
        options.Setup(a => a.Value).Returns(new SecurityStampValidatorOptions { ValidationInterval = TimeSpan.Zero });
        var contextAccessor = new Mock<IHttpContextAccessor>();
        contextAccessor.Setup(a => a.HttpContext).Returns(httpContext.Object);
        var signInManager = new Mock<SignInManager<PocoUser>>(userManager.Object,
            contextAccessor.Object, claimsManager.Object, identityOptions.Object, null, new Mock<IAuthenticationSchemeProvider>().Object, new DefaultUserConfirmation<PocoUser>());
        signInManager.Setup(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(default(PocoUser)).Verifiable();
        var authService = new Mock<IAuthenticationService>(MockBehavior.Strict);
        var schemeProvider = new Mock<IAuthenticationSchemeProvider>();
        schemeProvider.Setup(s => s.GetSchemeAsync(IdentityConstants.TwoFactorRememberMeScheme)).ReturnsAsync(default(AuthenticationScheme));
        var services = new ServiceCollection();
        services.AddSingleton(options.Object);
        services.AddSingleton(signInManager.Object);
        services.AddSingleton<ISecurityStampValidator>(new SecurityStampValidator<PocoUser>(options.Object, signInManager.Object, new LoggerFactory()));
        services.AddSingleton(authService.Object);
        services.AddSingleton(schemeProvider.Object);
        httpContext.Setup(c => c.RequestServices).Returns(services.BuildServiceProvider());
        var id = new ClaimsIdentity(IdentityConstants.ApplicationScheme);
        id.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id));

        var ticket = new AuthenticationTicket(new ClaimsPrincipal(id),
            new AuthenticationProperties(),
            IdentityConstants.ApplicationScheme);
        var context = new CookieValidatePrincipalContext(httpContext.Object, new AuthenticationSchemeBuilder(IdentityConstants.ApplicationScheme) { HandlerType = typeof(NoopHandler) }.Build(), new CookieAuthenticationOptions(), ticket);
        await SecurityStampValidator.ValidatePrincipalAsync(context);
        Assert.Null(context.Principal);
        signInManager.VerifyAll();
        authService.Verify(c => c.SignOutAsync(httpContext.Object, IdentityConstants.TwoFactorRememberMeScheme, /*properties*/null), Times.Never);
    }

    [Fact]
    public async Task OnValidateIdentityDoesNotRejectsWhenNotExpired()
    {
        var user = new PocoUser("test");
        var httpContext = new Mock<HttpContext>();
        var userManager = MockHelpers.MockUserManager<PocoUser>();
        var identityOptions = new Mock<IOptions<IdentityOptions>>();
        identityOptions.Setup(a => a.Value).Returns(new IdentityOptions());
        var claimsManager = new Mock<IUserClaimsPrincipalFactory<PocoUser>>();
        var options = new Mock<IOptions<SecurityStampValidatorOptions>>();
        options.Setup(a => a.Value).Returns(new SecurityStampValidatorOptions { ValidationInterval = TimeSpan.FromDays(1) });
        var contextAccessor = new Mock<IHttpContextAccessor>();
        contextAccessor.Setup(a => a.HttpContext).Returns(httpContext.Object);
        var signInManager = new Mock<SignInManager<PocoUser>>(userManager.Object,
            contextAccessor.Object, claimsManager.Object, identityOptions.Object, null, new Mock<IAuthenticationSchemeProvider>().Object, new DefaultUserConfirmation<PocoUser>());
        signInManager.Setup(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>())).Throws(new Exception("Shouldn't be called"));
        signInManager.Setup(s => s.SignInAsync(user, false, null)).Throws(new Exception("Shouldn't be called"));
        var services = new ServiceCollection();
        services.AddSingleton(options.Object);
        services.AddSingleton(signInManager.Object);
        services.AddSingleton<ISecurityStampValidator>(new SecurityStampValidator<PocoUser>(options.Object, signInManager.Object, new LoggerFactory()));
        httpContext.Setup(c => c.RequestServices).Returns(services.BuildServiceProvider());
        var id = new ClaimsIdentity(IdentityConstants.ApplicationScheme);
        id.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id));

        var ticket = new AuthenticationTicket(new ClaimsPrincipal(id),
            new AuthenticationProperties { IssuedUtc = DateTimeOffset.UtcNow },
            IdentityConstants.ApplicationScheme);
        var context = new CookieValidatePrincipalContext(httpContext.Object, new AuthenticationSchemeBuilder(IdentityConstants.ApplicationScheme) { HandlerType = typeof(NoopHandler) }.Build(), new CookieAuthenticationOptions(), ticket);
        Assert.NotNull(context.Properties);
        Assert.NotNull(context.Options);
        Assert.NotNull(context.Principal);
        await SecurityStampValidator.ValidatePrincipalAsync(context);
        Assert.NotNull(context.Principal);
    }

    [Fact]
    public async Task OnValidateIdentityDoesNotExtendExpirationWhenSlidingIsDisabled()
    {
        var user = new PocoUser("test");
        var timeProvider = new FakeTimeProvider();
        var httpContext = new Mock<HttpContext>();
        var userManager = MockHelpers.MockUserManager<PocoUser>();
        var identityOptions = new Mock<IOptions<IdentityOptions>>();
        identityOptions.Setup(a => a.Value).Returns(new IdentityOptions());
        var claimsManager = new Mock<IUserClaimsPrincipalFactory<PocoUser>>();
        var options = new Mock<IOptions<SecurityStampValidatorOptions>>();
        options.Setup(a => a.Value).Returns(new SecurityStampValidatorOptions { ValidationInterval = TimeSpan.FromMinutes(1), TimeProvider = timeProvider });
        var contextAccessor = new Mock<IHttpContextAccessor>();
        contextAccessor.Setup(a => a.HttpContext).Returns(httpContext.Object);
        var signInManager = new Mock<SignInManager<PocoUser>>(userManager.Object,
            contextAccessor.Object, claimsManager.Object, identityOptions.Object, null, new Mock<IAuthenticationSchemeProvider>().Object, new DefaultUserConfirmation<PocoUser>());
        signInManager.Setup(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>())).Returns(Task.FromResult(user));
        signInManager.Setup(s => s.CreateUserPrincipalAsync(It.IsAny<PocoUser>())).Returns(Task.FromResult(new ClaimsPrincipal(new ClaimsIdentity("auth"))));
        signInManager.Setup(s => s.SignInAsync(user, false, null)).Throws(new Exception("Shouldn't be called"));
        var services = new ServiceCollection();
        services.AddSingleton(options.Object);
        services.AddSingleton(signInManager.Object);
        services.AddSingleton<ISecurityStampValidator>(new SecurityStampValidator<PocoUser>(options.Object, signInManager.Object, new LoggerFactory()));
        httpContext.Setup(c => c.RequestServices).Returns(services.BuildServiceProvider());
        var id = new ClaimsIdentity(IdentityConstants.ApplicationScheme);
        id.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id));

        var ticket = new AuthenticationTicket(new ClaimsPrincipal(id),
            new AuthenticationProperties
            {
                IssuedUtc = timeProvider.GetUtcNow() - TimeSpan.FromDays(1),
                ExpiresUtc = timeProvider.GetUtcNow() + TimeSpan.FromDays(1),
            },
            IdentityConstants.ApplicationScheme);
        var context = new CookieValidatePrincipalContext(httpContext.Object, new AuthenticationSchemeBuilder(IdentityConstants.ApplicationScheme) { HandlerType = typeof(NoopHandler) }.Build(),
            new CookieAuthenticationOptions() { SlidingExpiration = false }, ticket);
        Assert.NotNull(context.Properties);
        Assert.NotNull(context.Options);
        Assert.NotNull(context.Principal);
        await SecurityStampValidator.ValidatePrincipalAsync(context);

        // Issued is moved forward, expires is not.
        var now = timeProvider.GetUtcNow();
        now = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second, now.Offset); // Truncate to the nearest second.
        Assert.Equal(now, context.Properties.IssuedUtc);
        Assert.Equal(now + TimeSpan.FromDays(1), context.Properties.ExpiresUtc);
        Assert.NotNull(context.Principal);
    }

    private async Task RunRememberClientCookieTest(bool shouldStampValidate, bool validationSuccess)
    {
        var user = new PocoUser("test");
        var httpContext = new Mock<HttpContext>();
        var userManager = MockHelpers.MockUserManager<PocoUser>();
        userManager.Setup(u => u.GetUserIdAsync(user)).ReturnsAsync(user.Id).Verifiable();
        var claimsManager = new Mock<IUserClaimsPrincipalFactory<PocoUser>>();
        var identityOptions = new Mock<IOptions<IdentityOptions>>();
        identityOptions.Setup(a => a.Value).Returns(new IdentityOptions());
        var options = new Mock<IOptions<SecurityStampValidatorOptions>>();
        options.Setup(a => a.Value).Returns(new SecurityStampValidatorOptions { ValidationInterval = TimeSpan.Zero });
        var contextAccessor = new Mock<IHttpContextAccessor>();
        contextAccessor.Setup(a => a.HttpContext).Returns(httpContext.Object);
        var signInManager = new Mock<SignInManager<PocoUser>>(userManager.Object,
            contextAccessor.Object, claimsManager.Object, identityOptions.Object, null, new Mock<IAuthenticationSchemeProvider>().Object, new DefaultUserConfirmation<PocoUser>());
        signInManager.Setup(s => s.ValidateTwoFactorSecurityStampAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(shouldStampValidate ? user : default).Verifiable();

        var authService = new Mock<IAuthenticationService>();
        authService.Setup(c => c.SignOutAsync(httpContext.Object, IdentityConstants.TwoFactorRememberMeScheme, /*properties*/null)).Returns(Task.CompletedTask).Verifiable();
        var schemeProvider = new Mock<IAuthenticationSchemeProvider>();
        schemeProvider.Setup(s => s.GetSchemeAsync(IdentityConstants.TwoFactorRememberMeScheme))
            .ReturnsAsync(new AuthenticationSchemeBuilder(IdentityConstants.TwoFactorRememberMeScheme) { HandlerType = typeof(NoopHandler) }.Build());
        var services = new ServiceCollection();
        services.AddSingleton(options.Object);
        services.AddSingleton(signInManager.Object);
        services.AddSingleton<ITwoFactorSecurityStampValidator>(new TwoFactorSecurityStampValidator<PocoUser>(options.Object, signInManager.Object, new LoggerFactory()));
        services.AddSingleton(authService.Object);
        services.AddSingleton(schemeProvider.Object);
        httpContext.Setup(c => c.RequestServices).Returns(services.BuildServiceProvider());

        var principal = await signInManager.Object.StoreRememberClient(user);
        var ticket = new AuthenticationTicket(principal,
            new AuthenticationProperties { IsPersistent = true },
            IdentityConstants.TwoFactorRememberMeScheme);
        var context = new CookieValidatePrincipalContext(httpContext.Object, new AuthenticationSchemeBuilder(IdentityConstants.ApplicationScheme) { HandlerType = typeof(NoopHandler) }.Build(), new CookieAuthenticationOptions(), ticket);
        Assert.NotNull(context.Properties);
        Assert.NotNull(context.Options);
        Assert.NotNull(context.Principal);
        await SecurityStampValidator.ValidateAsync<ITwoFactorSecurityStampValidator>(context);
        Assert.Equal(validationSuccess, context.Principal != null);

        signInManager.VerifyAll();
        userManager.VerifyAll();
    }

    [Fact]
    public Task TwoFactorRememberClientOnValidatePrincipalTestSuccess()
        => RunRememberClientCookieTest(shouldStampValidate: true, validationSuccess: true);

    [Fact]
    public Task TwoFactorRememberClientOnValidatePrincipalRejectsWhenValidateSecurityStampFails()
        => RunRememberClientCookieTest(shouldStampValidate: false, validationSuccess: false);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoFactorSecurityStampValidatorPreservesWindowAcrossSlidingRenewalsAndClearsMetadata(bool shouldStampValidate)
    {
        var user = new PocoUser("test");
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(start);
        var httpContext = new Mock<HttpContext>();
        var userManager = MockHelpers.MockUserManager<PocoUser>();
        userManager.Setup(u => u.GetUserIdAsync(user)).ReturnsAsync(user.Id);
        var claimsManager = new Mock<IUserClaimsPrincipalFactory<PocoUser>>();
        var identityOptions = new Mock<IOptions<IdentityOptions>>();
        identityOptions.Setup(a => a.Value).Returns(new IdentityOptions());
        var options = new Mock<IOptions<SecurityStampValidatorOptions>>();
        options.Setup(a => a.Value).Returns(new SecurityStampValidatorOptions
        {
            ValidationInterval = TimeSpan.FromMinutes(30),
            TimeProvider = timeProvider
        });
        var contextAccessor = new Mock<IHttpContextAccessor>();
        contextAccessor.Setup(a => a.HttpContext).Returns(httpContext.Object);
        var signInManager = new Mock<SignInManager<PocoUser>>(
            userManager.Object,
            contextAccessor.Object,
            claimsManager.Object,
            identityOptions.Object,
            null,
            new Mock<IAuthenticationSchemeProvider>().Object,
            new DefaultUserConfirmation<PocoUser>());
        signInManager.Setup(s => s.ValidateTwoFactorSecurityStampAsync(It.IsAny<ClaimsPrincipal>()))
            .ReturnsAsync(shouldStampValidate ? user : default);
        signInManager.Setup(s => s.SignOutAsync()).Returns(Task.CompletedTask);

        var authService = new Mock<IAuthenticationService>();
        authService.Setup(c => c.SignOutAsync(httpContext.Object, IdentityConstants.TwoFactorRememberMeScheme, null))
            .Returns(Task.CompletedTask);
        var schemeProvider = new Mock<IAuthenticationSchemeProvider>();
        schemeProvider.Setup(s => s.GetSchemeAsync(IdentityConstants.TwoFactorRememberMeScheme))
            .ReturnsAsync(new AuthenticationSchemeBuilder(IdentityConstants.TwoFactorRememberMeScheme) { HandlerType = typeof(NoopHandler) }.Build());

        var validator = new TwoFactorSecurityStampValidator<PocoUser>(options.Object, signInManager.Object, new LoggerFactory());
        var services = new ServiceCollection();
        services.AddSingleton(options.Object);
        services.AddSingleton(signInManager.Object);
        services.AddSingleton<ITwoFactorSecurityStampValidator>(validator);
        services.AddSingleton(authService.Object);
        services.AddSingleton(schemeProvider.Object);
        httpContext.Setup(c => c.RequestServices).Returns(services.BuildServiceProvider());

        var principal = await signInManager.Object.StoreRememberClient(user);
        var expireTimeSpan = TimeSpan.FromMinutes(10);
        var properties = new AuthenticationProperties
        {
            IsPersistent = true,
            IssuedUtc = start,
            ExpiresUtc = start.Add(expireTimeSpan)
        };
        var expectedLastValidated = start.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var scheme = new AuthenticationSchemeBuilder(IdentityConstants.TwoFactorRememberMeScheme) { HandlerType = typeof(NoopHandler) }.Build();
        var cookieOptions = new CookieAuthenticationOptions
        {
            ExpireTimeSpan = expireTimeSpan,
            SlidingExpiration = true,
            TimeProvider = timeProvider
        };

        for (var step = 1; step <= 5; step++)
        {
            timeProvider.Advance(TimeSpan.FromMinutes(6));
            var renewalContext = new CookieValidatePrincipalContext(
                httpContext.Object,
                scheme,
                cookieOptions,
                new AuthenticationTicket(principal, properties, IdentityConstants.TwoFactorRememberMeScheme))
            {
                SlidingExpirationRenewed = true
            };

            await SecurityStampValidator.ValidateAsync<ITwoFactorSecurityStampValidator>(renewalContext);

            Assert.Same(principal, renewalContext.Principal);
            Assert.False(renewalContext.ShouldRenew);
            Assert.True(properties.Items.TryGetValue(SecurityStampValidator.LastValidatedKey, out var storedLv));
            Assert.Equal(expectedLastValidated, storedLv);
            signInManager.Verify(s => s.ValidateTwoFactorSecurityStampAsync(It.IsAny<ClaimsPrincipal>()), Times.Never);

            var now = timeProvider.GetUtcNow();
            properties.IssuedUtc = now;
            properties.ExpiresUtc = now.Add(expireTimeSpan);
        }

        timeProvider.Advance(TimeSpan.FromMinutes(6));
        var validationContext = new CookieValidatePrincipalContext(
            httpContext.Object,
            scheme,
            cookieOptions,
            new AuthenticationTicket(principal, properties, IdentityConstants.TwoFactorRememberMeScheme))
        {
            SlidingExpirationRenewed = true
        };

        await SecurityStampValidator.ValidateAsync<ITwoFactorSecurityStampValidator>(validationContext);

        signInManager.Verify(s => s.ValidateTwoFactorSecurityStampAsync(It.IsAny<ClaimsPrincipal>()), Times.Once);
        signInManager.Verify(s => s.CreateUserPrincipalAsync(It.IsAny<PocoUser>()), Times.Never);
        if (shouldStampValidate)
        {
            Assert.Same(principal, validationContext.Principal);
            Assert.False(validationContext.ShouldRenew);
            Assert.False(properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));
            signInManager.Verify(s => s.SignOutAsync(), Times.Never);
            authService.Verify(c => c.SignOutAsync(httpContext.Object, IdentityConstants.TwoFactorRememberMeScheme, null), Times.Never);
        }
        else
        {
            Assert.Null(validationContext.Principal);
            signInManager.Verify(s => s.SignOutAsync(), Times.Once);
            authService.Verify(c => c.SignOutAsync(httpContext.Object, IdentityConstants.TwoFactorRememberMeScheme, null), Times.Once);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-number")]
    [InlineData(" 123 ")]
    [InlineData("999999999999999999")]
    [InlineData("-999999999999999999")]
    public async Task OnValidateIdentityValidatesImmediatelyWhenLastValidatedMetadataIsInvalid(string invalidValue)
    {
        var user = new PocoUser("test");
        var timeProvider = new FakeTimeProvider();
        var httpContext = new Mock<HttpContext>();
        var userManager = MockHelpers.MockUserManager<PocoUser>();
        var identityOptions = new Mock<IOptions<IdentityOptions>>();
        identityOptions.Setup(a => a.Value).Returns(new IdentityOptions());
        var claimsManager = new Mock<IUserClaimsPrincipalFactory<PocoUser>>();
        var options = new Mock<IOptions<SecurityStampValidatorOptions>>();
        options.Setup(a => a.Value).Returns(new SecurityStampValidatorOptions
        {
            ValidationInterval = TimeSpan.FromDays(1),
            TimeProvider = timeProvider
        });
        var contextAccessor = new Mock<IHttpContextAccessor>();
        contextAccessor.Setup(a => a.HttpContext).Returns(httpContext.Object);
        var signInManager = new Mock<SignInManager<PocoUser>>(
            userManager.Object,
            contextAccessor.Object,
            claimsManager.Object,
            identityOptions.Object,
            null,
            new Mock<IAuthenticationSchemeProvider>().Object,
            new DefaultUserConfirmation<PocoUser>());
        signInManager.Setup(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(user).Verifiable();
        signInManager.Setup(s => s.CreateUserPrincipalAsync(user)).ReturnsAsync(new ClaimsPrincipal(new ClaimsIdentity(IdentityConstants.ApplicationScheme))).Verifiable();

        var services = new ServiceCollection();
        services.AddSingleton(options.Object);
        services.AddSingleton(signInManager.Object);
        services.AddSingleton<ISecurityStampValidator>(new SecurityStampValidator<PocoUser>(options.Object, signInManager.Object, new LoggerFactory()));
        httpContext.Setup(c => c.RequestServices).Returns(services.BuildServiceProvider());

        var properties = new AuthenticationProperties
        {
            IssuedUtc = timeProvider.GetUtcNow(),
            ExpiresUtc = timeProvider.GetUtcNow().AddDays(14)
        };
        properties.Items[SecurityStampValidator.LastValidatedKey] = invalidValue;

        var id = new ClaimsIdentity(IdentityConstants.ApplicationScheme);
        id.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id));
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(id), properties, IdentityConstants.ApplicationScheme);
        var context = new CookieValidatePrincipalContext(
            httpContext.Object,
            new AuthenticationSchemeBuilder(IdentityConstants.ApplicationScheme) { HandlerType = typeof(NoopHandler) }.Build(),
            new CookieAuthenticationOptions(),
            ticket)
        {
            SlidingExpirationRenewed = true
        };

        await SecurityStampValidator.ValidatePrincipalAsync(context);

        Assert.NotNull(context.Principal);
        Assert.True(context.ShouldRenew);
        Assert.False(context.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));
        signInManager.VerifyAll();
    }

    [Fact]
    public async Task ValidateAsyncHandlesPreEpochTimestampOnSlidingRenewal()
    {
        var preEpochStart = new DateTimeOffset(1969, 12, 31, 23, 0, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(preEpochStart);
        var httpContext = new Mock<HttpContext>();
        var userManager = MockHelpers.MockUserManager<PocoUser>();
        var identityOptions = new Mock<IOptions<IdentityOptions>>();
        identityOptions.Setup(a => a.Value).Returns(new IdentityOptions());
        var claimsManager = new Mock<IUserClaimsPrincipalFactory<PocoUser>>();
        var options = new Mock<IOptions<SecurityStampValidatorOptions>>();
        options.Setup(a => a.Value).Returns(new SecurityStampValidatorOptions
        {
            ValidationInterval = TimeSpan.FromMinutes(30),
            TimeProvider = timeProvider
        });
        var contextAccessor = new Mock<IHttpContextAccessor>();
        contextAccessor.Setup(a => a.HttpContext).Returns(httpContext.Object);
        var signInManager = new Mock<SignInManager<PocoUser>>(
            userManager.Object,
            contextAccessor.Object,
            claimsManager.Object,
            identityOptions.Object,
            null,
            new Mock<IAuthenticationSchemeProvider>().Object,
            new DefaultUserConfirmation<PocoUser>());

        var validator = new SecurityStampValidator<PocoUser>(options.Object, signInManager.Object, new LoggerFactory());
        var properties = new AuthenticationProperties
        {
            IssuedUtc = preEpochStart,
            ExpiresUtc = preEpochStart.AddMinutes(20)
        };
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(IdentityConstants.ApplicationScheme)), properties, IdentityConstants.ApplicationScheme);
        var scheme = new AuthenticationSchemeBuilder(IdentityConstants.ApplicationScheme) { HandlerType = typeof(NoopHandler) }.Build();
        var cookieOptions = new CookieAuthenticationOptions
        {
            ExpireTimeSpan = TimeSpan.FromMinutes(20),
            SlidingExpiration = true,
            TimeProvider = timeProvider
        };

        timeProvider.Advance(TimeSpan.FromMinutes(12));
        var validateContext = new CookieValidatePrincipalContext(httpContext.Object, scheme, cookieOptions, ticket)
        {
            SlidingExpirationRenewed = true
        };

        await validator.ValidateAsync(validateContext);

        Assert.False(validateContext.ShouldRenew);
        Assert.True(properties.Items.TryGetValue(SecurityStampValidator.LastValidatedKey, out var raw));
        Assert.StartsWith("-", raw, StringComparison.Ordinal);
        Assert.Equal(preEpochStart, SecurityStampValidator.GetLastValidatedUtc(properties));
    }

    [Theory]
    [InlineData(0, 0, true, true)]
    [InlineData(-1, 12, true, true)]
    [InlineData(30, 12, false, false)]
    public async Task ValidateAsyncSkipsMetadataWhenValidationDisabledOrRefreshDisallowed(
        int validationIntervalMinutes,
        int elapsedMinutes,
        bool slidingExpirationRenewed,
        bool allowRefresh)
    {
        var timeProvider = new FakeTimeProvider();
        var httpContext = new Mock<HttpContext>();
        var userManager = MockHelpers.MockUserManager<PocoUser>();
        var identityOptions = new Mock<IOptions<IdentityOptions>>();
        identityOptions.Setup(a => a.Value).Returns(new IdentityOptions());
        var claimsManager = new Mock<IUserClaimsPrincipalFactory<PocoUser>>();
        var validationInterval = validationIntervalMinutes < 0
            ? TimeSpan.MaxValue
            : TimeSpan.FromMinutes(validationIntervalMinutes);
        var options = new Mock<IOptions<SecurityStampValidatorOptions>>();
        options.Setup(a => a.Value).Returns(new SecurityStampValidatorOptions
        {
            ValidationInterval = validationInterval,
            TimeProvider = timeProvider
        });
        var contextAccessor = new Mock<IHttpContextAccessor>();
        contextAccessor.Setup(a => a.HttpContext).Returns(httpContext.Object);
        var signInManager = new Mock<SignInManager<PocoUser>>(
            userManager.Object,
            contextAccessor.Object,
            claimsManager.Object,
            identityOptions.Object,
            null,
            new Mock<IAuthenticationSchemeProvider>().Object,
            new DefaultUserConfirmation<PocoUser>());
        signInManager.Setup(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>()))
            .Throws(new InvalidOperationException("Security stamp validation should not run."));

        var validator = new SecurityStampValidator<PocoUser>(options.Object, signInManager.Object, new LoggerFactory());
        var start = timeProvider.GetUtcNow();
        var properties = new AuthenticationProperties
        {
            IssuedUtc = start,
            ExpiresUtc = start.AddMinutes(20),
            AllowRefresh = allowRefresh
        };
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(IdentityConstants.ApplicationScheme)), properties, IdentityConstants.ApplicationScheme);
        var scheme = new AuthenticationSchemeBuilder(IdentityConstants.ApplicationScheme) { HandlerType = typeof(NoopHandler) }.Build();
        var cookieOptions = new CookieAuthenticationOptions
        {
            ExpireTimeSpan = TimeSpan.FromMinutes(20),
            SlidingExpiration = true,
            TimeProvider = timeProvider
        };

        timeProvider.Advance(TimeSpan.FromMinutes(elapsedMinutes));
        var validateContext = new CookieValidatePrincipalContext(httpContext.Object, scheme, cookieOptions, ticket)
        {
            SlidingExpirationRenewed = slidingExpirationRenewed
        };

        await validator.ValidateAsync(validateContext);

        Assert.False(validateContext.ShouldRenew);
        Assert.False(properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));
    }

    [Fact]
    public async Task CustomSecurityStampValidatorSubclassWithoutBaseCallStillClearsLastValidatedMetadata()
    {
        var user = new PocoUser("test");
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(start);
        var httpContext = new Mock<HttpContext>();
        var userManager = MockHelpers.MockUserManager<PocoUser>();
        var identityOptions = new Mock<IOptions<IdentityOptions>>();
        identityOptions.Setup(a => a.Value).Returns(new IdentityOptions());
        var claimsManager = new Mock<IUserClaimsPrincipalFactory<PocoUser>>();
        var options = new Mock<IOptions<SecurityStampValidatorOptions>>();
        options.Setup(a => a.Value).Returns(new SecurityStampValidatorOptions
        {
            ValidationInterval = TimeSpan.FromMinutes(30),
            TimeProvider = timeProvider
        });
        var contextAccessor = new Mock<IHttpContextAccessor>();
        contextAccessor.Setup(a => a.HttpContext).Returns(httpContext.Object);
        var signInManager = new Mock<SignInManager<PocoUser>>(
            userManager.Object,
            contextAccessor.Object,
            claimsManager.Object,
            identityOptions.Object,
            null,
            new Mock<IAuthenticationSchemeProvider>().Object,
            new DefaultUserConfirmation<PocoUser>());
        signInManager.Setup(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(user).Verifiable();

        var validator = new NoOpVerifiedSecurityStampValidator(options.Object, signInManager.Object, new LoggerFactory());
        var services = new ServiceCollection();
        services.AddSingleton<ISecurityStampValidator>(validator);
        httpContext.Setup(c => c.RequestServices).Returns(services.BuildServiceProvider());

        var properties = new AuthenticationProperties
        {
            IssuedUtc = start.AddMinutes(24),
            ExpiresUtc = start.AddMinutes(44)
        };
        properties.Items[SecurityStampValidator.LastValidatedKey] = start.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

        timeProvider.Advance(TimeSpan.FromMinutes(31));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(IdentityConstants.ApplicationScheme));
        var ticket = new AuthenticationTicket(principal, properties, IdentityConstants.ApplicationScheme);
        var context = new CookieValidatePrincipalContext(
            httpContext.Object,
            new AuthenticationSchemeBuilder(IdentityConstants.ApplicationScheme) { HandlerType = typeof(NoopHandler) }.Build(),
            new CookieAuthenticationOptions { SlidingExpiration = true },
            ticket);

        await SecurityStampValidator.ValidatePrincipalAsync(context);

        Assert.False(context.Properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));
        Assert.False(context.ShouldRenew);
        signInManager.VerifyAll();
    }

    [Fact]
    public async Task ValidateAsyncPreservesLastValidatedMetadataWhenOnRefreshingPrincipalRejectsPrincipal()
    {
        var user = new PocoUser("test");
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(start);
        var httpContext = new Mock<HttpContext>();
        var userManager = MockHelpers.MockUserManager<PocoUser>();
        var identityOptions = new Mock<IOptions<IdentityOptions>>();
        identityOptions.Setup(a => a.Value).Returns(new IdentityOptions());
        var claimsManager = new Mock<IUserClaimsPrincipalFactory<PocoUser>>();
        var options = new Mock<IOptions<SecurityStampValidatorOptions>>();
        options.Setup(a => a.Value).Returns(new SecurityStampValidatorOptions
        {
            ValidationInterval = TimeSpan.FromMinutes(30),
            TimeProvider = timeProvider,
            OnRefreshingPrincipal = replaceContext =>
            {
                replaceContext.NewPrincipal = null;
                return Task.CompletedTask;
            }
        });
        var contextAccessor = new Mock<IHttpContextAccessor>();
        contextAccessor.Setup(a => a.HttpContext).Returns(httpContext.Object);
        var signInManager = new Mock<SignInManager<PocoUser>>(
            userManager.Object,
            contextAccessor.Object,
            claimsManager.Object,
            identityOptions.Object,
            null,
            new Mock<IAuthenticationSchemeProvider>().Object,
            new DefaultUserConfirmation<PocoUser>());
        signInManager.Setup(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(user).Verifiable();
        signInManager.Setup(s => s.CreateUserPrincipalAsync(user))
            .ReturnsAsync(new ClaimsPrincipal(new ClaimsIdentity(IdentityConstants.ApplicationScheme)))
            .Verifiable();

        var validator = new SecurityStampValidator<PocoUser>(options.Object, signInManager.Object, new LoggerFactory());
        var properties = new AuthenticationProperties
        {
            IssuedUtc = start.AddMinutes(24),
            ExpiresUtc = start.AddMinutes(44)
        };
        var expectedLastValidated = start.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        properties.Items[SecurityStampValidator.LastValidatedKey] = expectedLastValidated;

        timeProvider.Advance(TimeSpan.FromMinutes(31));
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(IdentityConstants.ApplicationScheme)), properties, IdentityConstants.ApplicationScheme);
        var context = new CookieValidatePrincipalContext(
            httpContext.Object,
            new AuthenticationSchemeBuilder(IdentityConstants.ApplicationScheme) { HandlerType = typeof(NoopHandler) }.Build(),
            new CookieAuthenticationOptions { SlidingExpiration = true },
            ticket);

        await validator.ValidateAsync(context);

        Assert.Null(context.Principal);
        Assert.True(context.Properties.Items.TryGetValue(SecurityStampValidator.LastValidatedKey, out var remainingValue));
        Assert.Equal(expectedLastValidated, remainingValue);
        signInManager.VerifyAll();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ValidateAsyncWithOneThirdExpirationToValidationRatioPreservesWindowAcrossFiveRenewals(bool shouldStampValidate)
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var expireTimeSpan = TimeSpan.FromMinutes(10);
        var validationInterval = TimeSpan.FromMinutes(30);
        var expectedLastValidated = start.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var harness = CreateSlidingValidationHarness(start, validationInterval, shouldStampValidate);

        var properties = new AuthenticationProperties
        {
            IssuedUtc = start,
            ExpiresUtc = start.Add(expireTimeSpan)
        };

        for (var renewalIndex = 1; renewalIndex <= 5; renewalIndex++)
        {
            harness.TimeProvider.Advance(TimeSpan.FromMinutes(6));
            var renewalContext = await InvokeValidateAsync(harness, properties, expireTimeSpan, slidingExpirationRenewed: true);

            Assert.NotNull(renewalContext.Principal);
            Assert.False(renewalContext.ShouldRenew);
            Assert.True(properties.Items.TryGetValue(SecurityStampValidator.LastValidatedKey, out var storedValue));
            Assert.Equal(expectedLastValidated, storedValue);
            harness.SignInManager.Verify(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>()), Times.Never);
        }

        Assert.Equal(start.AddMinutes(30), properties.IssuedUtc);
        Assert.Equal(start.AddMinutes(40), properties.ExpiresUtc);

        harness.TimeProvider.Advance(TimeSpan.FromSeconds(1));
        var validationContext = await InvokeValidateAsync(harness, properties, expireTimeSpan, slidingExpirationRenewed: false);

        AssertPostValidationOutcome(harness, validationContext, properties, shouldStampValidate);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ValidateAsyncWithOneHalfExpirationToValidationRatioRevalidatesAfterBoundary(bool shouldStampValidate)
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var expireTimeSpan = TimeSpan.FromMinutes(15);
        var validationInterval = TimeSpan.FromMinutes(30);
        var expectedLastValidated = start.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var harness = CreateSlidingValidationHarness(start, validationInterval, shouldStampValidate);

        var properties = new AuthenticationProperties
        {
            IssuedUtc = start,
            ExpiresUtc = start.Add(expireTimeSpan)
        };

        for (var renewalIndex = 1; renewalIndex <= 3; renewalIndex++)
        {
            harness.TimeProvider.Advance(TimeSpan.FromMinutes(8));
            var renewalContext = await InvokeValidateAsync(harness, properties, expireTimeSpan, slidingExpirationRenewed: true);

            Assert.NotNull(renewalContext.Principal);
            Assert.False(renewalContext.ShouldRenew);
            Assert.True(properties.Items.TryGetValue(SecurityStampValidator.LastValidatedKey, out var storedValue));
            Assert.Equal(expectedLastValidated, storedValue);
            harness.SignInManager.Verify(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>()), Times.Never);
        }

        Assert.Equal(start.AddMinutes(24), properties.IssuedUtc);
        Assert.Equal(start.AddMinutes(39), properties.ExpiresUtc);

        harness.TimeProvider.Advance(TimeSpan.FromMinutes(6));
        var boundaryContext = await InvokeValidateAsync(harness, properties, expireTimeSpan, slidingExpirationRenewed: false);

        Assert.NotNull(boundaryContext.Principal);
        Assert.False(boundaryContext.ShouldRenew);
        Assert.Equal(start.AddMinutes(24), properties.IssuedUtc);
        Assert.True(properties.Items.TryGetValue(SecurityStampValidator.LastValidatedKey, out var boundaryValue));
        Assert.Equal(expectedLastValidated, boundaryValue);
        harness.SignInManager.Verify(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>()), Times.Never);

        harness.TimeProvider.Advance(TimeSpan.FromSeconds(1));
        var validationContext = await InvokeValidateAsync(harness, properties, expireTimeSpan, slidingExpirationRenewed: false);

        AssertPostValidationOutcome(harness, validationContext, properties, shouldStampValidate);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ValidateAsyncWithDoubleExpirationToValidationRatioNeverWritesMetadata(bool shouldStampValidate)
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var expireTimeSpan = TimeSpan.FromMinutes(60);
        var validationInterval = TimeSpan.FromMinutes(30);
        var harness = CreateSlidingValidationHarness(start, validationInterval, shouldStampValidate);

        var properties = new AuthenticationProperties
        {
            IssuedUtc = start,
            ExpiresUtc = start.Add(expireTimeSpan)
        };
        Assert.Equal(2, properties.Items.Count);

        harness.TimeProvider.Advance(TimeSpan.FromMinutes(20));
        var beforeHalfLife = await InvokeValidateAsync(harness, properties, expireTimeSpan, slidingExpirationRenewed: false);
        Assert.NotNull(beforeHalfLife.Principal);
        Assert.False(beforeHalfLife.ShouldRenew);
        Assert.False(properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));
        Assert.Equal(2, properties.Items.Count);
        harness.SignInManager.Verify(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>()), Times.Never);

        harness.TimeProvider.Advance(TimeSpan.FromMinutes(10));
        var atHalfLife = await InvokeValidateAsync(harness, properties, expireTimeSpan, slidingExpirationRenewed: false);
        Assert.NotNull(atHalfLife.Principal);
        Assert.False(atHalfLife.ShouldRenew);
        Assert.False(properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));
        Assert.Equal(2, properties.Items.Count);
        harness.SignInManager.Verify(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>()), Times.Never);

        harness.TimeProvider.Advance(TimeSpan.FromMinutes(1));
        var pastHalfLife = await InvokeValidateAsync(harness, properties, expireTimeSpan, slidingExpirationRenewed: true);
        Assert.False(properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));
        Assert.Equal(2, properties.Items.Count);
        AssertPostValidationOutcome(harness, pastHalfLife, properties, shouldStampValidate);
    }

    [Fact]
    public async Task ValidateAsyncDoesNotWriteMetadataWhenSlidingExpirationRenewedIsFalsePastHalfLife()
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var expireTimeSpan = TimeSpan.FromMinutes(10);
        var validationInterval = TimeSpan.FromMinutes(30);
        var harness = CreateSlidingValidationHarness(start, validationInterval, shouldStampValidate: true);

        var properties = new AuthenticationProperties
        {
            IssuedUtc = start,
            ExpiresUtc = start.Add(expireTimeSpan),
            AllowRefresh = true
        };
        var initialItemCount = properties.Items.Count;

        harness.TimeProvider.Advance(TimeSpan.FromMinutes(6));
        var vetoedContext = await InvokeValidateAsync(harness, properties, expireTimeSpan, slidingExpirationRenewed: false);

        Assert.NotNull(vetoedContext.Principal);
        Assert.False(vetoedContext.ShouldRenew);
        Assert.False(properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));
        Assert.Equal(initialItemCount, properties.Items.Count);
        Assert.Equal(start, properties.IssuedUtc);
        harness.SignInManager.Verify(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>()), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ValidateAsyncWritesMetadataWhenSlidingExpirationRenewedIsTrueBeforeHalfLifeAndRevalidates(bool shouldStampValidate)
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var expireTimeSpan = TimeSpan.FromMinutes(60);
        var validationInterval = TimeSpan.FromMinutes(30);
        var expectedLastValidated = start.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var harness = CreateSlidingValidationHarness(start, validationInterval, shouldStampValidate);

        var properties = new AuthenticationProperties
        {
            IssuedUtc = start,
            ExpiresUtc = start.Add(expireTimeSpan)
        };

        harness.TimeProvider.Advance(TimeSpan.FromMinutes(16));
        var forcedEarlyRenewal = await InvokeValidateAsync(harness, properties, expireTimeSpan, slidingExpirationRenewed: true);

        Assert.NotNull(forcedEarlyRenewal.Principal);
        Assert.False(forcedEarlyRenewal.ShouldRenew);
        Assert.True(properties.Items.TryGetValue(SecurityStampValidator.LastValidatedKey, out var storedValue));
        Assert.Equal(expectedLastValidated, storedValue);
        Assert.Equal(start.AddMinutes(16), properties.IssuedUtc);
        Assert.Equal(start.AddMinutes(76), properties.ExpiresUtc);
        harness.SignInManager.Verify(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>()), Times.Never);

        harness.TimeProvider.Advance(TimeSpan.FromMinutes(14));
        var atBoundary = await InvokeValidateAsync(harness, properties, expireTimeSpan, slidingExpirationRenewed: false);
        Assert.NotNull(atBoundary.Principal);
        Assert.False(atBoundary.ShouldRenew);
        Assert.True(properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));
        harness.SignInManager.Verify(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>()), Times.Never);

        harness.TimeProvider.Advance(TimeSpan.FromMinutes(1));
        var afterInterval = await InvokeValidateAsync(harness, properties, expireTimeSpan, slidingExpirationRenewed: false);
        AssertPostValidationOutcome(harness, afterInterval, properties, shouldStampValidate);
    }

    private static SlidingValidationHarness CreateSlidingValidationHarness(
        DateTimeOffset start,
        TimeSpan validationInterval,
        bool shouldStampValidate)
    {
        var user = new PocoUser("test");
        var timeProvider = new FakeTimeProvider(start);
        var httpContext = new Mock<HttpContext>();
        var userManager = MockHelpers.MockUserManager<PocoUser>();
        var identityOptions = new Mock<IOptions<IdentityOptions>>();
        identityOptions.Setup(a => a.Value).Returns(new IdentityOptions());
        var claimsManager = new Mock<IUserClaimsPrincipalFactory<PocoUser>>();
        var options = new Mock<IOptions<SecurityStampValidatorOptions>>();
        options.Setup(a => a.Value).Returns(new SecurityStampValidatorOptions
        {
            ValidationInterval = validationInterval,
            TimeProvider = timeProvider
        });
        var contextAccessor = new Mock<IHttpContextAccessor>();
        contextAccessor.Setup(a => a.HttpContext).Returns(httpContext.Object);
        var signInManager = new Mock<SignInManager<PocoUser>>(
            userManager.Object,
            contextAccessor.Object,
            claimsManager.Object,
            identityOptions.Object,
            null,
            new Mock<IAuthenticationSchemeProvider>().Object,
            new DefaultUserConfirmation<PocoUser>());
        signInManager.Setup(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>()))
            .ReturnsAsync(shouldStampValidate ? user : default);
        signInManager.Setup(s => s.SignOutAsync()).Returns(Task.CompletedTask);

        var refreshedIdentity = new ClaimsIdentity(IdentityConstants.ApplicationScheme);
        refreshedIdentity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id));
        refreshedIdentity.AddClaim(new Claim("refreshed", "true"));
        var refreshedPrincipal = new ClaimsPrincipal(refreshedIdentity);
        signInManager.Setup(s => s.CreateUserPrincipalAsync(user)).ReturnsAsync(refreshedPrincipal);

        var authService = new Mock<IAuthenticationService>();
        authService.Setup(c => c.SignOutAsync(httpContext.Object, IdentityConstants.TwoFactorRememberMeScheme, null))
            .Returns(Task.CompletedTask);
        var schemeProvider = new Mock<IAuthenticationSchemeProvider>();
        schemeProvider.Setup(s => s.GetSchemeAsync(IdentityConstants.TwoFactorRememberMeScheme))
            .ReturnsAsync(new AuthenticationSchemeBuilder(IdentityConstants.TwoFactorRememberMeScheme) { HandlerType = typeof(NoopHandler) }.Build());

        var validator = new SecurityStampValidator<PocoUser>(options.Object, signInManager.Object, new LoggerFactory());
        var services = new ServiceCollection();
        services.AddSingleton(options.Object);
        services.AddSingleton(signInManager.Object);
        services.AddSingleton<ISecurityStampValidator>(validator);
        services.AddSingleton(authService.Object);
        services.AddSingleton(schemeProvider.Object);
        httpContext.Setup(c => c.RequestServices).Returns(services.BuildServiceProvider());

        return new SlidingValidationHarness(
            user,
            timeProvider,
            httpContext,
            signInManager,
            authService,
            validator,
            refreshedPrincipal);
    }

    private static async Task<CookieValidatePrincipalContext> InvokeValidateAsync(
        SlidingValidationHarness harness,
        AuthenticationProperties properties,
        TimeSpan expireTimeSpan,
        bool slidingExpirationRenewed)
    {
        var identity = new ClaimsIdentity(IdentityConstants.ApplicationScheme);
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, harness.User.Id));
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), properties, IdentityConstants.ApplicationScheme);
        var scheme = new AuthenticationSchemeBuilder(IdentityConstants.ApplicationScheme) { HandlerType = typeof(NoopHandler) }.Build();
        var cookieOptions = new CookieAuthenticationOptions
        {
            ExpireTimeSpan = expireTimeSpan,
            SlidingExpiration = true,
            TimeProvider = harness.TimeProvider
        };
        var validateContext = new CookieValidatePrincipalContext(harness.HttpContext.Object, scheme, cookieOptions, ticket)
        {
            SlidingExpirationRenewed = slidingExpirationRenewed
        };

        await harness.Validator.ValidateAsync(validateContext);

        if ((slidingExpirationRenewed || validateContext.ShouldRenew) && validateContext.Principal is not null)
        {
            var now = harness.TimeProvider.GetUtcNow();
            properties.IssuedUtc = now;
            properties.ExpiresUtc = now.Add(expireTimeSpan);
        }

        return validateContext;
    }

    private static void AssertPostValidationOutcome(
        SlidingValidationHarness harness,
        CookieValidatePrincipalContext validationContext,
        AuthenticationProperties properties,
        bool shouldStampValidate)
    {
        harness.SignInManager.Verify(s => s.ValidateSecurityStampAsync(It.IsAny<ClaimsPrincipal>()), Times.Once);
        if (shouldStampValidate)
        {
            Assert.False(properties.Items.ContainsKey(SecurityStampValidator.LastValidatedKey));
            Assert.Same(harness.RefreshedPrincipal, validationContext.Principal);
            Assert.True(validationContext.ShouldRenew);
            harness.SignInManager.Verify(s => s.CreateUserPrincipalAsync(harness.User), Times.Once);
            harness.SignInManager.Verify(s => s.SignOutAsync(), Times.Never);
            harness.AuthService.Verify(c => c.SignOutAsync(harness.HttpContext.Object, IdentityConstants.TwoFactorRememberMeScheme, null), Times.Never);
        }
        else
        {
            Assert.Null(validationContext.Principal);
            harness.SignInManager.Verify(s => s.SignOutAsync(), Times.Once);
            harness.AuthService.Verify(c => c.SignOutAsync(harness.HttpContext.Object, IdentityConstants.TwoFactorRememberMeScheme, null), Times.Once);
        }
    }

    private sealed class SlidingValidationHarness
    {
        public SlidingValidationHarness(
            PocoUser user,
            FakeTimeProvider timeProvider,
            Mock<HttpContext> httpContext,
            Mock<SignInManager<PocoUser>> signInManager,
            Mock<IAuthenticationService> authService,
            SecurityStampValidator<PocoUser> validator,
            ClaimsPrincipal refreshedPrincipal)
        {
            User = user;
            TimeProvider = timeProvider;
            HttpContext = httpContext;
            SignInManager = signInManager;
            AuthService = authService;
            Validator = validator;
            RefreshedPrincipal = refreshedPrincipal;
        }

        public PocoUser User { get; }
        public FakeTimeProvider TimeProvider { get; }
        public Mock<HttpContext> HttpContext { get; }
        public Mock<SignInManager<PocoUser>> SignInManager { get; }
        public Mock<IAuthenticationService> AuthService { get; }
        public SecurityStampValidator<PocoUser> Validator { get; }
        public ClaimsPrincipal RefreshedPrincipal { get; }
    }

    private sealed class NoOpVerifiedSecurityStampValidator : SecurityStampValidator<PocoUser>
    {
        public NoOpVerifiedSecurityStampValidator(
            IOptions<SecurityStampValidatorOptions> options,
            SignInManager<PocoUser> signInManager,
            ILoggerFactory logger)
            : base(options, signInManager, logger)
        {
        }

        protected override Task SecurityStampVerified(PocoUser user, CookieValidatePrincipalContext context)
            => Task.CompletedTask;
    }
}
