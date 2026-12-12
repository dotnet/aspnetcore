// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Identity;

namespace TestApp.Services;

public sealed class TestAppUser
{
    public required string Id { get; init; }

    public required string UserName { get; init; }

    public required string Email { get; init; }
}

// The app's users, for tests of the test sign-in with ASP.NET Core Identity.
public sealed class InMemoryUserStore : IUserEmailStore<TestAppUser>
{
    private static readonly TestAppUser[] Users =
    [
        new() { Id = "1", UserName = "alice", Email = "alice@contoso.com" },
    ];

    public Task<TestAppUser?> FindByIdAsync(string userId, CancellationToken cancellationToken)
        => Task.FromResult(Users.FirstOrDefault(user => user.Id == userId));

    public Task<TestAppUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken)
        => Task.FromResult(Users.FirstOrDefault(user => string.Equals(user.UserName, normalizedUserName, StringComparison.OrdinalIgnoreCase)));

    public Task<TestAppUser?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken)
        => Task.FromResult(Users.FirstOrDefault(user => string.Equals(user.Email, normalizedEmail, StringComparison.OrdinalIgnoreCase)));

    public Task<string> GetUserIdAsync(TestAppUser user, CancellationToken cancellationToken) => Task.FromResult(user.Id);

    public Task<string?> GetUserNameAsync(TestAppUser user, CancellationToken cancellationToken) => Task.FromResult<string?>(user.UserName);

    public Task<string?> GetNormalizedUserNameAsync(TestAppUser user, CancellationToken cancellationToken)
        => Task.FromResult<string?>(user.UserName.ToUpperInvariant());

    public Task<string?> GetEmailAsync(TestAppUser user, CancellationToken cancellationToken) => Task.FromResult<string?>(user.Email);

    public Task<bool> GetEmailConfirmedAsync(TestAppUser user, CancellationToken cancellationToken) => Task.FromResult(true);

    public Task<string?> GetNormalizedEmailAsync(TestAppUser user, CancellationToken cancellationToken)
        => Task.FromResult<string?>(user.Email.ToUpperInvariant());

    public Task SetUserNameAsync(TestAppUser user, string? userName, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task SetNormalizedUserNameAsync(TestAppUser user, string? normalizedName, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task SetEmailAsync(TestAppUser user, string? email, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task SetEmailConfirmedAsync(TestAppUser user, bool confirmed, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task SetNormalizedEmailAsync(TestAppUser user, string? normalizedEmail, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<IdentityResult> CreateAsync(TestAppUser user, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IdentityResult> UpdateAsync(TestAppUser user, CancellationToken cancellationToken) => Task.FromResult(IdentityResult.Success);

    public Task<IdentityResult> DeleteAsync(TestAppUser user, CancellationToken cancellationToken) => throw new NotSupportedException();

    public void Dispose()
    {
    }
}
