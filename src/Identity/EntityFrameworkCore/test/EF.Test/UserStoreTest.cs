// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Data.Common;
using System.Globalization;
using System.Linq.Expressions;
using Microsoft.AspNetCore.Identity.Test;
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.DotNet.RemoteExecutor;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Identity.EntityFrameworkCore.Test;

public class UserStoreTest : IdentitySpecificationTestBase<IdentityUser, IdentityRole>, IClassFixture<ScratchDatabaseFixture>
{
    private readonly ScratchDatabaseFixture _fixture;

    public UserStoreTest(ScratchDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    public class UserStoreTestDbContext : IdentityDbContext
    {
        public UserStoreTestDbContext(DbContextOptions<UserStoreTestDbContext> options) : base(options)
        { }
    }

    public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
        { }
    }

    [ConditionalFact]
    public void CanCreateUserUsingEF()
    {
        using (var db = CreateContext())
        {
            var guid = Guid.NewGuid().ToString();
            db.Users.Add(new IdentityUser { Id = guid, UserName = guid });
            db.SaveChanges();
            Assert.True(db.Users.Any(u => u.UserName == guid));
            Assert.NotNull(db.Users.FirstOrDefault(u => u.UserName == guid));
        }
    }

    private UserStoreTestDbContext CreateContext()
    {
        var db = DbUtil.Create<UserStoreTestDbContext>(_fixture.Connection);
        db.Database.EnsureCreated();
        return db;
    }

    protected override object CreateTestContext()
    {
        return CreateContext();
    }

    protected override void AddUserStore(IServiceCollection services, object context = null)
    {
        services.AddSingleton<IUserStore<IdentityUser>>(new UserStore<IdentityUser, IdentityRole, UserStoreTestDbContext>((UserStoreTestDbContext)context));
    }

    protected override void AddRoleStore(IServiceCollection services, object context = null)
    {
        services.AddSingleton<IRoleStore<IdentityRole>>(new RoleStore<IdentityRole, UserStoreTestDbContext>((UserStoreTestDbContext)context));
    }

