// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Infrastructure.Email;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class Phase5AccountEmailAtomicityTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly Guid _account = Guid.NewGuid();
    private SqlServerAuthStore _store = null!;
    private static TransactionalEmail Message => new("synthetic@example.invalid", "Synthetic action", "Synthetic token", "<p>Synthetic token</p>");
    private static byte[] Hash(string value) => SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value));

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new(_fixture.ConnectionString)).MigrateAsync();
        _store = new(_fixture.ConnectionString, new SqlServerEmailOutbox(_fixture.ConnectionString, new EphemeralDataProtectionProvider()));
        await ExecuteAsync("INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash,email_verified) VALUES(@account,N'Synthetic account',1,N'SYNTHETIC@EXAMPLE.INVALID',N'synthetic-old-hash',0);");
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Concurrent_consumers_apply_a_token_once()
    {
        var now = DateTimeOffset.UtcNow;
        var hash = Hash("synthetic-concurrent-verification");
        Assert.True(await _store.CreateTokenAsync(_account, "verify", null, hash, now, now.AddMinutes(30), CancellationToken.None, Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID"));
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => _store.ApplyEmailTokenAsync(hash, "verify", null, null, now.AddSeconds(1), CancellationToken.None)));
        Assert.Single(outcomes, result => result);
        Assert.Equal(1, await ScalarAsync("SELECT CONVERT(int,email_verified) FROM accounts WHERE account_id=@account;"));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM account_email_tokens WHERE account_id=@account AND consumed_utc IS NOT NULL;"));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM account_email_proofs WHERE account_id=@account AND email_normalized=N'SYNTHETIC@EXAMPLE.INVALID' AND method='verify';"));
    }

    [Fact]
    public async Task Concurrent_reset_consumers_change_account_password_once()
    {
        var now = DateTimeOffset.UtcNow;
        await SeedCurrentEmailProofAsync();
        var hash = Hash("synthetic-concurrent-reset");
        Assert.True(await _store.CreateTokenAsync(_account, "reset", null, hash, now, now.AddMinutes(30), CancellationToken.None,
            Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID", expectedPasswordHash: "synthetic-old-hash"));

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 6).Select(index => _store.ApplyEmailTokenAsync(hash, "reset",
            "synthetic-old-hash", $"synthetic-new-hash-{index}", now.AddSeconds(1), CancellationToken.None, Message)));

        Assert.Single(outcomes, result => result);
        Assert.StartsWith("synthetic-new-hash-", (await _store.FindByAccountIdAsync(_account, CancellationToken.None))!.PasswordHash,
            StringComparison.Ordinal);
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM account_email_tokens WHERE account_id=@account AND consumed_utc IS NOT NULL;"));
        Assert.Equal(2, await ScalarAsync("SELECT COUNT(*) FROM transactional_email_outbox WHERE account_id=@account;"));
        Assert.True(await _store.HasCurrentEmailProofAsync(_account, CancellationToken.None));
        Assert.Equal(0, await ScalarAsync("SELECT CONVERT(int,email_verified) FROM accounts WHERE account_id=@account;"));
    }

    [Fact]
    public async Task Historical_reverification_revokes_old_sessions_devices_and_pending_codes()
    {
        var now = DateTimeOffset.UtcNow;
        var hash = Hash("synthetic-historical-reverification");
        await ExecuteAsync("UPDATE accounts SET email_verified=1 WHERE account_id=@account;");
        Assert.True(await _store.CreateTokenAsync(_account, "verify", null, hash, now, now.AddMinutes(30), CancellationToken.None,
            Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID"));
        var session = await _store.CreateSessionAsync(_account, CancellationToken.None);
        Assert.NotNull(session);
        await ExecuteAsync("""
            DECLARE @other uniqueidentifier=NEWID(),@device uniqueidentifier=NEWID();
            INSERT INTO accounts(account_id,display_name,status,email_verified) VALUES(@other,N'Synthetic independent account',1,0);
            INSERT INTO desktop_account_devices(account_id,device_id,device_name,token_hash,created_utc,expires_utc)
                VALUES(@account,@device,N'Synthetic old device',HASHBYTES('SHA2_256','synthetic-old-device'),SYSDATETIMEOFFSET(),DATEADD(day,1,SYSDATETIMEOFFSET())),
                      (@other,NEWID(),N'Synthetic independent device',HASHBYTES('SHA2_256','synthetic-independent-device'),SYSDATETIMEOFFSET(),DATEADD(day,1,SYSDATETIMEOFFSET()));
            INSERT INTO desktop_account_authorization_codes(code_hash,account_id,client_id,redirect_uri,state,challenge,device_id,device_name,created_utc,expires_utc)
                VALUES(HASHBYTES('SHA2_256','synthetic-pending-desktop-code'),@account,N'PocketVault.Desktop',N'http://127.0.0.1:49152/callback',REPLICATE(N'S',43),REPLICATE('C',43),@device,N'Synthetic old device',SYSDATETIMEOFFSET(),DATEADD(minute,5,SYSDATETIMEOFFSET()));
            INSERT INTO extension_grants(grant_id,account_id,client_id,scope,created_utc)
                VALUES(NEWID(),@account,N'synthetic-extension',N'vault.read',SYSDATETIMEOFFSET());
            INSERT INTO extension_auth_transactions(transaction_id,client_id,redirect_uri,state,challenge,scope,account_id,expires_utc)
                VALUES(NEWID(),N'synthetic-extension',N'https://example.invalid/',N'synthetic-state',N'synthetic-challenge',N'vault.read',@account,DATEADD(minute,5,SYSDATETIMEOFFSET()));
            """);

        Assert.True(await _store.ApplyEmailTokenAsync(hash, "verify", null, null, now.AddSeconds(1), CancellationToken.None));

        Assert.Null(await _store.ResolveSessionAsync(session.Value.Token, CancellationToken.None));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM desktop_account_devices WHERE account_id=@account AND revoked_utc IS NULL;"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM desktop_account_authorization_codes WHERE account_id=@account AND consumed_utc IS NULL;"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM extension_grants WHERE account_id=@account AND revoked_utc IS NULL;"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM extension_auth_transactions WHERE account_id=@account AND consumed_utc IS NULL;"));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM desktop_account_devices WHERE account_id<>@account AND revoked_utc IS NULL;"));
    }

    [Fact]
    public async Task Email_change_replaces_current_proof_and_revokes_existing_sessions()
    {
        var now = DateTimeOffset.UtcNow;
        var verify = Hash("synthetic-initial-proof");
        Assert.True(await _store.CreateTokenAsync(_account, "verify", null, verify, now, now.AddMinutes(30), CancellationToken.None,
            Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID"));
        Assert.True(await _store.ApplyEmailTokenAsync(verify, "verify", null, null, now.AddSeconds(1), CancellationToken.None));
        var session = await _store.CreateSessionAsync(_account, CancellationToken.None);
        Assert.NotNull(session);

        var change = Hash("synthetic-confirm-new-email");
        Assert.True(await _store.CreateTokenAsync(_account, "change-email", "NEW@EXAMPLE.INVALID", change, now.AddMinutes(2),
            now.AddMinutes(32), CancellationToken.None, Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID", expectedPasswordHash: "synthetic-old-hash"));
        Assert.True(await _store.ApplyEmailTokenAsync(change, "change-email", null, null, now.AddMinutes(3), CancellationToken.None, Message));

        Assert.Equal("NEW@EXAMPLE.INVALID", (await _store.FindByAccountIdAsync(_account, CancellationToken.None))!.EmailNormalized);
        Assert.True(await _store.HasCurrentEmailProofAsync(_account, CancellationToken.None));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM account_email_proofs WHERE account_id=@account AND email_normalized=N'NEW@EXAMPLE.INVALID' AND method='change-email';"));
        Assert.Null(await _store.ResolveSessionAsync(session.Value.Token, CancellationToken.None));
    }

    [Fact]
    public async Task Issuance_rejects_an_email_changed_since_the_identity_was_read()
    {
        var now = DateTimeOffset.UtcNow;
        await ExecuteAsync("UPDATE accounts SET email_normalized=N'CHANGED@EXAMPLE.INVALID' WHERE account_id=@account;");
        Assert.False(await _store.CreateTokenAsync(_account, "reset", null, Hash("synthetic-stale-issuance"), now,
            now.AddMinutes(30), CancellationToken.None, Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM account_email_tokens;"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM transactional_email_outbox;"));
    }

    [Fact]
    public async Task Email_change_issuance_rejects_a_password_changed_since_reauthentication()
    {
        var now = DateTimeOffset.UtcNow;
        await ExecuteAsync("UPDATE accounts SET password_hash=N'synthetic-new-hash' WHERE account_id=@account;");
        Assert.False(await _store.CreateTokenAsync(_account, "change-email", "NEW@EXAMPLE.INVALID", Hash("synthetic-stale-password-issuance"), now,
            now.AddMinutes(30), CancellationToken.None, Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID", expectedPasswordHash: "synthetic-old-hash"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM account_email_tokens;"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM transactional_email_outbox;"));
    }

    [Fact]
    public async Task A_token_issued_to_an_old_address_cannot_verify_the_new_address()
    {
        var now = DateTimeOffset.UtcNow;
        var hash = Hash("synthetic-stale-address-token");
        Assert.True(await _store.CreateTokenAsync(_account, "verify", null, hash, now, now.AddMinutes(30), CancellationToken.None, Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID"));
        await ExecuteAsync("UPDATE accounts SET email_normalized=N'CHANGED@EXAMPLE.INVALID' WHERE account_id=@account;");
        Assert.Null(await _store.FindEmailTokenAsync(hash, "verify", now.AddSeconds(1), CancellationToken.None));
        Assert.False(await _store.ApplyEmailTokenAsync(hash, "verify", null, null, now.AddSeconds(1), CancellationToken.None));
        Assert.Equal(0, await ScalarAsync("SELECT CONVERT(int,email_verified) FROM accounts WHERE account_id=@account;"));
    }

    [Fact]
    public async Task Token_issuance_and_email_persistence_roll_back_together()
    {
        var now = DateTimeOffset.UtcNow;
        await SeedCurrentEmailProofAsync();
        await InstallFailureTriggerAsync();
        try
        {
            await Assert.ThrowsAsync<SqlException>(() => _store.CreateTokenAsync(_account, "reset", null, Hash("synthetic-issuance-failure"), now, now.AddMinutes(30), CancellationToken.None, Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID", expectedPasswordHash: "synthetic-old-hash"));
            Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM account_email_tokens;"));
            Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM transactional_email_outbox;"));
        }
        finally { await RemoveFailureTriggerAsync(); }
    }

    [Fact]
    public async Task Recovery_code_email_change_consumption_rolls_back_with_token_and_outbox()
    {
        var now = DateTimeOffset.UtcNow;
        var recoveryCodeHash = Hash("synthetic-email-change-recovery-code");
        await ExecuteAsync("INSERT INTO account_recovery_codes(account_id,code_hash,created_utc) VALUES(@account,@recoveryHash,@now);");
        await InstallFailureTriggerAsync();
        try
        {
            await Assert.ThrowsAsync<SqlException>(() => _store.CreateTokenAsync(_account, "change-email", "NEW@EXAMPLE.INVALID",
                Hash("synthetic-email-change-token"), now, now.AddMinutes(30), CancellationToken.None, Message,
                expectedEmail: "SYNTHETIC@EXAMPLE.INVALID", expectedPasswordHash: "synthetic-old-hash", recoveryCodeHash: recoveryCodeHash));
            Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM account_recovery_codes WHERE account_id=@account AND code_hash=@recoveryHash AND consumed_utc IS NULL;"));
            Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM account_email_tokens WHERE account_id=@account;"));
            Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM transactional_email_outbox WHERE account_id=@account;"));
        }
        finally { await RemoveFailureTriggerAsync(); }
    }

    [Fact]
    public async Task Duplicate_email_change_target_requires_valid_recovery_code_without_consuming_it()
    {
        var now = DateTimeOffset.UtcNow;
        var validRecoveryCodeHash = Hash("synthetic-email-change-recovery-code");
        await ExecuteAsync("INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash,email_verified) VALUES(NEWID(),N'Synthetic existing owner',1,N'TAKEN@EXAMPLE.INVALID',N'synthetic-existing-hash',0); INSERT INTO account_recovery_codes(account_id,code_hash,created_utc) VALUES(@account,@recoveryHash,@now);");

        Assert.False(await _store.CreateTokenAsync(_account, "change-email", "TAKEN@EXAMPLE.INVALID", Hash("synthetic-invalid-code-attempt"),
            now, now.AddMinutes(30), CancellationToken.None, Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID",
            expectedPasswordHash: "synthetic-old-hash", recoveryCodeHash: Hash("synthetic-invalid-recovery-code")));
        Assert.True(await _store.CreateTokenAsync(_account, "change-email", "TAKEN@EXAMPLE.INVALID", Hash("synthetic-valid-code-attempt"),
            now, now.AddMinutes(30), CancellationToken.None, Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID",
            expectedPasswordHash: "synthetic-old-hash", recoveryCodeHash: validRecoveryCodeHash));

        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM account_recovery_codes WHERE account_id=@account AND code_hash=@recoveryHash AND consumed_utc IS NULL;"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM account_email_tokens WHERE account_id=@account;"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM transactional_email_outbox WHERE account_id=@account;"));
    }

    [Theory]
    [InlineData("reset")]
    [InlineData("change-email")]
    public async Task Notice_failure_rolls_back_token_account_change_and_session_revocation(string purpose)
    {
        var now = DateTimeOffset.UtcNow;
        if (purpose == "reset") await SeedCurrentEmailProofAsync();
        var hash = Hash("synthetic-mutation-failure-" + purpose);
        Assert.True(await _store.CreateTokenAsync(_account, purpose, purpose == "change-email" ? "NEW@EXAMPLE.INVALID" : null, hash, now, now.AddMinutes(30), CancellationToken.None, Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID", expectedPasswordHash: "synthetic-old-hash"));
        var session = await _store.CreateSessionAsync(_account, CancellationToken.None);
        Assert.NotNull(session);
        await InstallFailureTriggerAsync();
        try
        {
            await Assert.ThrowsAsync<SqlException>(() => _store.ApplyEmailTokenAsync(hash, purpose, "synthetic-old-hash", "synthetic-new-hash", now.AddSeconds(1), CancellationToken.None, Message));
            Assert.NotNull(await _store.FindEmailTokenAsync(hash, purpose, now.AddSeconds(2), CancellationToken.None));
            var identity = await _store.FindByAccountIdAsync(_account, CancellationToken.None);
            Assert.NotNull(identity);
            Assert.Equal("synthetic-old-hash", identity.PasswordHash);
            Assert.Equal("SYNTHETIC@EXAMPLE.INVALID", identity.EmailNormalized);
            Assert.NotNull(await _store.ResolveSessionAsync(session.Value.Token, CancellationToken.None));
            Assert.Equal(purpose == "reset" ? 1 : 0,
                await ScalarAsync("SELECT COUNT(*) FROM account_email_proofs WHERE account_id=@account;"));
            Assert.Equal(0, await ScalarAsync("SELECT CONVERT(int,email_verified) FROM accounts WHERE account_id=@account;"));
            Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM transactional_email_outbox;"));
        }
        finally { await RemoveFailureTriggerAsync(); }
    }

    [Fact]
    public async Task Reset_invalidates_other_email_tokens_sessions_clients_grants_and_pending_challenges()
    {
        var now = DateTimeOffset.UtcNow;
        await SeedCurrentEmailProofAsync();
        var reset = Hash("synthetic-reset-token");
        Assert.True(await _store.CreateTokenAsync(_account, "reset", null, reset, now, now.AddMinutes(30), CancellationToken.None, Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID", expectedPasswordHash: "synthetic-old-hash"));
        Assert.True(await _store.CreateTokenAsync(_account, "verify", null, Hash("synthetic-verify-token"), now, now.AddMinutes(30), CancellationToken.None, Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID"));
        Assert.True(await _store.CreateTokenAsync(_account, "change-email", "NEW@EXAMPLE.INVALID", Hash("synthetic-change-token"), now, now.AddMinutes(30), CancellationToken.None, Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID", expectedPasswordHash: "synthetic-old-hash"));
        var session = await _store.CreateSessionAsync(_account, CancellationToken.None);
        Assert.NotNull(session);
        await ExecuteAsync("""
            DECLARE @vault uniqueidentifier=NEWID();
            INSERT INTO vaults(vault_id) VALUES(@vault);
            INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account,@vault,1);
            INSERT INTO desktop_clients(client_id,account_id,vault_id,display_name,token_hash,created_utc,expires_utc)
                VALUES(NEWID(),@account,@vault,N'Synthetic client',HASHBYTES('SHA2_256','synthetic-desktop'),SYSDATETIMEOFFSET(),DATEADD(hour,1,SYSDATETIMEOFFSET()));
            INSERT INTO extension_grants(grant_id,account_id,client_id,scope,created_utc)
                VALUES(NEWID(),@account,N'synthetic-extension',N'vault.read',SYSDATETIMEOFFSET());
            INSERT INTO extension_auth_transactions(transaction_id,client_id,redirect_uri,state,challenge,scope,account_id,expires_utc)
                VALUES(NEWID(),N'synthetic-extension',N'https://example.invalid/',N'synthetic-state',N'synthetic-challenge',N'vault.read',@account,DATEADD(minute,5,SYSDATETIMEOFFSET()));
            INSERT INTO account_login_challenges(challenge_id,account_id,created_utc,expires_utc)
                VALUES(NEWID(),@account,SYSDATETIMEOFFSET(),DATEADD(minute,5,SYSDATETIMEOFFSET()));
            INSERT INTO webauthn_challenges(challenge_id,challenge,purpose,options_json,account_id,created_utc,expires_utc)
                VALUES(NEWID(),0x010203,1,N'{}',@account,SYSDATETIMEOFFSET(),DATEADD(minute,5,SYSDATETIMEOFFSET()));
            INSERT INTO account_recovery_codes(account_id,code_hash,created_utc)
                VALUES(@account,HASHBYTES('SHA2_256','synthetic-recovery'),SYSDATETIMEOFFSET());
            """);
        Assert.True(await _store.ApplyEmailTokenAsync(reset, "reset", "synthetic-old-hash", "synthetic-new-hash", now.AddSeconds(1), CancellationToken.None, Message));
        Assert.Null(await _store.ResolveSessionAsync(session.Value.Token, CancellationToken.None));
        Assert.Equal("synthetic-new-hash", (await _store.FindByAccountIdAsync(_account, CancellationToken.None))!.PasswordHash);
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM account_email_tokens WHERE account_id=@account AND consumed_utc IS NULL;"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM desktop_clients WHERE account_id=@account AND revoked_utc IS NULL;"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM extension_grants WHERE account_id=@account AND revoked_utc IS NULL;"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM extension_auth_transactions WHERE account_id=@account AND consumed_utc IS NULL;"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM account_login_challenges WHERE account_id=@account;"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM webauthn_challenges WHERE account_id=@account;"));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM account_recovery_codes WHERE account_id=@account AND consumed_utc IS NULL;"));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM vault_memberships WHERE account_id=@account AND role=1;"));
    }

    [Fact]
    public async Task Reset_issuance_requires_current_proof_and_limits_emissions_per_account()
    {
        var now = DateTimeOffset.UtcNow;
        await ExecuteAsync("UPDATE accounts SET email_verified=1 WHERE account_id=@account;");
        Assert.False(await _store.CreateTokenAsync(_account, "reset", null, Hash("synthetic-unproven-reset"), now,
            now.AddMinutes(30), CancellationToken.None, Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID",
            expectedPasswordHash: "synthetic-old-hash"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM account_email_tokens WHERE purpose='reset';"));

        await SeedCurrentEmailProofAsync();
        for (var index = 0; index < 3; index++)
        {
            var issued = now.AddMinutes(index * 2);
            Assert.True(await _store.CreateTokenAsync(_account, "reset", null, Hash($"synthetic-reset-{index}"), issued,
                issued.AddMinutes(30), CancellationToken.None, Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID",
                expectedPasswordHash: "synthetic-old-hash"));
        }
        var limitedAt = now.AddMinutes(6);
        Assert.False(await _store.CreateTokenAsync(_account, "reset", null, Hash("synthetic-reset-limited"), limitedAt,
            limitedAt.AddMinutes(30), CancellationToken.None, Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID",
            expectedPasswordHash: "synthetic-old-hash"));
        Assert.Equal(3, await ScalarAsync("SELECT COUNT(*) FROM account_email_tokens WHERE account_id=@account AND purpose='reset';"));
        Assert.Equal(3, await ScalarAsync("SELECT COUNT(*) FROM transactional_email_outbox WHERE account_id=@account;"));
    }

    [Fact]
    public async Task Reset_consumption_rechecks_current_email_proof()
    {
        var now = DateTimeOffset.UtcNow;
        await SeedCurrentEmailProofAsync();
        var hash = Hash("synthetic-reset-lost-proof");
        Assert.True(await _store.CreateTokenAsync(_account, "reset", null, hash, now, now.AddMinutes(30), CancellationToken.None,
            Message, expectedEmail: "SYNTHETIC@EXAMPLE.INVALID", expectedPasswordHash: "synthetic-old-hash"));
        await ExecuteAsync("DELETE FROM account_email_proofs WHERE account_id=@account;");

        Assert.False(await _store.ApplyEmailTokenAsync(hash, "reset", "synthetic-old-hash", "synthetic-new-hash",
            now.AddSeconds(1), CancellationToken.None, Message));
        Assert.Equal("synthetic-old-hash", (await _store.FindByAccountIdAsync(_account, CancellationToken.None))!.PasswordHash);
        Assert.NotNull(await _store.FindEmailTokenAsync(hash, "reset", now.AddSeconds(2), CancellationToken.None));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM account_email_tokens WHERE account_id=@account AND consumed_utc IS NULL;"));
    }

    private Task SeedCurrentEmailProofAsync() => ExecuteAsync("INSERT INTO account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc) VALUES(@account,N'SYNTHETIC@EXAMPLE.INVALID',NEWID(),'verify',SYSDATETIMEOFFSET());");

    private Task InstallFailureTriggerAsync() => ExecuteAsync("EXEC(N'CREATE TRIGGER dbo.pv_test_fail_atomic_email ON dbo.transactional_email_outbox AFTER INSERT AS BEGIN; THROW 51099, ''synthetic atomic email fault'', 1; END;');");
    private Task RemoveFailureTriggerAsync() => ExecuteAsync("DROP TRIGGER IF EXISTS dbo.pv_test_fail_atomic_email;");

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.Add("@account", SqlDbType.UniqueIdentifier).Value = _account;
        if (sql.Contains("@recoveryHash", StringComparison.Ordinal)) command.Parameters.Add("@recoveryHash", SqlDbType.VarBinary, 32).Value = Hash("synthetic-email-change-recovery-code");
        if (sql.Contains("@now", StringComparison.Ordinal)) command.Parameters.Add("@now", SqlDbType.DateTimeOffset).Value = DateTimeOffset.UtcNow;
        await command.ExecuteNonQueryAsync();
    }

    private async Task<int> ScalarAsync(string sql)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.Add("@account", SqlDbType.UniqueIdentifier).Value = _account;
        if (sql.Contains("@recoveryHash", StringComparison.Ordinal)) command.Parameters.Add("@recoveryHash", SqlDbType.VarBinary, 32).Value = Hash("synthetic-email-change-recovery-code");
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }
}
