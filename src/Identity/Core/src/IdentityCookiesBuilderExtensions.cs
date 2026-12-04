// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Identity;

/// <summary>
/// Helper functions for configuring identity services.
/// </summary>
public static class IdentityCookieAuthenticationBuilderExtensions
{
    /// <summary>
    /// Adds cookie authentication.
    /// </summary>
    /// <param name="builder">The current <see cref="AuthenticationBuilder"/> instance.</param>
    /// <returns>The <see cref="IdentityCookiesBuilder"/> which can be used to configure the identity cookies.</returns>
    public static IdentityCookiesBuilder AddIdentityCookies(this AuthenticationBuilder builder)
        => builder.AddIdentityCookies(o => { });

    /// <summary>
    /// Adds the cookie authentication needed for sign in manager.
    /// </summary>
    /// <param name="builder">The current <see cref="AuthenticationBuilder"/> instance.</param>
    /// <param name="configureCookies">Action used to configure the cookies.</param>
    /// <returns>The <see cref="IdentityCookiesBuilder"/> which can be used to configure the identity cookies.</returns>
    public static IdentityCookiesBuilder AddIdentityCookies(this AuthenticationBuilder builder, Action<IdentityCookiesBuilder> configureCookies)
    {
        var cookieBuilder = new IdentityCookiesBuilder();
        cookieBuilder.ApplicationCookie = builder.AddApplicationCookie();
        cookieBuilder.ExternalCookie = builder.AddExternalCookie();
        cookieBuilder.TwoFactorRememberMeCookie = builder.AddTwoFactorRememberMeCookie();
        cookieBuilder.TwoFactorUserIdCookie = builder.AddTwoFactorUserIdCookie();
        configureCookies?.Invoke(cookieBuilder);
        return cookieBuilder;
    }

    /// <summary>
    /// Adds the identity application cookie.
    /// </summary>
    /// <param name="builder">The current <see cref="AuthenticationBuilder"/> instance.</param>
    /// <returns>The <see cref="OptionsBuilder{TOptions}"/> which can be used to configure the cookie authentication.</returns>
    public static OptionsBuilder<CookieAuthenticationOptions> AddApplicationCookie(this AuthenticationBuilder builder)
    {
        builder.AddCookie(IdentityConstants.ApplicationScheme, o =>
        {
            o.LoginPath = new PathString("/Account/Login");
            o.Events = new CookieAuthenticationEvents
            {
                OnValidatePrincipal = SecurityStampValidator.ValidatePrincipalAsync
            };
        });
        return new OptionsBuilder<CookieAuthenticationOptions>(builder.Services, IdentityConstants.ApplicationScheme);
    }

    /// <summary>
    /// Adds the identity cookie used for external logins.
    /// </summary>
    /// <param name="builder">The current <see cref="AuthenticationBuilder"/> instance.</param>
    /// <returns>The <see cref="OptionsBuilder{TOptions}"/> which can be used to configure the cookie authentication.</returns>
    public static OptionsBuilder<CookieAuthenticationOptions> AddExternalCookie(this AuthenticationBuilder builder)
    {
        builder.AddCookie(IdentityConstants.ExternalScheme, o =>
        {
            o.Cookie.Name = IdentityConstants.ExternalScheme;
            o.ExpireTimeSpan = TimeSpan.FromMinutes(5);
        });
        return new OptionsBuilder<CookieAuthenticationOptions>(builder.Services, IdentityConstants.ExternalScheme);
    }

    /// <summary>
    /// Adds the identity cookie used for two factor remember me.
    /// </summary>
    /// <param name="builder">The current <see cref="AuthenticationBuilder"/> instance.</param>
    /// <returns>The <see cref="OptionsBuilder{TOptions}"/> which can be used to configure the cookie authentication.</returns>
    public static OptionsBuilder<CookieAuthenticationOptions> AddTwoFactorRememberMeCookie(this AuthenticationBuilder builder)
    {
        builder.AddCookie(IdentityConstants.TwoFactorRememberMeScheme, o =>
        {
            o.Cookie.Name = IdentityConstants.TwoFactorRememberMeScheme;
            o.Events = new CookieAuthenticationEvents
            {
                OnValidatePrincipal = SecurityStampValidator.ValidateAsync<ITwoFactorSecurityStampValidator>
            };
        });
        return new OptionsBuilder<CookieAuthenticationOptions>(builder.Services, IdentityConstants.TwoFactorRememberMeScheme);
    }