    [Fact]
    public async Task SqlUserStoreMethodsThrowWhenDisposedTest()
    {
        var store = new UserStore(new UserStoreTestDbContext(new DbContextOptionsBuilder<UserStoreTestDbContext>().Options));
        store.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.AddClaimsAsync(null, null));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.AddLoginAsync(null, null));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.AddToRoleAsync(null, null));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.GetClaimsAsync(null));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.GetLoginsAsync(null));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.GetRolesAsync(null));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.IsInRoleAsync(null, null));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.RemoveClaimsAsync(null, null));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.RemoveLoginAsync(null, null, null));
        await Assert.ThrowsAsync<ObjectDisposedException>(
            async () => await store.RemoveFromRoleAsync(null, null));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.RemoveClaimsAsync(null, null));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.ReplaceClaimAsync(null, null, null));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.FindByLoginAsync(null, null));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.FindByIdAsync(null));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.FindByNameAsync(null));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.CreateAsync(null));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.UpdateAsync(null));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.DeleteAsync(null));
        await Assert.ThrowsAsync<ObjectDisposedException>(
            async () => await store.SetEmailConfirmedAsync(null, true));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.GetEmailConfirmedAsync(null));
        await Assert.ThrowsAsync<ObjectDisposedException>(
            async () => await store.SetPhoneNumberConfirmedAsync(null, true));
        await Assert.ThrowsAsync<ObjectDisposedException>(
            async () => await store.GetPhoneNumberConfirmedAsync(null));
    }

    [Fact]
    public async Task UserStorePublicNullCheckTest()
    {
        Assert.Throws<ArgumentNullException>("context", () => new UserStore(null));
        var store = new UserStore(new UserStoreTestDbContext(new DbContextOptionsBuilder<UserStoreTestDbContext>().Options));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.GetUserIdAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.GetUserNameAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.SetUserNameAsync(null, null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.CreateAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.UpdateAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.DeleteAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.AddClaimsAsync(null, null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.ReplaceClaimAsync(null, null, null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.RemoveClaimsAsync(null, null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.GetClaimsAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.GetLoginsAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.GetRolesAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.AddLoginAsync(null, null));
        await
            Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.RemoveLoginAsync(null, null, null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.AddToRoleAsync(null, null));
        await
            Assert.ThrowsAsync<ArgumentNullException>("user",
                async () => await store.RemoveFromRoleAsync(null, null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.IsInRoleAsync(null, null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.GetPasswordHashAsync(null));
        await
            Assert.ThrowsAsync<ArgumentNullException>("user",
                async () => await store.SetPasswordHashAsync(null, null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.GetSecurityStampAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user",
            async () => await store.SetSecurityStampAsync(null, null));
        await Assert.ThrowsAsync<ArgumentNullException>("login", async () => await store.AddLoginAsync(new IdentityUser("fake"), null));
        await Assert.ThrowsAsync<ArgumentNullException>("claims",
            async () => await store.AddClaimsAsync(new IdentityUser("fake"), null));
        await Assert.ThrowsAsync<ArgumentNullException>("claims",
            async () => await store.RemoveClaimsAsync(new IdentityUser("fake"), null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.GetEmailConfirmedAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user",
            async () => await store.SetEmailConfirmedAsync(null, true));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.GetEmailAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.SetEmailAsync(null, null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.GetPhoneNumberAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.SetPhoneNumberAsync(null, null));
        await Assert.ThrowsAsync<ArgumentNullException>("user",
            async () => await store.GetPhoneNumberConfirmedAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user",
            async () => await store.SetPhoneNumberConfirmedAsync(null, true));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.GetTwoFactorEnabledAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user",
            async () => await store.SetTwoFactorEnabledAsync(null, true));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.RedeemCodeAsync(user: null, code: "fake", default));
        await Assert.ThrowsAsync<ArgumentNullException>("code", async () => await store.RedeemCodeAsync(new IdentityUser("fake"), code: null, default));
        await Assert.ThrowsAsync<ArgumentException>("code", async () => await store.RedeemCodeAsync(new IdentityUser("fake"), code: "", default));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.GetAccessFailedCountAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.GetLockoutEnabledAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.SetLockoutEnabledAsync(null, false));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.GetLockoutEndDateAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.SetLockoutEndDateAsync(null, new DateTimeOffset()));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.ResetAccessFailedCountAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("user", async () => await store.IncrementAccessFailedCountAsync(null));
        await Assert.ThrowsAsync<ArgumentNullException>("normalizedRoleName", async () => await store.AddToRoleAsync(new IdentityUser("fake"), null));
        await Assert.ThrowsAsync<ArgumentNullException>("normalizedRoleName", async () => await store.RemoveFromRoleAsync(new IdentityUser("fake"), null));
        await Assert.ThrowsAsync<ArgumentNullException>("normalizedRoleName", async () => await store.IsInRoleAsync(new IdentityUser("fake"), null));
        await Assert.ThrowsAsync<ArgumentException>("normalizedRoleName", async () => await store.AddToRoleAsync(new IdentityUser("fake"), ""));
        await Assert.ThrowsAsync<ArgumentException>("normalizedRoleName", async () => await store.RemoveFromRoleAsync(new IdentityUser("fake"), ""));
        await Assert.ThrowsAsync<ArgumentException>("normalizedRoleName", async () => await store.IsInRoleAsync(new IdentityUser("fake"), ""));
    }

    [ConditionalFact]
    public async Task CanCreateUsingManager()
    {
        var manager = CreateManager();
        var guid = Guid.NewGuid().ToString();
        var user = new IdentityUser { UserName = "New" + guid };
        IdentityResultAssert.IsSuccess(await manager.CreateAsync(user));
        IdentityResultAssert.IsSuccess(await manager.DeleteAsync(user));
    }

    [ConditionalFact]
    public async Task TwoUsersSamePasswordDifferentHash()
    {
        var manager = CreateManager();
        var userA = new IdentityUser(Guid.NewGuid().ToString());
        IdentityResultAssert.IsSuccess(await manager.CreateAsync(userA, "password"));
        var userB = new IdentityUser(Guid.NewGuid().ToString());
        IdentityResultAssert.IsSuccess(await manager.CreateAsync(userB, "password"));

        Assert.NotEqual(userA.PasswordHash, userB.PasswordHash);
    }

    [ConditionalFact]
    public async Task FindByEmailThrowsWithTwoUsersWithSameEmail()
    {
        var manager = CreateManager();
        var userA = new IdentityUser(Guid.NewGuid().ToString());
        userA.Email = "dupe@dupe.com";
        IdentityResultAssert.IsSuccess(await manager.CreateAsync(userA, "password"));
        var userB = new IdentityUser(Guid.NewGuid().ToString());
        userB.Email = "dupe@dupe.com";
        IdentityResultAssert.IsSuccess(await manager.CreateAsync(userB, "password"));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await manager.FindByEmailAsync("dupe@dupe.com"));
    }

    [ConditionalFact]
    public async Task AddUserToUnknownRoleFails()
    {
        var manager = CreateManager();
        var u = CreateTestUser();
        IdentityResultAssert.IsSuccess(await manager.CreateAsync(u));
        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await manager.AddToRoleAsync(u, "bogus"));
    }

    [ConditionalFact]
    public async Task ConcurrentUpdatesWillFail()
    {
        var options = new DbContextOptionsBuilder<UserStoreTestDbContext>().UseSqlite($"Data Source=D{Guid.NewGuid()}.db").Options;
        var user = CreateTestUser();
        using (var db = new UserStoreTestDbContext(options))
        {
            db.Database.EnsureCreated();

            var manager = CreateManager(db);
            IdentityResultAssert.IsSuccess(await manager.CreateAsync(user));
        }
        using (var db = new UserStoreTestDbContext(options))
        using (var db2 = new UserStoreTestDbContext(options))
        {
            var manager1 = CreateManager(db);
            var manager2 = CreateManager(db2);
            var user1 = await manager1.FindByIdAsync(user.Id);
            var user2 = await manager2.FindByIdAsync(user.Id);
            Assert.NotNull(user1);
            Assert.NotNull(user2);
            Assert.NotSame(user1, user2);
            user1.UserName = Guid.NewGuid().ToString();
            user2.UserName = Guid.NewGuid().ToString();
            IdentityResultAssert.IsSuccess(await manager1.UpdateAsync(user1));
            IdentityResultAssert.IsFailure(await manager2.UpdateAsync(user2), new IdentityErrorDescriber().ConcurrencyFailure());

            db.Database.EnsureDeleted();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentPasskeyRegistrationsDoNotExceedLimit(bool useUserOnlyStore)
    {
        const int maxPasskeyCount = 10;

        using var db = CreateContext();
        using var manager1 = CreatePasskeyManager(db, useUserOnlyStore);
        var user = CreateTestUser();
        IdentityResultAssert.IsSuccess(await manager1.CreateAsync(user));

        for (var i = 0; i < maxPasskeyCount - 1; i++)
        {
            IdentityResultAssert.IsSuccess(await manager1.AddOrUpdatePasskeyAsync(user, CreatePasskey()));
        }

        using var db2 = CreateContext();
        using var manager2 = CreatePasskeyManager(db2, useUserOnlyStore);
        var user1 = await manager1.FindByIdAsync(user.Id);
        var user2 = await manager2.FindByIdAsync(user.Id);
        Assert.NotNull(user1);
        Assert.NotNull(user2);
        Assert.Equal(maxPasskeyCount - 1, (await manager1.GetPasskeysAsync(user1)).Count);
        Assert.Equal(maxPasskeyCount - 1, (await manager2.GetPasskeysAsync(user2)).Count);

        IdentityResultAssert.IsSuccess(await manager1.AddOrUpdatePasskeyAsync(user1, CreatePasskey()));

        var rejectedPasskey = CreatePasskey();
        IdentityResultAssert.IsFailure(
            await manager2.AddOrUpdatePasskeyAsync(user2, rejectedPasskey),
            new IdentityErrorDescriber().ConcurrencyFailure());

        using var verificationContext = CreateContext();
        Assert.Equal(maxPasskeyCount, await verificationContext.UserPasskeys.CountAsync(p => p.UserId == user.Id));
        Assert.False(await verificationContext.UserPasskeys.AnyAsync(p => p.CredentialId.SequenceEqual(rejectedPasskey.CredentialId)));

        static UserPasskeyInfo CreatePasskey()
        {
            return new UserPasskeyInfo(
                Guid.NewGuid().ToByteArray(),
                publicKey: [1, 2, 3, 4],
                DateTimeOffset.UtcNow,
                signCount: 0,
                transports: ["internal"],
                isUserVerified: true,
                isBackupEligible: true,
                isBackedUp: false,
                attestationObject: [5, 6, 7],
                clientDataJson: [8, 9]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetPasskeysDoesNotReadLargeAttestationOrClientData(bool useUserOnlyStore)
    {
        const int largeBlobSize = 64 * 1024;
        using var db = CreateContext();
        using var manager = CreatePasskeyManager(db, useUserOnlyStore);
        var user = CreateTestUser();
        IdentityResultAssert.IsSuccess(await manager.CreateAsync(user));

        var passkey = new UserPasskeyInfo(
            Guid.NewGuid().ToByteArray(),
            publicKey: [1, 2, 3, 4],
            DateTimeOffset.UtcNow,
            signCount: 0,
            transports: ["internal"],
            isUserVerified: true,
            isBackupEligible: true,
            isBackedUp: false,
            attestationObject: new byte[largeBlobSize],
            clientDataJson: new byte[largeBlobSize])
        {
            Name = "Personal passkey",
            Aaguid = Guid.NewGuid().ToByteArray(),
        };
        IdentityResultAssert.IsSuccess(await manager.AddOrUpdatePasskeyAsync(user, passkey));
        var storedPasskey = await db.Set<IdentityUserPasskey<string>>().SingleAsync(p => p.CredentialId == passkey.CredentialId);
        storedPasskey.Data.Aaguid = passkey.Aaguid;
        await db.SaveChangesAsync();

        using var fullContext = CreateContext();
        using var fullManager = CreatePasskeyManager(fullContext, useUserOnlyStore);
        var fullPasskey = await fullManager.GetPasskeyAsync(user, passkey.CredentialId);
        Assert.NotNull(fullPasskey);
        Assert.True(fullPasskey.AttestationObject.Length >= largeBlobSize);
        Assert.True(fullPasskey.ClientDataJson.Length >= largeBlobSize);

        var interceptor = new PasskeyListCommandInterceptor();
        var services = new ServiceCollection();
        services.AddDbContext<UserStoreTestDbContext>(options => options.AddInterceptors(interceptor));
        using var listingContext = DbUtil.Create<UserStoreTestDbContext>(_fixture.Connection, services);
        using var listingManager = CreatePasskeyManager(listingContext, useUserOnlyStore);

        var listedPasskey = Assert.Single(await listingManager.GetPasskeysAsync(user));

        Assert.Equal(passkey.CredentialId, listedPasskey.CredentialId);
        Assert.Equal(passkey.PublicKey, listedPasskey.PublicKey);
        Assert.Equal(passkey.Name, listedPasskey.Name);
        Assert.Equal(passkey.Aaguid, listedPasskey.Aaguid);
        Assert.Equal(passkey.CreatedAt, listedPasskey.CreatedAt);
        Assert.Equal(passkey.SignCount, listedPasskey.SignCount);
        Assert.Equal(passkey.Transports, listedPasskey.Transports);
        Assert.Equal(passkey.IsUserVerified, listedPasskey.IsUserVerified);
        Assert.Equal(passkey.IsBackupEligible, listedPasskey.IsBackupEligible);
        Assert.Equal(passkey.IsBackedUp, listedPasskey.IsBackedUp);
        Assert.Throws<InvalidOperationException>(() => listedPasskey.AttestationObject);
        Assert.Throws<InvalidOperationException>(() => listedPasskey.ClientDataJson);
        Assert.True(interceptor.Executed);
    }

    [ConditionalTheory]
    [RemoteExecutionSupported]
    [InlineData(false)]
    [InlineData(true)]
    public void GetPasskeysPopulatesFullInfoWhenCompatibilitySwitchIsTrue(bool useUserOnlyStore)
    {
        var options = new RemoteInvokeOptions();
        options.RuntimeConfigurationOptions.Add("Microsoft.AspNetCore.Identity.InsecurePopulateFullPasskeyInfo", true.ToString());

        using var remoteHandle = RemoteExecutor.Invoke(static async storeKind =>
        {
            using var fixture = new ScratchDatabaseFixture();
            var test = new UserStoreTest(fixture);
            using var db = test.CreateContext();
            using var manager = test.CreatePasskeyManager(db, bool.Parse(storeKind));
            var user = test.CreateTestUser();
            IdentityResultAssert.IsSuccess(await manager.CreateAsync(user));
            var passkey = new UserPasskeyInfo(
                Guid.NewGuid().ToByteArray(),
                publicKey: [1, 2, 3, 4],
                DateTimeOffset.UtcNow,
                signCount: 3,
                transports: ["internal"],
                isUserVerified: true,
                isBackupEligible: true,
                isBackedUp: false,
                attestationObject: [5, 6, 7],
                clientDataJson: [8, 9, 10])
            {
                Name = "Full passkey",
                Aaguid = Guid.NewGuid().ToByteArray(),
            };
            IdentityResultAssert.IsSuccess(await manager.AddOrUpdatePasskeyAsync(user, passkey));
            var storedPasskey = await db.Set<IdentityUserPasskey<string>>().SingleAsync(p => p.CredentialId == passkey.CredentialId);
            storedPasskey.Data.Aaguid = passkey.Aaguid;
            await db.SaveChangesAsync();

            using var listingContext = test.CreateContext();
            using var listingManager = test.CreatePasskeyManager(listingContext, bool.Parse(storeKind));
            var listed = Assert.Single(await listingManager.GetPasskeysAsync(user));
            Assert.Equal(passkey.CredentialId, listed.CredentialId);
            Assert.Equal(passkey.PublicKey, listed.PublicKey);
            Assert.Equal(passkey.AttestationObject, listed.AttestationObject);
            Assert.Equal(passkey.ClientDataJson, listed.ClientDataJson);
            Assert.Equal(passkey.Name, listed.Name);
            Assert.Equal(passkey.Aaguid, listed.Aaguid);
        }, useUserOnlyStore.ToString(), options);
    }

    private UserManager<IdentityUser> CreatePasskeyManager(UserStoreTestDbContext context, bool useUserOnlyStore)
    {
        return CreateManager(context, configureServices: services =>
        {
            if (useUserOnlyStore)
            {
                services.AddSingleton<IUserStore<IdentityUser>>(new UserOnlyStore<IdentityUser, UserStoreTestDbContext>(context));
            }
        });
    }

    private sealed class PasskeyListCommandInterceptor : DbCommandInterceptor
    {
        public bool Executed { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            Executed = true;
            var columns = Enumerable.Range(0, result.FieldCount).Select(result.GetName).ToArray();
            Assert.DoesNotContain(nameof(IdentityUserPasskey<string>.Data), columns);
            Assert.DoesNotContain(columns, column => column.Contains(nameof(IdentityPasskeyData.AttestationObject), StringComparison.Ordinal));
            Assert.DoesNotContain(columns, column => column.Contains(nameof(IdentityPasskeyData.ClientDataJson), StringComparison.Ordinal));

            return ValueTask.FromResult(result);
        }
    }

    [ConditionalFact]
    public async Task ConcurrentUpdatesWillFailWithDetachedUser()
    {
        var options = new DbContextOptionsBuilder<UserStoreTestDbContext>().UseSqlite($"Data Source=D{Guid.NewGuid()}.db").Options;
        var user = CreateTestUser();
        using (var db = new UserStoreTestDbContext(options))
        {
            db.Database.EnsureCreated();

            var manager = CreateManager(db);
            IdentityResultAssert.IsSuccess(await manager.CreateAsync(user));
        }
        using (var db = new UserStoreTestDbContext(options))
        using (var db2 = new UserStoreTestDbContext(options))
        {
            var manager1 = CreateManager(db);
            var manager2 = CreateManager(db2);
            var user2 = await manager2.FindByIdAsync(user.Id);
            Assert.NotNull(user2);
            Assert.NotSame(user, user2);
            user.UserName = Guid.NewGuid().ToString();
            user2.UserName = Guid.NewGuid().ToString();
            IdentityResultAssert.IsSuccess(await manager1.UpdateAsync(user));
            IdentityResultAssert.IsFailure(await manager2.UpdateAsync(user2), new IdentityErrorDescriber().ConcurrencyFailure());

            db.Database.EnsureDeleted();
        }
    }

    [ConditionalFact]
    public async Task DeleteAModifiedUserWillFail()
    {
        var options = new DbContextOptionsBuilder<UserStoreTestDbContext>().UseSqlite($"Data Source=D{Guid.NewGuid()}.db").Options;
        var user = CreateTestUser();
        using (var db = new UserStoreTestDbContext(options))
        {
            db.Database.EnsureCreated();

            var manager = CreateManager(db);
            IdentityResultAssert.IsSuccess(await manager.CreateAsync(user));
        }
        using (var db = new UserStoreTestDbContext(options))
        using (var db2 = new UserStoreTestDbContext(options))
        {
            var manager1 = CreateManager(db);
            var manager2 = CreateManager(db2);
            var user1 = await manager1.FindByIdAsync(user.Id);
            var user2 = await manager2.FindByIdAsync(user.Id);
            Assert.NotNull(user1);
            Assert.NotNull(user2);
            Assert.NotSame(user1, user2);
            user1.UserName = Guid.NewGuid().ToString();
            IdentityResultAssert.IsSuccess(await manager1.UpdateAsync(user1));
            IdentityResultAssert.IsFailure(await manager2.DeleteAsync(user2), new IdentityErrorDescriber().ConcurrencyFailure());

            db.Database.EnsureDeleted();
        }
    }

    [ConditionalFact]
    public async Task ConcurrentRoleUpdatesWillFail()
    {
        var options = new DbContextOptionsBuilder<UserStoreTestDbContext>().UseSqlite($"Data Source=D{Guid.NewGuid()}.db").Options;
        var role = new IdentityRole(Guid.NewGuid().ToString());
        using (var db = new UserStoreTestDbContext(options))
        {
            db.Database.EnsureCreated();

            var manager = CreateRoleManager(db);
            IdentityResultAssert.IsSuccess(await manager.CreateAsync(role));
        }
        using (var db = new UserStoreTestDbContext(options))
        using (var db2 = new UserStoreTestDbContext(options))
        {
            var manager1 = CreateRoleManager(db);
            var manager2 = CreateRoleManager(db2);
            var role1 = await manager1.FindByIdAsync(role.Id);
            var role2 = await manager2.FindByIdAsync(role.Id);
            Assert.NotNull(role1);
            Assert.NotNull(role2);
            Assert.NotSame(role1, role2);
            role1.Name = Guid.NewGuid().ToString();
            role2.Name = Guid.NewGuid().ToString();
            IdentityResultAssert.IsSuccess(await manager1.UpdateAsync(role1));
            IdentityResultAssert.IsFailure(await manager2.UpdateAsync(role2), new IdentityErrorDescriber().ConcurrencyFailure());

            db.Database.EnsureDeleted();
        }
    }

    [ConditionalFact]
    public async Task ConcurrentRoleUpdatesWillFailWithDetachedRole()
    {
        var options = new DbContextOptionsBuilder<UserStoreTestDbContext>().UseSqlite($"Data Source=D{Guid.NewGuid()}.db").Options;
        var role = new IdentityRole(Guid.NewGuid().ToString());
        using (var db = new UserStoreTestDbContext(options))
        {
            db.Database.EnsureCreated();

            var manager = CreateRoleManager(db);
            IdentityResultAssert.IsSuccess(await manager.CreateAsync(role));
        }
        using (var db = new UserStoreTestDbContext(options))
        using (var db2 = new UserStoreTestDbContext(options))
        {
            var manager1 = CreateRoleManager(db);
            var manager2 = CreateRoleManager(db2);
            var role2 = await manager2.FindByIdAsync(role.Id);
            Assert.NotNull(role);
            Assert.NotNull(role2);
            Assert.NotSame(role, role2);
            role.Name = Guid.NewGuid().ToString();
            role2.Name = Guid.NewGuid().ToString();
            IdentityResultAssert.IsSuccess(await manager1.UpdateAsync(role));
            IdentityResultAssert.IsFailure(await manager2.UpdateAsync(role2), new IdentityErrorDescriber().ConcurrencyFailure());

            db.Database.EnsureDeleted();
        }
    }

    [ConditionalFact]
    public async Task DeleteAModifiedRoleWillFail()
    {
        var options = new DbContextOptionsBuilder<UserStoreTestDbContext>().UseSqlite($"Data Source=D{Guid.NewGuid()}.db").Options;
        var role = new IdentityRole(Guid.NewGuid().ToString());
        using (var db = new UserStoreTestDbContext(options))
        {
            db.Database.EnsureCreated();

            var manager = CreateRoleManager(db);
            IdentityResultAssert.IsSuccess(await manager.CreateAsync(role));
        }
        using (var db = new UserStoreTestDbContext(options))
        using (var db2 = new UserStoreTestDbContext(options))
        {
            var manager1 = CreateRoleManager(db);
            var manager2 = CreateRoleManager(db2);
            var role1 = await manager1.FindByIdAsync(role.Id);
            var role2 = await manager2.FindByIdAsync(role.Id);
            Assert.NotNull(role1);
            Assert.NotNull(role2);
            Assert.NotSame(role1, role2);
            role1.Name = Guid.NewGuid().ToString();
            IdentityResultAssert.IsSuccess(await manager1.UpdateAsync(role1));
            IdentityResultAssert.IsFailure(await manager2.DeleteAsync(role2), new IdentityErrorDescriber().ConcurrencyFailure());

            db.Database.EnsureDeleted();
        }
    }

    protected override IdentityUser CreateTestUser(string namePrefix = "", string email = "", string phoneNumber = "",
        bool lockoutEnabled = false, DateTimeOffset? lockoutEnd = default(DateTimeOffset?), bool useNamePrefixAsUserName = false)
    {
        return new IdentityUser
        {
            UserName = useNamePrefixAsUserName ? namePrefix : string.Format(CultureInfo.InvariantCulture, "{0}{1}", namePrefix, Guid.NewGuid()),
            Email = email,
            PhoneNumber = phoneNumber,
            LockoutEnabled = lockoutEnabled,
            LockoutEnd = lockoutEnd
        };
    }

    protected override IdentityRole CreateTestRole(string roleNamePrefix = "", bool useRoleNamePrefixAsRoleName = false)
    {
        var roleName = useRoleNamePrefixAsRoleName ? roleNamePrefix : string.Format(CultureInfo.InvariantCulture, "{0}{1}", roleNamePrefix, Guid.NewGuid());
        return new IdentityRole(roleName);
    }

    protected override void SetUserPasswordHash(IdentityUser user, string hashedPassword)
    {
        user.PasswordHash = hashedPassword;
    }

    protected override Expression<Func<IdentityUser, bool>> UserNameEqualsPredicate(string userName) => u => u.UserName == userName;

    protected override Expression<Func<IdentityRole, bool>> RoleNameEqualsPredicate(string roleName) => r => r.Name == roleName;

#pragma warning disable CA1310 // Specify StringComparison for correctness
    protected override Expression<Func<IdentityRole, bool>> RoleNameStartsWithPredicate(string roleName) => r => r.Name.StartsWith(roleName);

    protected override Expression<Func<IdentityUser, bool>> UserNameStartsWithPredicate(string userName) => u => u.UserName.StartsWith(userName);
#pragma warning restore CA1310 // Specify StringComparison for correctness
}

public class ApplicationUser : IdentityUser { }
