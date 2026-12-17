// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Identity;

/// <summary>
/// Provides default implementation of validation functions for security stamps.
/// </summary>
/// <typeparam name="TUser">The type encapsulating a user.</typeparam>
public class SecurityStampValidator<TUser> : ISecurityStampValidator where TUser : class
{
    /// <summary>
    /// Creates a new instance of <see cref="SecurityStampValidator{TUser}"/>.
    /// </summary>
    /// <param name="options">Used to access the <see cref="IdentityOptions"/>.</param>
    /// <param name="signInManager">The <see cref="SignInManager{TUser}"/>.</param>
    /// <param name="clock">The system clock.</param>
    /// <param name="logger">The logger.</param>
    [Obsolete("ISystemClock is obsolete, use TimeProvider on SecurityStampValidatorOptions instead.")]
    public SecurityStampValidator(IOptions<SecurityStampValidatorOptions> options, SignInManager<TUser> signInManager, ISystemClock clock, ILoggerFactory logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(signInManager);
        SignInManager = signInManager;
        Options = options.Value;
        TimeProvider = Options.TimeProvider ?? TimeProvider.System;
        Clock = new TimeProviderClock(TimeProvider);
        Logger = logger.CreateLogger(GetType());
    }

    /// <summary>
    /// Creates a new instance of <see cref="SecurityStampValidator{TUser}"/>.
    /// </summary>
    /// <param name="options">Used to access the <see cref="IdentityOptions"/>.</param>
    /// <param name="signInManager">The <see cref="SignInManager{TUser}"/>.</param>
    /// <param name="logger">The logger.</param>
    public SecurityStampValidator(IOptions<SecurityStampValidatorOptions> options, SignInManager<TUser> signInManager, ILoggerFactory logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(signInManager);
        SignInManager = signInManager;
        Options = options.Value;
        TimeProvider = Options.TimeProvider ?? TimeProvider.System;
#pragma warning disable CS0618 // Type or member is obsolete
        Clock = new TimeProviderClock(TimeProvider);
#pragma warning restore CS0618 // Type or member is obsolete
        Logger = logger.CreateLogger(GetType());
    }

    /// <summary>
    /// The SignInManager.
    /// </summary>
    public SignInManager<TUser> SignInManager { get; }

    /// <summary>
    /// The <see cref="SecurityStampValidatorOptions"/>.
    /// </summary>
    public SecurityStampValidatorOptions Options { get; }

    /// <summary>
    /// The <see cref="ISystemClock"/>.
    /// </summary>
    [Obsolete("ISystemClock is obsolete, use TimeProvider instead.")]
    public ISystemClock Clock { get; }

    /// <summary>
    /// The <see cref="System.TimeProvider"/>.
    /// </summary>
    public TimeProvider TimeProvider { get; }

    /// <summary>
    /// Gets the <see cref="ILogger"/> used to log messages.
    /// </summary>
    /// <value>
    /// The <see cref="ILogger"/> used to log messages.
    /// </value>
    public ILogger Logger { get; set; }

    /// <summary>
    /// Called when the security stamp has been verified.
    /// </summary>
    /// <param name="user">The user who has been verified.</param>
    /// <param name="context">The <see cref="CookieValidatePrincipalContext"/>.</param>
    /// <returns>A task.</returns>
    protected virtual async Task SecurityStampVerified(TUser user, CookieValidatePrincipalContext context)
    {
        var newPrincipal = await SignInManager.CreateUserPrincipalAsync(user);

        if (Options.OnRefreshingPrincipal != null)
        {
            var replaceContext = new SecurityStampRefreshingPrincipalContext
            {
                CurrentPrincipal = context.Principal,
                NewPrincipal = newPrincipal
            };

            // Note: a null principal is allowed and results in a failed authentication.
            await Options.OnRefreshingPrincipal(replaceContext);
            newPrincipal = replaceContext.NewPrincipal;
        }

        // REVIEW: note we lost login authentication method
        context.Properties.Items.Remove(SecurityStampValidator.LastValidatedKey);
        context.ReplacePrincipal(newPrincipal);
        context.ShouldRenew = true;

        if (!context.Options.SlidingExpiration)
        {
            // On renewal calculate the new ticket length relative to now to avoid
            // extending the expiration.
            context.Properties.IssuedUtc = TimeProvider.GetUtcNow();
        }
    }