    /// <summary>
    /// Adds the identity cookie used for two factor logins.
    /// </summary>
    /// <param name="builder">The current <see cref="AuthenticationBuilder"/> instance.</param>
    /// <returns>The <see cref="OptionsBuilder{TOptions}"/> which can be used to configure the cookie authentication.</returns>
    /// <remarks>
    /// This also registers the separate <c>Identity.Passkey</c> cookie used by passkey ceremonies.
    /// The passkey cookie inherits the two-factor cookie's data protection provider, session store,
    /// and cookie manager unless explicitly configured, but uses its own ticket data format with the
    /// passkey scheme's purpose.
    /// Scheme forwarding settings (<see cref="AuthenticationSchemeOptions.ForwardDefaultSelector"/>,
    /// <see cref="AuthenticationSchemeOptions.ForwardDefault"/>, and operation-specific <c>Forward*</c>
    /// properties) are not inherited so passkey state is not forwarded into two-factor target schemes.
    /// Applications that use scheme forwarding on <see cref="IdentityConstants.TwoFactorUserIdScheme"/>
    /// (for example, per-tenant cookie handlers) must register separate passkey target schemes and
    /// configure forwarding on <c>Identity.Passkey</c>.
    /// Register direct <c>Identity.Passkey</c> cookie configuration after this method or the Identity
    /// registration that calls it so it takes precedence over the inherited two-factor settings.
    /// Named and shared post-configuration callbacks registered for the two-factor cookie
    /// are replayed when deriving passkey settings. Dependency-aware post-configuration
    /// that targets only Identity.Passkey must still be registered for the passkey scheme
    /// explicitly. Applications with custom post-configurators should verify whether the
    /// logic is intended to apply to the two-factor scheme, the passkey scheme, or both.
    /// Applications that manually register <see cref="IdentityConstants.TwoFactorUserIdScheme"/> with
    /// <c>AddCookie</c> and use passkeys should replace that registration with this method and reapply
    /// their two-factor cookie settings using the returned options builder.
    /// Because this method registers two schemes, applications that previously relied on the two-factor
    /// cookie being the only scheme must configure an explicit default scheme for operations that
    /// do not specify a scheme. Applications with an existing explicit default should keep that default.
    /// </remarks>
    /// <example>
    /// To retain the two-factor cookie as the default in a standalone registration:
    /// <code>
    /// services.AddAuthentication(IdentityConstants.TwoFactorUserIdScheme)
    ///     .AddTwoFactorUserIdCookie();
    /// </code>
    /// To apply a dependency-aware post-configuration to both cookies:
    /// <code>
    /// foreach (var scheme in new[] { IdentityConstants.TwoFactorUserIdScheme, "Identity.Passkey" })
    /// {
    ///     services.AddOptions&lt;CookieAuthenticationOptions&gt;(scheme)
    ///         .PostConfigure&lt;TimeProvider&gt;((options, timeProvider) =>
    ///         {
    ///             options.TimeProvider = timeProvider;
    ///             options.ExpireTimeSpan = TimeSpan.FromMinutes(15);
    ///         });
    /// }
    /// </code>
    /// Custom post-configurators should likewise match both scheme names.
    /// </example>
    public static OptionsBuilder<CookieAuthenticationOptions> AddTwoFactorUserIdCookie(this AuthenticationBuilder builder)
    {
        builder.AddCookie(IdentityConstants.TwoFactorUserIdScheme, o =>
        {
            o.Cookie.Name = IdentityConstants.TwoFactorUserIdScheme;
            o.Events = new CookieAuthenticationEvents
            {
                OnRedirectToReturnUrl = _ => Task.CompletedTask
            };
            o.ExpireTimeSpan = TimeSpan.FromMinutes(5);
        });
        builder.AddPasskeyCookie();
        return new OptionsBuilder<CookieAuthenticationOptions>(builder.Services, IdentityConstants.TwoFactorUserIdScheme);
    }

