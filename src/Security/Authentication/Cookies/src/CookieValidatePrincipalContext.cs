// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Microsoft.AspNetCore.Authentication.Cookies;

/// <summary>
/// Context object passed to the CookieAuthenticationEvents ValidatePrincipal method.
/// </summary>
public class CookieValidatePrincipalContext : PrincipalContext<CookieAuthenticationOptions>
{
    /// <summary>
    /// Creates a new instance of the context object.
    /// </summary>
    /// <param name="context"></param>
    /// <param name="scheme"></param>
    /// <param name="ticket">Contains the initial values for identity and extra data</param>
    /// <param name="options"></param>
    public CookieValidatePrincipalContext(HttpContext context, AuthenticationScheme scheme, CookieAuthenticationOptions options, AuthenticationTicket ticket)
        : base(context, scheme, options, ticket?.Properties)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        Principal = ticket.Principal;
    }

    /// <summary>
    /// If true, the cookie will be renewed
    /// </summary>
    public bool ShouldRenew { get; set; }

    /// <summary>
    /// Gets or initializes a value that indicates whether sliding expiration has scheduled the cookie for renewal on the current request.
    /// </summary>
    /// <remarks>
    /// When sliding expiration renews a cookie (after <see cref="CookieAuthenticationEvents.CheckSlidingExpiration"/> runs),
    /// <see cref="CookieAuthenticationHandler"/> updates <see cref="AuthenticationProperties.IssuedUtc"/> to the current UTC timestamp
    /// when issuing the renewed cookie. Custom <see cref="CookieAuthenticationEvents.OnValidatePrincipal"/> implementations that enforce
    /// a periodic validation interval should persist a separate last-validated timestamp in <see cref="AuthenticationProperties.Items"/>
    /// (using <c>TryAdd</c> so subsequent sliding renewals do not overwrite it) whenever <see cref="SlidingExpirationRenewed"/> is
    /// <see langword="true"/> and periodic validation is not yet due (for example, under the default halfway check when
    /// <see cref="CookieAuthenticationOptions.ExpireTimeSpan"/> is less than twice the validation interval, or when a ticket's expiration
    /// or <see cref="CookieAuthenticationEvents.OnCheckSlidingExpiration"/> schedules an earlier renewal). When periodic validation
    /// succeeds, remove that entry and set <see cref="ShouldRenew"/> to <see langword="true"/> to advance the validation baseline.
    /// </remarks>
    /// <example>
    /// <code>
    /// options.Events.OnValidatePrincipal = async context =&gt;
    /// {
    ///     const string LastValidatedKey = ".lv";
    ///     var now = TimeProvider.System.GetUtcNow();
    ///     var lastValidated = context.Properties.Items.TryGetValue(LastValidatedKey, out var raw)
    ///         &amp;&amp; long.TryParse(raw, CultureInfo.InvariantCulture, out var seconds)
    ///             ? DateTimeOffset.FromUnixTimeSeconds(seconds)
    ///             : context.Properties.IssuedUtc;
    ///
    ///     if (lastValidated is null || now - lastValidated.Value &gt; validationInterval)
    ///     {
    ///         await RevalidatePrincipalAsync(context);
    ///         if (context.Principal is not null)
    ///         {
    ///             context.Properties.Items.Remove(LastValidatedKey);
    ///             context.ShouldRenew = true;
    ///         }
    ///     }
    ///     else if (context.SlidingExpirationRenewed &amp;&amp; context.Properties.IssuedUtc is { } issuedUtc)
    ///     {
    ///         context.Properties.Items.TryAdd(LastValidatedKey, issuedUtc.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
    ///     }
    /// };
    /// </code>
    /// </example>
    public bool SlidingExpirationRenewed { get; init; }

    /// <summary>
    /// Called to replace the claims principal. The supplied principal will replace the value of the
    /// Principal property, which determines the identity of the authenticated request.
    /// </summary>
    /// <param name="principal">The <see cref="ClaimsPrincipal"/> used as the replacement</param>
    public void ReplacePrincipal(ClaimsPrincipal principal) => Principal = principal;

    /// <summary>
    /// Called to reject the incoming principal. This may be done if the application has determined the
    /// account is no longer active, and the request should be treated as if it was anonymous.
    /// </summary>
    public void RejectPrincipal() => Principal = null;
}