    /// <summary>
    /// Verifies the principal's security stamp, returns the matching user if successful
    /// </summary>
    /// <param name="principal">The principal to verify.</param>
    /// <returns>The verified user or null if verification fails.</returns>
    protected virtual Task<TUser?> VerifySecurityStamp(ClaimsPrincipal? principal)
        => SignInManager.ValidateSecurityStampAsync(principal);

    /// <summary>
    /// Validates a security stamp of an identity as an asynchronous operation, and rebuilds the identity if the validation succeeds, otherwise rejects
    /// the identity.
    /// </summary>
    /// <param name="context">The context containing the <see cref="System.Security.Claims.ClaimsPrincipal"/>
    /// and <see cref="AuthenticationProperties"/> to validate.</param>
    /// <returns>The <see cref="Task"/> that represents the asynchronous validation operation.</returns>
    public virtual async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var currentUtc = TimeProvider.GetUtcNow();
        var lastValidatedUtc = SecurityStampValidator.GetLastValidatedUtc(context.Properties);

        // Only validate if enough time has elapsed
        var validate = lastValidatedUtc is null;
        if (lastValidatedUtc is not null)
        {
            var timeElapsed = currentUtc.Subtract(lastValidatedUtc.Value);
            validate = timeElapsed > Options.ValidationInterval;
        }
        if (validate)
        {
            var user = await VerifySecurityStamp(context.Principal);
            if (user != null)
            {
                var hadLastValidated = context.Properties.Items.Remove(SecurityStampValidator.LastValidatedKey);
                await SecurityStampVerified(user, context);
                if (hadLastValidated && context.Principal is not null && !context.ShouldRenew)
                {
                    context.ShouldRenew = true;
                    if (!context.Options.SlidingExpiration)
                    {
                        context.Properties.IssuedUtc = TimeProvider.GetUtcNow();
                    }
                }
            }
            else
            {
                Logger.LogDebug(EventIds.SecurityStampValidationFailed, "Security stamp validation failed, rejecting cookie.");
                context.RejectPrincipal();
                await SignInManager.SignOutAsync();

                var schemes = context.HttpContext.RequestServices.GetRequiredService<IAuthenticationSchemeProvider>();
                if (await schemes.GetSchemeAsync(IdentityConstants.TwoFactorRememberMeScheme) != null)
                {
                    await SignInManager.Context.SignOutAsync(IdentityConstants.TwoFactorRememberMeScheme);
                }
            }
        }
    }
}

/// <summary>
/// Static helper class used to configure a CookieAuthenticationNotifications to validate a cookie against a user's security
/// stamp.
/// </summary>
public static class SecurityStampValidator
{
    internal const string LastValidatedKey = ".lv";
    private static readonly long MinUnixSeconds = DateTimeOffset.MinValue.ToUnixTimeSeconds();
    private static readonly long MaxUnixSeconds = DateTimeOffset.MaxValue.ToUnixTimeSeconds();

    internal static DateTimeOffset? GetLastValidatedUtc(AuthenticationProperties properties)
    {
        if (properties.Items.TryGetValue(LastValidatedKey, out var raw))
        {
            if (raw is not null
                && long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var unixSeconds)
                && unixSeconds >= MinUnixSeconds
                && unixSeconds <= MaxUnixSeconds)
            {
                return DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            }

            return null;
        }