    /// <summary>
    /// Adds the identity cookie used to store passkey ceremony state.
    /// </summary>
    /// <param name="builder">The current <see cref="AuthenticationBuilder"/> instance.</param>
    /// <returns>The <see cref="OptionsBuilder{TOptions}"/> which can be used to configure the cookie authentication.</returns>
    internal static OptionsBuilder<CookieAuthenticationOptions> AddPasskeyCookie(this AuthenticationBuilder builder)
    {
        builder.AddCookie(IdentityConstants.PasskeyScheme, o =>
        {
            o.Events = new CookieAuthenticationEvents
            {
                OnRedirectToReturnUrl = _ => Task.CompletedTask
            };
        });

        // Inherit before any direct or shared passkey configuration, including registrations made before Identity.
        return builder.Services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.PasskeyScheme)
            .Configure<IServiceProvider>((options, services) =>
            {
                var twoFactor = CreateTwoFactorOptions(services);

                options.ExpireTimeSpan = twoFactor.ExpireTimeSpan;
                options.SlidingExpiration = twoFactor.SlidingExpiration;
                options.TimeProvider ??= twoFactor.TimeProvider;
                options.DataProtectionProvider ??= twoFactor.DataProtectionProvider;
                options.SessionStore ??= twoFactor.SessionStore;
                options.CookieManager ??= twoFactor.CookieManager;

                options.Cookie = new PasskeyCookieBuilder(twoFactor.Cookie);
                options.Cookie.Name = twoFactor.Cookie.Name == IdentityConstants.TwoFactorUserIdScheme
                    ? IdentityConstants.PasskeyScheme
                    : twoFactor.Cookie.Name + ".Passkey";

                options.Cookie.Path = twoFactor.Cookie.Path;
                options.Cookie.Domain = twoFactor.Cookie.Domain;
                options.Cookie.HttpOnly = twoFactor.Cookie.HttpOnly;
                options.Cookie.SameSite = twoFactor.Cookie.SameSite;
                options.Cookie.SecurePolicy = twoFactor.Cookie.SecurePolicy;
                options.Cookie.IsEssential = twoFactor.Cookie.IsEssential;
                options.Cookie.MaxAge = twoFactor.Cookie.MaxAge;
                options.Cookie.Expiration = twoFactor.Cookie.Expiration;

                options.Cookie.Extensions.Clear();
                foreach (var extension in twoFactor.Cookie.Extensions)
                {
                    options.Cookie.Extensions.Add(extension);
                }
            });
    }
    // Replays only the two-factor scheme's named configuration, seeded from the current passkey options
    // so earlier shared ConfigureAll defaults are visible without re-running shared callbacks twice.
    private static CookieAuthenticationOptions CreateTwoFactorOptions(IServiceProvider services, CookieAuthenticationOptions passkeyOptions)
    {
        var name = IdentityConstants.TwoFactorUserIdScheme;
        var options = new CookieAuthenticationOptions
        {
            ExpireTimeSpan = passkeyOptions.ExpireTimeSpan,
            SlidingExpiration = passkeyOptions.SlidingExpiration,
            TimeProvider = passkeyOptions.TimeProvider,
            DataProtectionProvider = passkeyOptions.DataProtectionProvider,
            SessionStore = passkeyOptions.SessionStore,
            CookieManager = passkeyOptions.CookieManager,
        };
        options.Cookie.Path = passkeyOptions.Cookie.Path;
        options.Cookie.Domain = passkeyOptions.Cookie.Domain;
        options.Cookie.HttpOnly = passkeyOptions.Cookie.HttpOnly;
        options.Cookie.SameSite = passkeyOptions.Cookie.SameSite;
        options.Cookie.SecurePolicy = passkeyOptions.Cookie.SecurePolicy;
        options.Cookie.IsEssential = passkeyOptions.Cookie.IsEssential;
        options.Cookie.MaxAge = passkeyOptions.Cookie.MaxAge;
        options.Cookie.Expiration = passkeyOptions.Cookie.Expiration;
        foreach (var extension in passkeyOptions.Cookie.Extensions)
        {
            options.Cookie.Extensions.Add(extension);
        }
        foreach (var configure in services.GetServices<IConfigureOptions<CookieAuthenticationOptions>>())
        {
            if (configure is IConfigureNamedOptions<CookieAuthenticationOptions> named)
            {
                named.Configure(name, options);
            }
        }
        foreach (var postConfigure in services.GetServices<IPostConfigureOptions<CookieAuthenticationOptions>>())
        {
            if (postConfigure is PostConfigureCookieAuthenticationOptions ||
                postConfigure is PostConfigureOptions<CookieAuthenticationOptions> configured &&
                (configured.Name == null || configured.Name == name))
            {
                postConfigure.PostConfigure(name, options);
            }
        }
        return options;
    }

    private sealed class PasskeyCookieBuilder(CookieBuilder twoFactorCookie) : CookieBuilder
    {
        public override CookieOptions Build(HttpContext context, DateTimeOffset expiresFrom)
        {
            var options = base.Build(context, expiresFrom);
            // Preserve request-dependent paths (including empty string normalized to '/') without mutating the two-factor builder.
            options.Path = string.IsNullOrEmpty(Path) ? twoFactorCookie.Build(context, expiresFrom).Path : Path;
            return options;
        }
    }
}
