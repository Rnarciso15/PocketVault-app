// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Security.Cryptography;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerDesktopClientStoreTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture fixture = new();
    private readonly Guid account = Guid.NewGuid();
    private readonly Guid vault = Guid.NewGuid();
    private readonly Guid otherAccount = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        await fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new(fixture.ConnectionString)).MigrateAsync();
        await using var db = Context();
        // Credenciais Desktop só existem para contas com prova duradoura do email atual (regra de segurança da conta).
        db.Accounts.AddRange(
            new AccountRow { AccountId = account, DisplayName = "Synthetic owner", Status = AccountStatus.Active,
                EmailNormalized = "OWNER@EXAMPLE.INVALID", PasswordHash = "synthetic-hash", EmailVerified = true },
            new AccountRow { AccountId = otherAccount, DisplayName = "Synthetic member", Status = AccountStatus.Active,
                EmailNormalized = "MEMBER@EXAMPLE.INVALID", PasswordHash = "synthetic-hash", EmailVerified = true });
        db.Vaults.Add(new VaultRootRow { VaultId = vault });
        db.Memberships.AddRange(new VaultMembershipRow { AccountId = account, VaultId = vault, Role = VaultRole.Owner },
            new VaultMembershipRow { AccountId = otherAccount, VaultId = vault, Role = VaultRole.Member });
        await db.SaveChangesAsync();
        db.EmailProofs.AddRange(
            new AccountEmailProofRow { AccountId = account, EmailNormalized = "OWNER@EXAMPLE.INVALID", VerificationEventId = Guid.NewGuid(), Method = "verify", ConfirmedUtc = DateTimeOffset.UtcNow },
            new AccountEmailProofRow { AccountId = otherAccount, EmailNormalized = "MEMBER@EXAMPLE.INVALID", VerificationEventId = Guid.NewGuid(), Method = "verify", ConfirmedUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => fixture.DisposeAsync();
    private SqlServerDesktopClientStore Store() => new(fixture.ConnectionString);
    private AuthDbContext Context() => new(new DbContextOptionsBuilder<AuthDbContext>()
        .UseSqlServer(fixture.ConnectionString).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);

    [Fact]
    public async Task Storage_contains_only_the_token_digest_and_expiry_uses_the_server_clock()
    {
        var created = await Store().CreateAsync(account, vault, Guid.NewGuid(), "Synthetic hashed device", CancellationToken.None);
        Assert.NotNull(created);
        await using var db = Context();
        var row = await db.DesktopClients.Where(x => x.ClientId == created.Value.Session.ClientId)
            .Select(x => new { x.TokenHash, x.CreatedUtc, x.ExpiresUtc, Now = DateTimeOffset.UtcNow }).SingleAsync();
        var raw = Convert.FromBase64String(created.Value.Token.Replace('-', '+').Replace('_', '/') + "=");
        var hash = SHA256.HashData(raw);
        try { Assert.True(CryptographicOperations.FixedTimeEquals(hash, row.TokenHash)); }
        finally { CryptographicOperations.ZeroMemory(raw); CryptographicOperations.ZeroMemory(hash); CryptographicOperations.ZeroMemory(row.TokenHash); }
        Assert.Equal(DesktopClientPolicy.CredentialLifetime, row.ExpiresUtc - row.CreatedUtc);
        Assert.InRange(row.CreatedUtc, row.Now.AddMinutes(-1), row.Now);
        var expiry = row.Now.AddSeconds(-1);
        await db.DesktopClients.Where(x => x.ClientId == created.Value.Session.ClientId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.CreatedUtc, DateTimeOffset.UnixEpoch).SetProperty(x => x.ExpiresUtc, expiry));
        Assert.Null(await Store().ResolveAsync(created.Value.Token, CancellationToken.None));
    }

    [Fact]
    public async Task Concurrent_revocation_has_one_transition_and_cancelled_creation_persists_nothing()
    {
        var created = await Store().CreateAsync(account, vault, Guid.NewGuid(), "Synthetic revocation", CancellationToken.None);
        Assert.NotNull(created);
        var revoked = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Store().RevokeAsync(account, created.Value.Session.ClientId, CancellationToken.None)));
        Assert.Single(revoked, value => value);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store().ResolveAsync(created.Value.Token, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store().CreateAsync(account, vault, Guid.NewGuid(), "Synthetic cancelled", cancelled.Token));
        Assert.Single(await Store().ListAsync(account, CancellationToken.None));
    }

    [Fact]
    public async Task Warm_query_does_not_cache_the_server_clock_or_an_authenticated_session()
    {
        var created = await Store().CreateAsync(account, vault, Guid.NewGuid(), "Synthetic short lifetime", CancellationToken.None);
        Assert.NotNull(created);
        Assert.NotNull(await Store().ResolveAsync(created.Value.Token, CancellationToken.None));
        await using var db = Context();
        Assert.NotNull(await Store().ResolveAsync(created.Value.Token, CancellationToken.None));
        // Expira pelo relógio do servidor SQL (DATEADD), sem esperar tempo real.
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.desktop_clients SET created_utc=DATEADD(hour,-2,SYSDATETIMEOFFSET()),expires_utc=DATEADD(second,-1,SYSDATETIMEOFFSET()) WHERE client_id={created.Value.Session.ClientId};");
        Assert.Null(await Store().ResolveAsync(created.Value.Token, CancellationToken.None));
    }

    [Fact]
    public async Task Cancelling_a_query_waiting_on_a_database_lock_cancels_the_actual_command()
    {
        var store = Store();
        var created = await store.CreateAsync(account, vault, Guid.NewGuid(), "Synthetic locked query", CancellationToken.None);
        Assert.NotNull(created);
        Assert.NotNull(await store.ResolveAsync(created.Value.Token, CancellationToken.None));
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await db.DesktopClients.Where(x => x.ClientId == created.Value.Session.ClientId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, x => x.RevokedUtc));
        using var cancelled = new CancellationTokenSource();
        var pending = store.ResolveAsync(created.Value.Token, cancelled.Token);
        await Task.Delay(200);
        Assert.False(pending.IsCompleted);
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
        await transaction.RollbackAsync();
        Assert.NotNull(await store.ResolveAsync(created.Value.Token, CancellationToken.None));
    }

    [Fact]
    public async Task One_store_handles_concurrent_accounts_without_caching_their_sessions()
    {
        var otherVault = Guid.NewGuid();
        await using var db = Context();
        db.Vaults.Add(new VaultRootRow { VaultId = otherVault });
        db.Memberships.Add(new VaultMembershipRow { AccountId = otherAccount, VaultId = otherVault, Role = VaultRole.Owner });
        await db.SaveChangesAsync();
        var store = Store();
        var first = await store.CreateAsync(account, vault, Guid.NewGuid(), "Synthetic first account", CancellationToken.None);
        var second = await store.CreateAsync(otherAccount, otherVault, Guid.NewGuid(), "Synthetic second account", CancellationToken.None);
        Assert.NotNull(first);
        Assert.NotNull(second);
        await Task.WhenAll(Enumerable.Range(0, 32).Select(async i =>
        {
            var expected = i % 2 == 0 ? first.Value : second.Value;
            Assert.Equal(expected.Session, await store.ResolveAsync(expected.Token, CancellationToken.None));
        }));
        Assert.True(await store.RevokeAsync(account, first.Value.Session.ClientId, CancellationToken.None));
        Assert.Null(await store.ResolveAsync(first.Value.Token, CancellationToken.None));
        Assert.Equal(second.Value.Session, await store.ResolveAsync(second.Value.Token, CancellationToken.None));
    }

    [Fact]
    public async Task Compiled_query_uses_the_connection_of_each_store()
    {
        var store = Store();
        var created = await store.CreateAsync(account, vault, Guid.NewGuid(), "Synthetic database boundary", CancellationToken.None);
        Assert.NotNull(created);
        Assert.NotNull(await store.ResolveAsync(created.Value.Token, CancellationToken.None));
        var otherDatabase = new SqlServerDisposableFixture();
        try
        {
            await otherDatabase.InitializeAsync();
            await new SqlServerAuthSchemaMigrator(new(otherDatabase.ConnectionString)).MigrateAsync();
            Assert.Null(await new SqlServerDesktopClientStore(otherDatabase.ConnectionString)
                .ResolveAsync(created.Value.Token, CancellationToken.None));
            Assert.Equal(created.Value.Session, await store.ResolveAsync(created.Value.Token, CancellationToken.None));
        }
        finally { await otherDatabase.DisposeAsync(); }
    }

    [Fact]
    public async Task Credentials_are_unique_scoped_listed_and_revocable_across_instances()
    {
        var first = await Store().CreateAsync(account, vault, Guid.NewGuid(), "Synthetic first", CancellationToken.None);
        var second = await Store().CreateAsync(account, vault, Guid.NewGuid(), "Synthetic second", CancellationToken.None);
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(43, first.Value.Token.Length);
        Assert.False(first.Value.Token == second.Value.Token);
        Assert.Equal(first.Value.Session, await Store().ResolveAsync(first.Value.Token, CancellationToken.None));
        Assert.Equal(2, (await Store().ListAsync(account, CancellationToken.None)).Count);
        Assert.Empty(await Store().ListAsync(otherAccount, CancellationToken.None));
        Assert.False(await Store().RevokeAsync(otherAccount, first.Value.Session.ClientId, CancellationToken.None));
        Assert.True(await Store().RevokeAsync(account, first.Value.Session.ClientId, CancellationToken.None));
        Assert.False(await Store().RevokeAsync(account, first.Value.Session.ClientId, CancellationToken.None));
        Assert.Null(await Store().ResolveAsync(first.Value.Token, CancellationToken.None));
        Assert.NotNull(await Store().ResolveAsync(second.Value.Token, CancellationToken.None));
    }

    [Fact]
    public async Task Membership_and_account_status_are_checked_at_creation_and_resolution()
    {
        Assert.Null(await Store().CreateAsync(otherAccount, vault, Guid.NewGuid(), "Synthetic rejected member", CancellationToken.None));
        Assert.Null(await Store().CreateAsync(account, Guid.NewGuid(), Guid.NewGuid(), "Synthetic wrong vault", CancellationToken.None));
        var created = await Store().CreateAsync(account, vault, Guid.NewGuid(), "Synthetic device", CancellationToken.None);
        Assert.NotNull(created);
        await using var db = Context();
        await db.Accounts.Where(x => x.AccountId == account).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, AccountStatus.Disabled));
        Assert.Null(await Store().ResolveAsync(created.Value.Token, CancellationToken.None));
        Assert.Null(await Store().CreateAsync(account, vault, Guid.NewGuid(), "Synthetic disabled", CancellationToken.None));
        await db.Accounts.Where(x => x.AccountId == account).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, AccountStatus.Active));
        await db.Memberships.Where(x => x.AccountId == account && x.VaultId == vault)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Role, VaultRole.Member));
        Assert.Null(await Store().ResolveAsync(created.Value.Token, CancellationToken.None));
    }

    [Theory]
    [InlineData("")]
    [InlineData("synthetic-invalid")]
    [InlineData("!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAB")]
    public async Task Malformed_or_noncanonical_token_is_rejected_before_opening_storage(string token)
    {
        Assert.Null(await new SqlServerDesktopClientStore("invalid connection string")
            .ResolveAsync(token, CancellationToken.None));
    }

    [Fact]
    public async Task Repeated_client_id_does_not_replace_the_existing_credential()
    {
        var id = Guid.NewGuid();
        var first = await Store().CreateAsync(account, vault, id, "Synthetic first", CancellationToken.None);
        Assert.NotNull(first);
        Assert.Null(await Store().CreateAsync(account, vault, id, "Synthetic second", CancellationToken.None));
        Assert.Equal(first.Value.Session, await Store().ResolveAsync(first.Value.Token, CancellationToken.None));
        Assert.Equal("Synthetic first", Assert.Single(await Store().ListAsync(account, CancellationToken.None)).DisplayName);
    }

    [Fact]
    public async Task Concurrent_registration_of_one_client_has_only_one_credential()
    {
        var id = Guid.NewGuid();
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Store()
            .CreateAsync(account, vault, id, "Synthetic concurrent device", CancellationToken.None)));
        Assert.Single(results, x => x is not null);
        Assert.Single(await Store().ListAsync(account, CancellationToken.None));
    }
}
