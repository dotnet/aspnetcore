// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

// Test sign-in (see TestSignInExtensions). The test adds a cookie with the user to its browser context. In apps that use
// authentication, a scheme that the infrastructure makes the default authenticate scheme builds the user's principal
// from the cookie, and authenticates requests without it with the app's own default scheme. Only authentication goes
// through it: challenges and forbids stay the app's.
internal static class TestSignIn
{
    public const string CookieName = "e2e-test-user";
    public const string SchemeName = "ComponentsTesting";

    // Writes the cookie's value: a user that the app resolves, or a user with its claims.
    public static string Serialize(string user)
        => Encode(writer => writer.WriteString("user", user));

    public static string Serialize(TestUser user)
        => Encode(writer =>
        {
            writer.WriteString("name", user.Name);
            writer.WriteStartArray("roles");
            foreach (var role in user.Roles)
            {
                writer.WriteStringValue(role);
            }

            writer.WriteEndArray();
            writer.WriteStartArray("claims");
            foreach (var claim in user.Claims)
            {
                writer.WriteStartObject();
                writer.WriteString("type", claim.Type);
                writer.WriteString("value", claim.Value);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        });

    private static string Encode(Action<Utf8JsonWriter> writeProperties)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writeProperties(writer);
            writer.WriteEndObject();
        }

        return Base64Url.EncodeToString(buffer.WrittenSpan);
    }

    // Reads the cookie's value: the user to resolve, or the principal of a user with its claims.
    public static bool TryDeserialize(string value, out string? user, out ClaimsPrincipal? principal)
    {
        user = null;
        principal = null;
        try
        {
            using var document = JsonDocument.Parse(Base64Url.DecodeFromChars(value));
            var root = document.RootElement;
            if (root.TryGetProperty("user", out var userElement))
            {
                user = userElement.GetString();
                return user is { Length: > 0 };
            }

            var name = root.GetProperty("name").GetString()!;
            var claims = new List<Claim> { new(ClaimTypes.Name, name) };
            var otherClaims = root.GetProperty("claims").EnumerateArray()
                .Select(claim => new Claim(claim.GetProperty("type").GetString()!, claim.GetProperty("value").GetString()!))
                .ToList();
            if (!otherClaims.Any(claim => claim.Type == ClaimTypes.NameIdentifier))
            {
                claims.Add(new(ClaimTypes.NameIdentifier, name));
            }

            claims.AddRange(root.GetProperty("roles").EnumerateArray().Select(role => new Claim(ClaimTypes.Role, role.GetString()!)));
            claims.AddRange(otherClaims);
            principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName, ClaimTypes.Name, ClaimTypes.Role));
            return true;
        }
        catch (Exception exception) when (exception is FormatException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }

    // Whether the app uses authentication, after it has registered its services.
    public static bool IsUsedBy(IServiceCollection services)
        => services.Any(descriptor => descriptor.ServiceType == typeof(IAuthenticationService));

    [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "The test infrastructure runs in apps that load the test assembly with a startup hook, which aren't trimmed.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "The test infrastructure runs in apps that load the test assembly with a startup hook, which aren't compiled ahead of time.")]
    public static void AddTo(IServiceCollection services)
    {
        services.AddSingleton<TestSignInState>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<AuthenticationOptions>, TestSignInSetup>());

        // A resolver that the test registered wins over the one for the app's ASP.NET Core Identity.
        if (services.FirstOrDefault(descriptor =>
                descriptor.ServiceType.IsConstructedGenericType &&
                descriptor.ServiceType.GetGenericTypeDefinition() == typeof(SignInManager<>)) is { } signInManager)
        {
            var userType = signInManager.ServiceType.GetGenericArguments()[0];
            services.TryAddScoped(typeof(ITestUserResolver), typeof(IdentityTestUserResolver<>).MakeGenericType(userType));
        }
    }
}

// The app's own default authenticate scheme, which the test scheme uses for requests without a signed-in test user.
internal sealed class TestSignInState
{
    public string? AppScheme { get; set; }
}

// Makes the test scheme the default authenticate scheme, after the app has configured its authentication.
internal sealed class TestSignInSetup(TestSignInState state) : IPostConfigureOptions<AuthenticationOptions>
{
    public void PostConfigure(string? name, AuthenticationOptions options)
    {
        if (name != Options.DefaultName || options.SchemeMap.ContainsKey(TestSignIn.SchemeName))
        {
            return;
        }

        // An app with one scheme can rely on it being the default for everything, which ends when the test scheme is a
        // second one. Make it explicit.
        if (options.DefaultScheme is null &&
            !(AppContext.TryGetSwitch("Microsoft.AspNetCore.Authentication.SuppressAutoDefaultScheme", out var suppressed) && suppressed) &&
            options.Schemes.Count() == 1)
        {
            options.DefaultScheme = options.Schemes.Single().Name;
        }

        state.AppScheme = options.DefaultAuthenticateScheme ?? options.DefaultScheme;
        options.DefaultAuthenticateScheme = TestSignIn.SchemeName;
        options.AddScheme<TestSignInHandler>(TestSignIn.SchemeName, displayName: null);
    }
}

internal sealed class TestSignInHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    TestSignInState state)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Cookies.TryGetValue(TestSignIn.CookieName, out var value))
        {
            return state.AppScheme is { } appScheme
                ? await Context.AuthenticateAsync(appScheme)
                : AuthenticateResult.NoResult();
        }

        if (!TestSignIn.TryDeserialize(value, out var user, out var principal))
        {
            return Fail($"The '{TestSignIn.CookieName}' cookie isn't one that the test sign-in wrote.");
        }

        if (user is not null)
        {
            if (Context.RequestServices.GetService<ITestUserResolver>() is not { } resolver)
            {
                return Fail(
                    $"The test signed in as '{user}', but the app has neither ASP.NET Core Identity nor an {nameof(ITestUserResolver)} " +
                    $"to find the user. Sign in with a {nameof(TestUser)} for a user that only has claims, or register an " +
                    $"{nameof(ITestUserResolver)} in the app's test services.");
            }

            principal = await resolver.ResolveUserAsync(user, Context);
            if (principal is null)
            {
                return Fail($"The test signed in as '{user}', which the app doesn't know. Create the user before the test signs in.");
            }
        }

        return AuthenticateResult.Success(new AuthenticationTicket(principal!, Scheme.Name));
    }

    // Logs an error, which fails the test (see ServerLog), and leaves the request anonymous.
    private AuthenticateResult Fail(string message)
    {
        Logger.LogError("{Message}", message);
        return AuthenticateResult.Fail(message);
    }
}

// Finds a user of the app's ASP.NET Core Identity by ID, user name, or email, and builds the principal as a sign-in does.
internal sealed class IdentityTestUserResolver<TUser>(SignInManager<TUser> signInManager) : ITestUserResolver
    where TUser : class
{
    public async Task<ClaimsPrincipal?> ResolveUserAsync(string user, HttpContext httpContext)
    {
        var users = signInManager.UserManager;
        var found = await users.FindByNameAsync(user)
            ?? (users.SupportsUserEmail ? await users.FindByEmailAsync(user) : null)
            ?? await FindByIdAsync(users, user);
        return found is null ? null : await signInManager.CreateUserPrincipalAsync(found);
    }

    // A store whose user IDs aren't strings throws when the value isn't an ID of that type.
    private static async Task<TUser?> FindByIdAsync(UserManager<TUser> users, string user)
    {
        try
        {
            return await users.FindByIdAsync(user);
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or NotSupportedException or InvalidCastException)
        {
            return null;
        }
    }
}
