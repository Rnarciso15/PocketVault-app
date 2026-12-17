// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;
using System.Security.Cryptography;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerAccountIdentityStoreTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture fixture = new();
    private readonly Guid vault = Guid.NewGuid();
    private readonly DateTimeOffset now = DateTimeOffset.UtcNow;
    private static readonly string Email = AccountEmail.Normalize("synthetic-owner@example.test")!;
    private const string PasswordHash = "synthetic-password-hash-only-2026";
    private static readonly CancellationToken Ct = CancellationToken.None;
    private SqlServerAuthStore Store() => new(fixture.ConnectionString);
    private AuthDbContext Context() => new(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(fixture.ConnectionString).Options);
    public async Task InitializeAsync()
    {
        await fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new(fixture.ConnectionString)).MigrateAsync();
    }
    public Task DisposeAsync() => fixture.DisposeAsync();
    private async Task<(PendingAccountRegistration Pending, Guid Enrollment)> PendingAsync()
    {
        var pending = await Store().CreatePendingRegistrationAsync(vault, Email, PasswordHash, now, now.AddMinutes(5), Ct);
        Assert.NotNull(pending);
        var enrollment = await new SqlServerTotpStore(fixture.ConnectionString, vault)
            .CreateRegistrationEnrollmentAsync(pending.RegistrationId, [11, 22, 33], Ct);
        return (pending, enrollment);
    }
    private async Task<Guid> RegisterAsync()
    {
        var (pending, enrollment) = await PendingAsync();
        var result = await Store().CompletePendingRegistrationAsync(pending.RegistrationId, enrollment, 100, vault, now, Ct);
        Assert.NotNull(result); return result.Value;
    }
    [Fact]
    public async Task Registration_is_atomic_single_use_and_produces_an_owner_with_totp()
    {
        var (pending, enrollment) = await PendingAsync();
        Assert.Null(await Store().CompletePendingRegistrationAsync(pending.RegistrationId, Guid.NewGuid(), 100, vault, now, Ct));
        Assert.NotNull(await Store().FindPendingRegistrationAsync(pending.RegistrationId, now, Ct));
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Store()
            .CompletePendingRegistrationAsync(pending.RegistrationId, enrollment, 100, vault, now, Ct)));
        Assert.Equal(1, results.Count(x => x.HasValue));
        var account = results.Single(x => x.HasValue)!.Value;
        var identity = await Store().FindByAccountIdAsync(account, Ct);
        Assert.NotNull(identity); Assert.True(identity.HasTotp);
        Assert.True(identity.EmailNormalized == Email && identity.PasswordHash == PasswordHash, "Synthetic identity fields must survive registration.");
        Assert.True(await Store().HasOwnerAccessAsync(account, vault, Ct));
        Assert.False(await Store().CanClaimInitialOwnerAsync(vault, now, Ct));
        Assert.Null(await Store().FindPendingRegistrationAsync(pending.RegistrationId, now, Ct));
    }
    [Fact]
    public async Task Login_challenge_has_one_winner_and_exact_expiry_is_rejected()
    {
        var account = await RegisterAsync();
        var challenge = await Store().CreateLoginChallengeAsync(account, now, now.AddMinutes(5), Ct);
        Assert.NotNull(challenge);
        Assert.Null(await Store().FindLoginChallengeAsync(challenge.Value, now.AddMinutes(5), Ct));
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Store().ConsumeLoginChallengeAsync(challenge.Value, now, Ct)));
        Assert.Equal(1, results.Count(x => x == account));
        Assert.Null(await Store().FindLoginChallengeAsync(challenge.Value, now, Ct));
    }
    [Fact]
    public async Task Passkey_updates_and_removal_are_account_scoped()
    {
        var account = await RegisterAsync(); var store = Store(); var other = Guid.NewGuid();
        await using (var db = Context()) { db.Accounts.Add(new AccountRow { AccountId = other, DisplayName = "Synthetic other", Status = AccountStatus.Active }); await db.SaveChangesAsync(); }
        var user = new AccountIdentity(account, Email, null, true);
        var outsider = new AccountIdentity(other, null, null, false);
        byte[] id = [11, 22, 33, 44];
        UserPasskeyInfo Passkey(uint count) => new(id, [2, 3, 4], now, count, ["internal"], true, false, false, [5], [6]);
        await store.AddOrUpdatePasskeyAsync(user, Passkey(0), Ct);
        await store.AddOrUpdatePasskeyAsync(user, Passkey(7), Ct);
        Assert.Equal(7U, (await store.FindPasskeyAsync(user, id, Ct))?.SignCount);
        Assert.Empty(await store.GetPasskeysAsync(outsider, Ct));
        Assert.Null(await store.FindPasskeyAsync(outsider, id, Ct));
        await store.RemovePasskeyAsync(outsider, id, Ct);
        Assert.Equal(account, (await store.FindByPasskeyIdAsync(id, Ct))?.AccountId);
        await Assert.ThrowsAnyAsync<Exception>(() => store.AddOrUpdatePasskeyAsync(outsider, Passkey(8), Ct));
        Assert.Equal(account, (await store.FindByPasskeyIdAsync(id, Ct))?.AccountId);
        await store.RemovePasskeyAsync(user, id, Ct);
        Assert.Null(await store.FindByPasskeyIdAsync(id, Ct));
    }
    [Fact]
    public async Task Concurrent_recovery_consumption_has_one_winner_and_failed_replacement_rolls_back()
    {
        var account = await RegisterAsync(); var store = Store(); const string code = "AQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQE";
        var hash = SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(code));
        var hashes = Enumerable.Range(0, AccountRecoveryCodeService.CodeCount).Select(i => i == 0 ? hash : SHA256.HashData(BitConverter.GetBytes(i))).ToArray();
        try
        {
            await store.ReplaceRecoveryCodeHashesAsync(account, hashes, Ct);
            await Assert.ThrowsAnyAsync<Exception>(() => store.ReplaceRecoveryCodeHashesAsync(account, Enumerable.Repeat(hash, hashes.Length).ToArray(), Ct));
            var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => store.ConsumeRecoveryCodeAsync(account, code, Ct)));
            Assert.Equal(1, results.Count(x => x));
            Assert.False(await store.ConsumeRecoveryCodeAsync(Guid.NewGuid(), code, Ct));
        }
        finally { foreach (var value in hashes) CryptographicOperations.ZeroMemory(value); }
    }
    [Fact]
    public async Task One_store_supports_concurrent_sessions_without_cross_account_revocation()
    {
        var account = await RegisterAsync(); var other = Guid.NewGuid();
        await using (var db = Context()) { db.Accounts.Add(new AccountRow { AccountId = other, DisplayName = "Synthetic other", Status = AccountStatus.Active }); await db.SaveChangesAsync(); }
        var store = Store();
        var sessions = await Task.WhenAll(Enumerable.Range(0, 32).Select(i => store.CreateSessionAsync(i % 2 == 0 ? account : other, Ct)));
        Assert.True(sessions.All(x => x.HasValue), "Synthetic accounts must receive distinct sessions.");
        await Task.WhenAll(sessions.Select(async session =>
        {
            Assert.Equal(session!.Value.Session, await store.ResolveSessionAsync(session.Value.Token, Ct));
        }));
        var keep = sessions[0]!.Value;
        Assert.Equal(15, await store.RevokeOtherSessionsAsync(account, keep.Token, Ct));
        for (var i = 0; i < sessions.Length; i++)
        {
            var resolved = await store.ResolveSessionAsync(sessions[i]!.Value.Token, Ct);
            Assert.True(i % 2 == 1 || i == 0 ? resolved?.AccountId == (i == 0 ? account : other) : resolved is null,
                "Session scope/revocation must stay bound to its synthetic account.");
        }
    }
    [Fact]
    public async Task Legacy_upgrade_requires_owner_and_totp_and_has_one_winner()
    {
        var totp = new SqlServerTotpStore(fixture.ConnectionString, vault);
        var enrollment = await totp.CreateEnrollmentAsync(null, [11, 22, 33], Ct);
        var owner = await totp.ConfirmEnrollmentAsync(enrollment, new EnrollmentAuthority.Bootstrap(), 100, Ct);
        Assert.NotNull(owner);
        var ownerId = owner.Value.Session.AccountId;
        var store = Store();
        Assert.False(await store.UpgradeLegacyAccountAsync(ownerId, Guid.NewGuid(), Email, PasswordHash, Ct));
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 16).Select(i => store.UpgradeLegacyAccountAsync(ownerId,
            vault, AccountEmail.Normalize($"synthetic-{i}@example.test")!, PasswordHash, Ct)));
        Assert.Equal(1, outcomes.Count(x => x));
        Assert.NotNull((await store.FindByAccountIdAsync(ownerId, Ct))?.EmailNormalized);
    }

    [Fact]
    public async Task Same_account_concurrent_passkey_upserts_keep_one_credential()
    {
        var account = await RegisterAsync(); var store = Store();
        var user = new AccountIdentity(account, Email, null, true);
        byte[] id = [77, 88, 99];
        await Task.WhenAll(Enumerable.Range(0, 16).Select(i => store.AddOrUpdatePasskeyAsync(user,
            new UserPasskeyInfo(id, [2, 3, 4], now, (uint)i, ["internal"], true, false, false, [5], [6]), Ct)));
        Assert.Single(await store.GetPasskeysAsync(user, Ct));
    }

}
