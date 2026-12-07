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
        builder.AddCookie(IdentityConstants.PasskeyScheme);

        // Inherit before any direct passkey configuration registered before Identity, while staying after earlier ConfigureAll defaults.
        var passkeyConfigureDescriptor = ServiceDescriptor.Singleton<IConfigureOptions<CookieAuthenticationOptions>>(
            services => new PasskeyCookieConfigureOptions(services));
        var insertIndex = -1;
        for (var i = 0; i < builder.Services.Count; i++)
        {
            var descriptor = builder.Services[i];
            if (descriptor.ServiceType == typeof(IConfigureOptions<CookieAuthenticationOptions>) &&
                descriptor.ImplementationInstance is ConfigureNamedOptions<CookieAuthenticationOptions> named &&
                named.Name == IdentityConstants.PasskeyScheme)
            {
                insertIndex = i;
                break;
            }
        }
        if (insertIndex >= 0)
        {
            builder.Services.Insert(insertIndex, passkeyConfigureDescriptor);
        }
        else
        {
            builder.Services.Add(passkeyConfigureDescriptor);
        }
        // Re-apply named TwoFactorUserIdScheme PostConfigure callbacks after any PostConfigureAll registered
        // before them, so that PostConfigureAll does not overwrite named TwoFactorUserIdScheme settings on PasskeyScheme.
        builder.Services.AddSingleton<IPostConfigureOptions<CookieAuthenticationOptions>>(
            services => new PasskeyCookiePostConfigureOptions(services));
        return new OptionsBuilder<CookieAuthenticationOptions>(builder.Services, IdentityConstants.PasskeyScheme);
    }

    // Replays the two-factor scheme's configuration, skipping shared ConfigureAll callbacks registered
    // after passkey inheritance and all shared PostConfigureAll callbacks so they run only once on passkey options.
    private static CookieAuthenticationOptions CreateTwoFactorOptions(
        IServiceProvider services,
        IConfigureOptions<CookieAuthenticationOptions> passkeyConfigure)
    {
        var name = IdentityConstants.TwoFactorUserIdScheme;
        var options = new CookieAuthenticationOptions();
        var seenPasskeyConfigure = false;
        var hasNamedTwoFactorPostConfigure = false;
        foreach (var postConfigure in services.GetServices<IPostConfigureOptions<CookieAuthenticationOptions>>())
        {
            if (postConfigure is PostConfigureOptions<CookieAuthenticationOptions> { Name: var postName } &&
                postName == name)
            {
                hasNamedTwoFactorPostConfigure = true;
                break;
            }
        }
        foreach (var configure in services.GetServices<IConfigureOptions<CookieAuthenticationOptions>>())
        {
            if (ReferenceEquals(configure, passkeyConfigure))
            {
                seenPasskeyConfigure = true;
                continue;
            }

            if (configure is IConfigureNamedOptions<CookieAuthenticationOptions> named)
            {
                // Skip ConfigureAll callbacks registered after passkey inheritance unless a named two-factor
                // PostConfigure depends on them (in which case they must run before the PostConfigure).
                if (seenPasskeyConfigure &&
                    !hasNamedTwoFactorPostConfigure &&
                    configure is ConfigureNamedOptions<CookieAuthenticationOptions> { Name: null })
                {
                    continue;
                }

                named.Configure(name, options);
            }
        }
        foreach (var postConfigure in services.GetServices<IPostConfigureOptions<CookieAuthenticationOptions>>())
        {
            if (postConfigure is PostConfigureCookieAuthenticationOptions ||
                postConfigure is PostConfigureOptions<CookieAuthenticationOptions> configured &&
                configured.Name == name)
            {
                postConfigure.PostConfigure(name, options);
            }
        }
        return options;
    }
    private sealed class PasskeyCookiePostConfigureOptions(IServiceProvider services) : IPostConfigureOptions<CookieAuthenticationOptions>
    {
        public void PostConfigure(string? name, CookieAuthenticationOptions options)
        {
            if (name != IdentityConstants.PasskeyScheme)
            {
                return;
            }

            var twoFactorName = IdentityConstants.TwoFactorUserIdScheme;
            foreach (var postConfigure in services.GetServices<IPostConfigureOptions<CookieAuthenticationOptions>>())
            {
                if (ReferenceEquals(postConfigure, this))
                {
                    continue;
                }

                if (postConfigure is PostConfigureOptions<CookieAuthenticationOptions> configured &&
                    configured.Name == twoFactorName)
                {
                    postConfigure.PostConfigure(twoFactorName, options);
                }
            }
        }
    }
    private sealed class PasskeyCookieConfigureOptions(IServiceProvider services) : IConfigureNamedOptions<CookieAuthenticationOptions>
    {
        public void Configure(string? name, CookieAuthenticationOptions options)
        {
            if (name != IdentityConstants.PasskeyScheme)
            {
                return;
            }

            var twoFactor = CreateTwoFactorOptions(services, this);

            options.Events = new CookieAuthenticationEvents
            {
                OnRedirectToReturnUrl = _ => Task.CompletedTask
            };
            options.ExpireTimeSpan = twoFactor.ExpireTimeSpan;
            options.SlidingExpiration = twoFactor.SlidingExpiration;
            options.TimeProvider = twoFactor.TimeProvider;
            options.DataProtectionProvider = twoFactor.DataProtectionProvider;
            options.SessionStore = twoFactor.SessionStore;
            options.CookieManager = twoFactor.CookieManager;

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
        }

        public void Configure(CookieAuthenticationOptions options) => Configure(Options.DefaultName, options);
    }

    private sealed class PasskeyCookieBuilder(CookieBuilder twoFactorCookie) : CookieBuilder
    {
        public override CookieOptions Build(HttpContext context, DateTimeOffset expiresFrom)
        {
            var options = base.Build(context, expiresFrom);
            // Preserve request-dependent paths when Path is unset, and normalize an explicit empty ("") override to '/'.
            options.Path = Path switch
            {
                null => twoFactorCookie.Build(context, expiresFrom).Path,
                "" => "/",
                _ => Path,
            };
            return options;
        }
    }
}
