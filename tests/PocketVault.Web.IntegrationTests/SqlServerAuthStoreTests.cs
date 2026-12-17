// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Auth;
using System.Security.Cryptography;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerAuthStoreTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Guid _vaultId = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        await using var db = Context();
        db.Accounts.Add(new AccountRow { AccountId = _accountId, DisplayName = "Synthetic account", Status = AccountStatus.Active });
        db.Vaults.Add(new VaultRootRow { VaultId = _vaultId });
        db.Memberships.Add(new VaultMembershipRow { AccountId = _accountId, VaultId = _vaultId, Role = VaultRole.Owner });
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();
    private AuthDbContext Context() => new(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(_fixture.ConnectionString).Options);

    [Fact]
    public async Task Current_email_proof_must_match_the_exact_normalized_address()
    {
        var store = new SqlServerAuthStore(_fixture.ConnectionString);
        var currentEmail = AccountEmail.Normalize("legacy@example.test")!;
        var changedEmail = AccountEmail.Normalize("changed@example.test")!;
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE accounts SET email_normalized=@email,password_hash=N'synthetic-password-hash',email_verified=1 WHERE account_id=@account; INSERT INTO account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc) VALUES(@account,@email,@event,'verify',SYSDATETIMEOFFSET());";
            command.Parameters.AddWithValue("@account", _accountId);
            command.Parameters.AddWithValue("@email", currentEmail);
            command.Parameters.AddWithValue("@event", Guid.NewGuid());
            await command.ExecuteNonQueryAsync();
        }

        Assert.True(await store.HasCurrentEmailProofAsync(_accountId, CancellationToken.None));
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE accounts SET email_normalized=@email WHERE account_id=@account;";
            command.Parameters.AddWithValue("@account", _accountId);
            command.Parameters.AddWithValue("@email", changedEmail);
            await command.ExecuteNonQueryAsync();
        }

        Assert.False(await store.HasCurrentEmailProofAsync(_accountId, CancellationToken.None));
    }

    [Fact]
    public async Task Session_persists_only_a_hash_and_resolves_the_bearer_token()
    {
        var store = new SqlServerAuthStore(_fixture.ConnectionString);
        var created = await store.CreateSessionAsync(_accountId, CancellationToken.None);
        Assert.True(created.HasValue, "The active synthetic account must receive a session.");
        var (token, session) = created.Value;

        Assert.Equal(_accountId, session.AccountId);
        Assert.True(await store.HasOwnerAccessAsync(_accountId, _vaultId, CancellationToken.None));
        Assert.Equal(_accountId, (await store.ResolveSessionAsync(token, CancellationToken.None))?.AccountId);

        var bearerBytes = Convert.FromBase64String(token.Replace('-', '+').Replace('_', '/') + new string('=', (4 - token.Length % 4) % 4));
        await using var db = Context();
        var storedHash = await db.WebSessions.Where(x => x.AccountId == _accountId).Select(x => x.TokenHash).SingleAsync();
        Assert.Equal(32, storedHash.Length);
        try { Assert.False(CryptographicOperations.FixedTimeEquals(bearerBytes, storedHash)); }
        finally { CryptographicOperations.ZeroMemory(bearerBytes); CryptographicOperations.ZeroMemory(storedHash); }
    }

    [Fact]
    public async Task Revoke_other_sessions_keeps_current_session_and_revokes_only_active_siblings()
    {
        var store = new SqlServerAuthStore(_fixture.ConnectionString);
        var currentSession = await store.CreateSessionAsync(_accountId, CancellationToken.None);
        var otherOneSession = await store.CreateSessionAsync(_accountId, CancellationToken.None);
        var otherTwoSession = await store.CreateSessionAsync(_accountId, CancellationToken.None);
        Assert.True(currentSession.HasValue && otherOneSession.HasValue && otherTwoSession.HasValue,
            "Active synthetic accounts must receive sessions for revocation coverage.");
        var current = currentSession.Value.Token;
        var otherOne = otherOneSession.Value.Token;
        var otherTwo = otherTwoSession.Value.Token;

        var revoked = await store.RevokeOtherSessionsAsync(_accountId, current, CancellationToken.None);

        Assert.Equal(2, revoked);
        Assert.NotNull(await store.ResolveSessionAsync(current, CancellationToken.None));
        Assert.Null(await store.ResolveSessionAsync(otherOne, CancellationToken.None));
        Assert.Null(await store.ResolveSessionAsync(otherTwo, CancellationToken.None));
    }

    [Fact]
    public async Task Expired_session_is_rejected()
    {
        var store = new SqlServerAuthStore(_fixture.ConnectionString);
        var created = await store.CreateSessionAsync(_accountId, CancellationToken.None);
        Assert.True(created.HasValue, "An active synthetic account must receive a session.");
        var token = created.Value.Token;
        var tokenBytes = Convert.FromBase64String(token.Replace('-', '+').Replace('_', '/') + new string('=', (4 - token.Length % 4) % 4));
        var tokenHash = SHA256.HashData(tokenBytes);
        var expiredAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        try
        {
            await using var db = Context();
            Assert.Equal(1, await db.WebSessions.Where(x => x.TokenHash == tokenHash).ExecuteUpdateAsync(set =>
                set.SetProperty(x => x.CreatedUtc, expiredAt.AddMinutes(-1)).SetProperty(x => x.ExpiresUtc, expiredAt)));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(tokenBytes);
            CryptographicOperations.ZeroMemory(tokenHash);
        }

        Assert.Null(await store.ResolveSessionAsync(token, CancellationToken.None));
    }

    [Fact]
    public async Task Recovery_code_is_stored_as_a_hash_and_can_be_consumed_once()
    {
        var store = new SqlServerAuthStore(_fixture.ConnectionString);
        const string code = "AQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQE";
        var bytes = System.Text.Encoding.ASCII.GetBytes(code);
        var hash = SHA256.HashData(bytes);
        var extraHashes = Enumerable.Range(1, 7).Select(index => SHA256.HashData(BitConverter.GetBytes(index))).ToArray();
        CryptographicOperations.ZeroMemory(bytes);
        try
        {
            await store.ReplaceRecoveryCodeHashesAsync(_accountId, [hash, .. extraHashes], CancellationToken.None);
            Assert.True(await store.ConsumeRecoveryCodeAsync(_accountId, code, CancellationToken.None));
            Assert.False(await store.ConsumeRecoveryCodeAsync(_accountId, code, CancellationToken.None));

            await using var db = Context();
            var stored = await db.RecoveryCodes.Where(x => x.AccountId == _accountId && x.CodeHash == hash)
                .Select(x => new { Length = x.CodeHash.Length, Consumed = x.ConsumedUtc != null }).SingleAsync();
            Assert.Equal(32, stored.Length);
            Assert.True(stored.Consumed);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(hash);
            foreach (var extraHash in extraHashes) CryptographicOperations.ZeroMemory(extraHash);
        }
    }

    [Fact]
    public async Task Desktop_client_registration_resolves_lists_and_revokes_the_hashed_bearer()
    {
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE accounts SET email_normalized=N'SYNTHETIC@EXAMPLE.INVALID',password_hash=N'synthetic-password-hash',email_verified=1 WHERE account_id=@account; INSERT INTO account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc) VALUES(@account,N'SYNTHETIC@EXAMPLE.INVALID',@event,'verify',SYSDATETIMEOFFSET());";
            command.Parameters.AddWithValue("@account", _accountId);
            command.Parameters.AddWithValue("@event", Guid.NewGuid());
            await command.ExecuteNonQueryAsync();
        }

        var store = new SqlServerDesktopClientStore(_fixture.ConnectionString);
        var clientId = Guid.NewGuid();
        var created = await store.CreateAsync(_accountId, _vaultId, clientId, "Synthetic device", CancellationToken.None);

        Assert.NotNull(created);
        Assert.Equal(clientId, (await store.ResolveAsync(created.Value.Token, CancellationToken.None))?.ClientId);
        Assert.Contains(await store.ListAsync(_accountId, CancellationToken.None), client => client.ClientId == clientId);
        Assert.True(await store.RevokeAsync(_accountId, clientId, CancellationToken.None));
        Assert.Null(await store.ResolveAsync(created.Value.Token, CancellationToken.None));
    }
    [Fact]
    public async Task Warm_session_query_observes_server_expiry_and_pool_does_not_cross_databases()
    {
        var store = new SqlServerAuthStore(_fixture.ConnectionString);
        var session = await store.CreateSessionAsync(_accountId, CancellationToken.None);
        Assert.NotNull(session);
        Assert.NotNull(await store.ResolveSessionAsync(session.Value.Token, CancellationToken.None));
        var other = new SqlServerDisposableFixture();
        try
        {
            await other.InitializeAsync();
            await new SqlServerAuthSchemaMigrator(new(other.ConnectionString)).MigrateAsync();
            Assert.Null(await new SqlServerAuthStore(other.ConnectionString).ResolveSessionAsync(session.Value.Token, CancellationToken.None));
        }
        finally { await other.DisposeAsync(); }
        await using var db = Context();
        await db.WebSessions.Where(x => x.AccountId == _accountId).ExecuteUpdateAsync(set =>
            set.SetProperty(x => x.CreatedUtc, x => x.CreatedUtc.AddDays(-2))
                .SetProperty(x => x.ExpiresUtc, DateTimeOffset.UtcNow.AddDays(-1)));
        Assert.Null(await store.ResolveSessionAsync(session.Value.Token, CancellationToken.None));
    }

    [Fact]
    public async Task Blocked_session_query_is_cancellable_and_same_store_recovers_after_rollback()
    {
        var store = new SqlServerAuthStore(_fixture.ConnectionString);
        var session = await store.CreateSessionAsync(_accountId, CancellationToken.None);
        Assert.NotNull(session);
        Assert.NotNull(await store.ResolveSessionAsync(session.Value.Token, CancellationToken.None));
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        // Um valor diferente força o lock exclusivo que a consulta da sessão tem de esperar.
        await db.Accounts.Where(x => x.AccountId == _accountId).ExecuteUpdateAsync(set => set.SetProperty(x => x.DisplayName, "Synthetic lock holder"));
        using var cancelled = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ResolveSessionAsync(session.Value.Token, cancelled.Token).WaitAsync(TimeSpan.FromSeconds(10)));
        await transaction.RollbackAsync();
        Assert.NotNull(await store.ResolveSessionAsync(session.Value.Token, CancellationToken.None));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("!")]
    public async Task Malformed_session_token_is_refused_before_storage_access(string? token)
    {
        var store = new SqlServerAuthStore("synthetic-invalid-connection-string");
        Assert.Null(await store.ResolveSessionAsync(token!, CancellationToken.None));
        await store.RevokeSessionAsync(token!, CancellationToken.None);
        Assert.Equal(0, await store.RevokeOtherSessionsAsync(_accountId, token!, CancellationToken.None));
    }


    [Fact]
    public async Task Account_without_current_proof_cannot_register_desktop_sync_credential()
    {
        var store = new SqlServerDesktopClientStore(_fixture.ConnectionString);

        Assert.Null(await store.CreateAsync(_accountId, _vaultId, Guid.NewGuid(), "Synthetic device", CancellationToken.None));

        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM desktop_clients WHERE account_id=@account;";
        command.Parameters.AddWithValue("@account", _accountId);
        Assert.Equal(0, Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Previously_issued_desktop_sync_bearer_is_rejected_after_current_proof_is_removed()
    {
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE accounts SET email_normalized=N'SYNTHETIC@EXAMPLE.INVALID',password_hash=N'synthetic-password-hash',email_verified=1 WHERE account_id=@account; INSERT INTO account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc) VALUES(@account,N'SYNTHETIC@EXAMPLE.INVALID',@event,'verify',SYSDATETIMEOFFSET());";
            command.Parameters.AddWithValue("@account", _accountId);
            command.Parameters.AddWithValue("@event", Guid.NewGuid());
            await command.ExecuteNonQueryAsync();
        }

        var store = new SqlServerDesktopClientStore(_fixture.ConnectionString);
        var created = await store.CreateAsync(_accountId, _vaultId, Guid.NewGuid(), "Synthetic device", CancellationToken.None);
        Assert.NotNull(created);

        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "DELETE FROM account_email_proofs WHERE account_id=@account;";
            command.Parameters.AddWithValue("@account", _accountId);
            await command.ExecuteNonQueryAsync();
        }

        Assert.Null(await store.ResolveAsync(created.Value.Token, CancellationToken.None));
    }
}