        return properties.IssuedUtc;
    }

    internal static Task CheckSlidingExpirationAsync(CookieSlidingExpirationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.ShouldRenew || context.Properties.IssuedUtc is not { } issuedUtc)
        {
            return Task.CompletedTask;
        }

        var validatorOptions = context.HttpContext.RequestServices?.GetService<IOptions<SecurityStampValidatorOptions>>()?.Value;
        var validationInterval = validatorOptions?.ValidationInterval ?? TimeSpan.FromMinutes(30);
        if (validationInterval <= TimeSpan.Zero || validationInterval == TimeSpan.MaxValue)
        {
            return Task.CompletedTask;
        }

        var timeProvider = validatorOptions?.TimeProvider is { } validatorTimeProvider && !ReferenceEquals(validatorTimeProvider, TimeProvider.System)
            ? validatorTimeProvider
            : (context.Options.TimeProvider ?? TimeProvider.System);
        var currentUtc = timeProvider.GetUtcNow();

        if (GetLastValidatedUtc(context.Properties) is { } baselineUtc
            && currentUtc.Subtract(baselineUtc) <= validationInterval)
        {
            context.Properties.Items.TryAdd(
                LastValidatedKey,
                issuedUtc.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Validates a principal against a user's stored security stamp.
    /// </summary>
    /// <param name="context">The context containing the <see cref="System.Security.Claims.ClaimsPrincipal"/>
    /// and <see cref="AuthenticationProperties"/> to validate.</param>
    /// <returns>The <see cref="Task"/> that represents the asynchronous validation operation.</returns>
    public static Task ValidatePrincipalAsync(CookieValidatePrincipalContext context)
        => ValidateAsync<ISecurityStampValidator>(context);

    /// <summary>
    /// Used to validate the <see cref="IdentityConstants.TwoFactorUserIdScheme"/> and
    /// <see cref="IdentityConstants.TwoFactorRememberMeScheme"/> cookies against the user's
    /// stored security stamp.
    /// </summary>
    /// <param name="context">The context containing the <see cref="System.Security.Claims.ClaimsPrincipal"/>
    /// and <see cref="AuthenticationProperties"/> to validate.</param>
    /// <returns>The <see cref="Task"/> that represents the asynchronous validation operation.</returns>
    public static Task ValidateAsync<TValidator>(CookieValidatePrincipalContext context) where TValidator : ISecurityStampValidator
    {
        if (context.HttpContext.RequestServices == null)
        {
            throw new InvalidOperationException("RequestServices is null.");
        }

        var validator = context.HttpContext.RequestServices.GetRequiredService<TValidator>();
        return validator.ValidateAsync(context);
    }
}

internal sealed class PostConfigureSecurityStampCookieOptions : IPostConfigureOptions<CookieAuthenticationOptions>
{
    private static readonly Func<CookieValidatePrincipalContext, Task> DefaultOnValidatePrincipal = new CookieAuthenticationEvents().OnValidatePrincipal;
    private static readonly Func<CookieSlidingExpirationContext, Task> DefaultOnCheckSlidingExpiration = new CookieAuthenticationEvents().OnCheckSlidingExpiration;

    public void PostConfigure(string? name, CookieAuthenticationOptions options)
    {
        if (options.EventsType is not null || options.Events is null)
        {
            return;
        }

        if (options.Events.OnValidatePrincipal is null || options.Events.OnValidatePrincipal == DefaultOnValidatePrincipal)
        {
            return;
        }

        var isIdentityCookieScheme = string.Equals(name, IdentityConstants.ApplicationScheme, StringComparison.Ordinal)
            || string.Equals(name, IdentityConstants.TwoFactorRememberMeScheme, StringComparison.Ordinal);
        var usesSecurityStampValidator = options.Events.OnValidatePrincipal.Method.DeclaringType == typeof(SecurityStampValidator);
        if (!isIdentityCookieScheme && !usesSecurityStampValidator)
        {
            return;
        }

        var existing = options.Events.OnCheckSlidingExpiration;
        if (existing == SecurityStampValidator.CheckSlidingExpirationAsync || existing?.Target is ChainedSlidingExpiration)
        {
            return;
        }

        if (existing is null || existing == DefaultOnCheckSlidingExpiration)
        {
            options.Events.OnCheckSlidingExpiration = SecurityStampValidator.CheckSlidingExpirationAsync;
            return;
        }

        options.Events.OnCheckSlidingExpiration = new ChainedSlidingExpiration(existing).InvokeAsync;
    }

    private sealed class ChainedSlidingExpiration(Func<CookieSlidingExpirationContext, Task> inner)
    {
        public async Task InvokeAsync(CookieSlidingExpirationContext context)
        {
            await inner(context);
            await SecurityStampValidator.CheckSlidingExpirationAsync(context);
        }
    }
}
