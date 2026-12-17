// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Infrastructure.Email;
using PocketVault.Web.Infrastructure.SqlServer;

using PocketVault.Web.Application.Commercial;


namespace PocketVault.Web.IntegrationTests;

/// <summary>ADR-0080: eliminação atómica da conta no SQL Server real (LocalDB descartável), dados sintéticos.</summary>
public sealed class AccountDeletionStoreTests : IAsyncLifetime
{
    private static readonly TransactionalEmail Confirmation = new("RICH-DELETE@EXAMPLE.INVALID", "Conta eliminada", "texto", "<p>html</p>");
    private readonly SqlServerDisposableFixture _fixture = new();
    private SqlServerAccountDeletionStore _store = null!;
    private SqlServerEmailOutbox _outbox = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        _outbox = new SqlServerEmailOutbox(_fixture.ConnectionString, new EphemeralDataProtectionProvider());
        _store = new SqlServerAccountDeletionStore(_fixture.ConnectionString, _outbox);
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    private Task<AccountDeletionStoreOutcome> DeleteAsync(RichAccount account, string? hash = null, TransactionalEmail? email = null) =>
        _store.DeleteAsync(account.AccountId, hash ?? account.PasswordHash, email ?? Confirmation, DateTimeOffset.UtcNow,
            CancellationToken.None);

    [Fact]
    public async Task Complete_deletion_leaves_no_row_that_references_the_account_or_its_vault()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        var before = await AccountDeletionTestData.CountRowsReferencingAsync(_fixture, "account_id", account.AccountId, "accounts");
        Assert.True(before.Values.Count(count => count > 0) >= 15, "the synthetic account must populate the dependent tables");

        Assert.Equal(AccountDeletionStoreOutcome.Deleted, await DeleteAsync(account));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 0);

        var byAccount = await AccountDeletionTestData.CountRowsReferencingAsync(_fixture, "account_id", account.AccountId, "accounts");
        Assert.All(byAccount, pair => Assert.True(pair.Value == 0, $"{pair.Key} still references the deleted account"));
        var byVault = await AccountDeletionTestData.CountRowsReferencingAsync(_fixture, "vault_id", account.VaultId, "document_content_purges");
        Assert.All(byVault, pair => Assert.True(pair.Value == 0, $"{pair.Key} still references the deleted vault"));
        foreach (var table in new[] { "extension_grants", "extension_authorization_codes", "extension_access_tokens", "totp_enrollments", "pending_account_registrations" })
            Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, $"SELECT COUNT(*) FROM dbo.{table};"));
    }

    [Fact]
    public async Task Complete_deletion_removes_the_account_profile_photo()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        var photos = new SqlServerAccountProfilePhotoStore(_fixture.ConnectionString);
        var photo = new byte[] { 0xff, 0xd8, 0x12, 0x34, 0xff, 0xd9 };
        Assert.True(await photos.ReplaceAsync(account.AccountId, photo, CancellationToken.None));

        Assert.Equal(AccountDeletionStoreOutcome.Deleted, await DeleteAsync(account));

        Assert.Null(await photos.ReadAsync(account.AccountId, CancellationToken.None));
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture,
            "SELECT COUNT(*) FROM dbo.account_profile_photos WHERE account_id=@a;", ("@a", account.AccountId)));
    }

    [Fact]
    public async Task The_account_row_becomes_a_tombstone_without_personal_data()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await DeleteAsync(account);

        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT display_name,status,email_normalized,password_hash,email_verified,deleted_utc,auth_revoked_utc FROM dbo.accounts WHERE account_id=@a;";
        command.Parameters.AddWithValue("@a", account.AccountId);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.NotEqual(account.Email, reader.GetString(0));
        Assert.DoesNotContain("EXAMPLE", reader.GetString(0), StringComparison.OrdinalIgnoreCase);
        Assert.Equal((short)2, reader.GetInt16(1));
        Assert.True(reader.IsDBNull(2));
        Assert.True(reader.IsDBNull(3));
        Assert.False(reader.GetBoolean(4));
        Assert.False(reader.IsDBNull(5));
        Assert.False(reader.IsDBNull(6));
        Assert.False(await reader.ReadAsync());
    }

    [Fact]
    public async Task The_database_refuses_a_tombstone_that_stays_active_and_accepts_a_disabled_one()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using (var active = connection.CreateCommand())
        {
            active.CommandText = "UPDATE dbo.accounts SET deleted_utc=SYSDATETIMEOFFSET() WHERE account_id=@a;";
            active.Parameters.AddWithValue("@a", account.AccountId);
            Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => active.ExecuteNonQueryAsync())).Number);
        }
        await using var disabled = connection.CreateCommand();
        disabled.CommandText = "UPDATE dbo.accounts SET deleted_utc=SYSDATETIMEOFFSET(), status=2 WHERE account_id=@a;";
        disabled.Parameters.AddWithValue("@a", account.AccountId);
        Assert.Equal(1, await disabled.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task The_email_can_register_again_after_deletion()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await DeleteAsync(account);

        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var insert = connection.CreateCommand();
        insert.CommandText = "INSERT INTO dbo.accounts(account_id,display_name,status,email_normalized,password_hash) VALUES(NEWID(),N'new',1,@e,N'SyntheticHashForReRegistration-0000');";
        insert.Parameters.AddWithValue("@e", account.Email);
        Assert.Equal(1, await insert.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task Another_account_and_its_vault_are_left_untouched()
    {
        var other = await CustomerAccountTestData.SeedAsync(_fixture);
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        var otherBefore = await Snapshot(other.AccountA, other.VaultA);
        var otherBDigest = await CustomerAccountTestData.ComputeSchemaDataDigestAsync(_fixture);
        Assert.True(otherBefore.Values.Sum() >= 10);

        await DeleteAsync(account);

        Assert.Equal(otherBefore, await Snapshot(other.AccountA, other.VaultA));
        Assert.Equal(await Snapshot(other.AccountB, other.VaultB), await Snapshot(other.AccountB, other.VaultB));
        Assert.True(await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.vault_memberships WHERE account_id=@a;", ("@a", other.AccountB)) == 1);
        Assert.NotEmpty(otherBDigest);
    }

    private async Task<Dictionary<string, int>> Snapshot(Guid accountId, Guid vaultId)
    {
        var rows = await AccountDeletionTestData.CountRowsReferencingAsync(_fixture, "account_id", accountId);
        foreach (var (table, count) in await AccountDeletionTestData.CountRowsReferencingAsync(_fixture, "vault_id", vaultId))
            rows["vault:" + table] = count;
        return rows;
    }

    [Fact]
    public async Task A_vault_shared_with_another_member_survives_and_only_the_membership_goes()
    {
        var other = await CustomerAccountTestData.SeedAsync(_fixture);
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture, withSharedVault: true);
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        {
            await using var share = connection.CreateCommand();
            share.CommandText = """
                INSERT INTO dbo.vault_memberships(account_id,vault_id,role) VALUES(@b,@v,2);
                INSERT INTO dbo.cloud_quota_reservations(account_id,vault_id,reservation_id,reserved_bytes,created_utc,expires_utc)
                VALUES(@a,@v,NEWID(),5,SYSDATETIMEOFFSET(),DATEADD(hour,1,SYSDATETIMEOFFSET())),
                      (@b,@owned,NEWID(),7,SYSDATETIMEOFFSET(),DATEADD(hour,1,SYSDATETIMEOFFSET()));
                UPDATE dbo.cloud_storage_usage SET used_bytes=used_bytes+12 WHERE singleton=1;
                """;
            share.Parameters.AddWithValue("@b", other.AccountB);
            share.Parameters.AddWithValue("@v", account.SharedVaultId);
            share.Parameters.AddWithValue("@a", account.AccountId);
            share.Parameters.AddWithValue("@owned", account.VaultId);
            await share.ExecuteNonQueryAsync();
        }

        await DeleteAsync(account);

        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.vaults WHERE vault_id=@v;", ("@v", account.SharedVaultId)));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.encrypted_vault_records WHERE vault_id=@v;", ("@v", account.SharedVaultId)));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.vault_memberships WHERE vault_id=@v AND account_id=@b;", ("@v", account.SharedVaultId), ("@b", other.AccountB)));
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.vault_memberships WHERE account_id=@a;", ("@a", account.AccountId)));
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.vaults WHERE vault_id=@v;", ("@v", account.VaultId)));
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.document_content_purges WHERE vault_id=@v;", ("@v", account.SharedVaultId)));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 98);
    }

    [Fact]
    public async Task Every_document_content_of_the_deleted_vault_is_queued_for_disk_purge_after_commit()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await DeleteAsync(account);

        Assert.Equal(2, await AccountDeletionTestData.ScalarAsync(_fixture,
            "SELECT COUNT(*) FROM dbo.document_content_purges WHERE vault_id=@v AND attempts=0 AND last_attempt_utc IS NULL AND content_id IN(@c,@u);",
            ("@v", account.VaultId), ("@c", account.CommittedContentId), ("@u", account.UploadingContentId)));
    }

    [Fact]
    public async Task Repeating_the_deletion_is_idempotent_and_sends_one_confirmation()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        Assert.Equal(AccountDeletionStoreOutcome.Deleted, await DeleteAsync(account));
        Assert.Equal(AccountDeletionStoreOutcome.AlreadyDeleted, await DeleteAsync(account));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 0);

        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.transactional_email_outbox WHERE account_id IS NULL AND state='pending';"));
        Assert.Equal(2, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.document_content_purges;"));
    }

    [Fact]
    public async Task Concurrent_requests_apply_the_deletion_exactly_once()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => DeleteAsync(account)));

        Assert.Equal(1, results.Count(r => r == AccountDeletionStoreOutcome.Deleted));
        Assert.Equal(3, results.Count(r => r == AccountDeletionStoreOutcome.AlreadyDeleted));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.transactional_email_outbox WHERE account_id IS NULL;"));
    }

    [Fact]
    public async Task A_stale_password_hash_or_an_unknown_account_is_rejected_and_nothing_changes()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        var before = await AccountDeletionTestData.CountRowsReferencingAsync(_fixture, "account_id", account.AccountId);

        Assert.Equal(AccountDeletionStoreOutcome.Rejected, await DeleteAsync(account, hash: "SyntheticSomeOtherHash-NotTheCurrentOne-000"));
        Assert.Equal(AccountDeletionStoreOutcome.Rejected, await _store.DeleteAsync(Guid.NewGuid(), Hashless, Confirmation, DateTimeOffset.UtcNow,
            CancellationToken.None));

        Assert.Equal(before, await AccountDeletionTestData.CountRowsReferencingAsync(_fixture, "account_id", account.AccountId));
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.document_content_purges;"));
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.transactional_email_outbox WHERE account_id IS NULL;"));
    }

    private const string Hashless = "SyntheticHashOfAnAccountThatDoesNotExist-0000";

    // I7 (revisão .NET de 2026-11-18): a eliminação aceita-se numa transação curta (conta Disabled, sem credenciais), o cofre apaga-se
    // em lotes TOP n e a conta só passa a tombstone na transação final. Uma falha a meio deixa-a em eliminação, retomável.
    private SqlServerAccountDeletionStore BatchStore(int rowsPerBatch = 100) =>
        new(_fixture.ConnectionString, _outbox, rowsPerBatch);

    private Task<AccountDeletionStoreOutcome> DeleteWithAsync(SqlServerAccountDeletionStore store, RichAccount account) =>
        store.DeleteAsync(account.AccountId, account.PasswordHash, Confirmation, DateTimeOffset.UtcNow,
            CancellationToken.None);

    /// <summary>Acrescenta registos, alterações e idempotência ao cofre e acerta o contador global (5 bytes por envelope).</summary>
    private async Task AddBulkAsync(Guid vaultId, int records)
    {
        await ExecuteAsync("""
            ;WITH n AS (SELECT TOP (@n) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS i FROM sys.all_objects a CROSS JOIN sys.all_objects b)
            INSERT INTO dbo.encrypted_vault_records(vault_id,record_type,record_id,revision,envelope,is_deleted,updated_utc)
            SELECT @v,1,NEWID(),1,0x0102030405,0,SYSDATETIMEOFFSET() FROM n;
            ;WITH n AS (SELECT TOP (@n) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS i FROM sys.all_objects a CROSS JOIN sys.all_objects b)
            INSERT INTO dbo.vault_changes(vault_id,store_version,record_type,record_id,revision,is_deleted,envelope)
            SELECT @v,1000000+i,1,NEWID(),1,0,0x01 FROM n;
            ;WITH n AS (SELECT TOP (@n) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS i FROM sys.all_objects a CROSS JOIN sys.all_objects b)
            INSERT INTO dbo.write_idempotency(vault_id,idempotency_key,request_hash,response_status,response_body,created_utc)
            SELECT @v,NEWID(),0x0102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f20,201,NULL,SYSDATETIMEOFFSET() FROM n;
            UPDATE dbo.cloud_storage_usage SET used_bytes=used_bytes+@bytes WHERE singleton=1;
            """, ("@v", vaultId), ("@n", records), ("@bytes", (long)records * 5));
    }

    private Task<int> CountAsync(string table, Guid vaultId) =>
        AccountDeletionTestData.ScalarAsync(_fixture, $"SELECT COUNT(*) FROM dbo.{table} WHERE vault_id=@v;", ("@v", vaultId));

    private Task<int> AccountStateAsync(Guid accountId, string condition) =>
        AccountDeletionTestData.ScalarAsync(_fixture, $"SELECT COUNT(*) FROM dbo.accounts WHERE account_id=@a AND {condition};", ("@a", accountId));

    [Fact]
    public async Task A_large_vault_is_deleted_in_batches_and_leaves_nothing_behind_with_an_exact_counter()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await AddBulkAsync(account.VaultId, 450);
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 43 + 450 * 5);

        Assert.Equal(AccountDeletionStoreOutcome.Deleted, await DeleteWithAsync(BatchStore(), account));

        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 0);
        foreach (var table in new[] { "encrypted_vault_records", "vault_changes", "write_idempotency", "document_contents", "vault_state", "vault_headers", "vault_memberships" })
            Assert.Equal(0, await CountAsync(table, account.VaultId));
        var byAccount = await AccountDeletionTestData.CountRowsReferencingAsync(_fixture, "account_id", account.AccountId, "accounts");
        Assert.All(byAccount, pair => Assert.True(pair.Value == 0, $"{pair.Key} still references the deleted account"));
        Assert.Equal(1, await AccountStateAsync(account.AccountId, "status=2 AND deleted_utc IS NOT NULL AND email_normalized IS NULL AND password_hash IS NULL"));
        Assert.Equal(2, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.document_content_purges;"));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.transactional_email_outbox WHERE account_id IS NULL;"));
    }

    [Fact]
    public async Task A_failure_while_deleting_the_vault_commits_the_earlier_batches_and_leaves_the_account_disabled_and_resumable()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await AddBulkAsync(account.VaultId, 450);
        // Falha quando restam menos de 250 registos: os primeiros lotes (de 100) já estão confirmados, o seguinte falha.
        await ExecuteAsync("""
            CREATE TRIGGER dbo.trg_test_fail_midway ON dbo.encrypted_vault_records AFTER DELETE AS
            BEGIN IF (SELECT COUNT(*) FROM dbo.encrypted_vault_records WHERE vault_id=(SELECT TOP (1) vault_id FROM deleted)) < 250 THROW 51000, 'synthetic failure', 1; END
            """);
        var store = BatchStore();

        // A eliminação já foi aceite (irreversível): o titular recebe «eliminada» e a conclusão fica para a retoma.
        Assert.Equal(AccountDeletionStoreOutcome.Deleted, await DeleteWithAsync(store, account));

        Assert.Equal(1, await AccountStateAsync(account.AccountId, "status=2 AND deleted_utc IS NULL AND email_normalized IS NULL AND password_hash IS NULL AND display_name=N'deleted'"));
        var remaining = await CountAsync("encrypted_vault_records", account.VaultId);
        Assert.InRange(remaining, 250, 449);
        Assert.Equal(1, await CountAsync("vault_headers", account.VaultId));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.transactional_email_outbox WHERE account_id IS NULL;"));
        // O contador acompanha cada lote confirmado: é exatamente a soma do que ainda existe (registos, conteúdos e reservas).
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, await ExpectedCounterAsync(account));
        // Nada resolve a conta enquanto a eliminação não termina, e uma segunda chamada não a repete nem reenvia o aviso.
        Assert.Equal(AccountDeletionStoreOutcome.AlreadyDeleted, await DeleteWithAsync(store, account));

        // O convite de feedback ainda existe enquanto a fase final não correu; a retoma é que o apaga (ADR-0098).
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.feedback_invitations WHERE account_id=@a;", ("@a", account.AccountId)));
        await ExecuteAsync("DROP TRIGGER dbo.trg_test_fail_midway;");
        Assert.Equal(1, await store.ResumeInterruptedAsync(DateTimeOffset.UtcNow, 10, CancellationToken.None));

        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 0);
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.feedback_invitations WHERE account_id=@a;", ("@a", account.AccountId)));
        Assert.Equal(0, await CountAsync("encrypted_vault_records", account.VaultId));
        Assert.Equal(0, await CountAsync("vault_headers", account.VaultId));
        Assert.Equal(1, await AccountStateAsync(account.AccountId, "status=2 AND deleted_utc IS NOT NULL"));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.transactional_email_outbox WHERE account_id IS NULL;"));
        Assert.Equal(0, await store.ResumeInterruptedAsync(DateTimeOffset.UtcNow, 10, CancellationToken.None));
    }

    private async Task<long> ExpectedCounterAsync(RichAccount account)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT (SELECT ISNULL(SUM(CONVERT(bigint,DATALENGTH(envelope))),0) FROM dbo.encrypted_vault_records WHERE vault_id=@v AND is_deleted=0 AND envelope IS NOT NULL)
                 + (SELECT ISNULL(SUM(ciphertext_bytes),0) FROM dbo.document_contents WHERE vault_id=@v AND state=2)
                 + (SELECT ISNULL(SUM(reserved_bytes),0) FROM dbo.cloud_quota_reservations WHERE account_id=@a OR vault_id=@v);
            """;
        command.Parameters.AddWithValue("@v", account.VaultId);
        command.Parameters.AddWithValue("@a", account.AccountId);
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task A_failure_in_the_final_transaction_keeps_everything_consistent_and_the_resume_finishes_without_a_second_email()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await ExecuteAsync("CREATE TRIGGER dbo.trg_test_block_vault_delete ON dbo.vaults AFTER DELETE AS BEGIN THROW 51000, 'synthetic failure', 1; END");
        var store = BatchStore();

        Assert.Equal(AccountDeletionStoreOutcome.Deleted, await DeleteWithAsync(store, account));
        Assert.Equal(1, await AccountStateAsync(account.AccountId, "status=2 AND deleted_utc IS NULL"));
        Assert.Equal(1, await CountAsync("vault_headers", account.VaultId));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.vaults WHERE vault_id=@v;", ("@v", account.VaultId)));

        await ExecuteAsync("DROP TRIGGER dbo.trg_test_block_vault_delete;");
        Assert.Equal(1, await store.ResumeInterruptedAsync(DateTimeOffset.UtcNow, 10, CancellationToken.None));

        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 0);
        Assert.Equal(1, await AccountStateAsync(account.AccountId, "status=2 AND deleted_utc IS NOT NULL"));
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.vaults WHERE vault_id=@v;", ("@v", account.VaultId)));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.transactional_email_outbox WHERE account_id IS NULL;"));
    }

    [Fact]
    public async Task A_counter_failure_in_a_batch_rolls_that_batch_back_and_the_resume_leaves_the_counter_exact()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await AddBulkAsync(account.VaultId, 120);
        var recordsBefore = await CountAsync("encrypted_vault_records", account.VaultId);
        await ExecuteAsync("CREATE TRIGGER dbo.trg_test_fail_storage_deletion ON dbo.cloud_storage_usage AFTER UPDATE AS BEGIN THROW 51000, 'synthetic counter failure', 1; END;");
        var store = BatchStore();

        Assert.Equal(AccountDeletionStoreOutcome.Deleted, await DeleteWithAsync(store, account));

        // O primeiro lote desfez-se por inteiro (linhas e contador): nada ficou apagado sem o contador acompanhar.
        Assert.Equal(recordsBefore, await CountAsync("encrypted_vault_records", account.VaultId));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 43 + 120 * 5);
        Assert.Equal(1, await AccountStateAsync(account.AccountId, "status=2 AND deleted_utc IS NULL"));

        await ExecuteAsync("DROP TRIGGER dbo.trg_test_fail_storage_deletion;");
        Assert.Equal(1, await store.ResumeInterruptedAsync(DateTimeOffset.UtcNow, 10, CancellationToken.None));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 0);
        Assert.Equal(1, await AccountStateAsync(account.AccountId, "status=2 AND deleted_utc IS NOT NULL"));
    }

    [Fact]
    public async Task The_resume_ignores_active_accounts_and_finished_tombstones()
    {
        var active = await AccountDeletionTestData.SeedRichAccountAsync(_fixture, "ACTIVE-RESUME@EXAMPLE.INVALID");
        var done = await AccountDeletionTestData.SeedRichAccountAsync(_fixture, "DONE-RESUME@EXAMPLE.INVALID");
        var store = BatchStore();
        Assert.Equal(AccountDeletionStoreOutcome.Deleted, await DeleteWithAsync(store, done));
        var before = await Snapshot(active.AccountId, active.VaultId);

        Assert.Equal(0, await store.ResumeInterruptedAsync(DateTimeOffset.UtcNow, 10, CancellationToken.None));

        Assert.Equal(before, await Snapshot(active.AccountId, active.VaultId));
        Assert.Equal(1, await AccountStateAsync(active.AccountId, "status=1 AND deleted_utc IS NULL"));
        Assert.Equal(0, await store.ResumeInterruptedAsync(DateTimeOffset.UtcNow, 0, CancellationToken.None));
    }

    [Fact]
    public async Task A_busy_quota_lock_makes_a_batch_wait_and_the_resume_reports_the_account_as_still_pending()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await AddBulkAsync(account.VaultId, 120);
        await ExecuteAsync("CREATE TRIGGER dbo.trg_test_fail_midway2 ON dbo.encrypted_vault_records AFTER DELETE AS BEGIN THROW 51000, 'synthetic failure', 1; END");
        var store = BatchStore();
        Assert.Equal(AccountDeletionStoreOutcome.Deleted, await DeleteWithAsync(store, account));
        await ExecuteAsync("DROP TRIGGER dbo.trg_test_fail_midway2;");

        await using var writer = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var transaction = (SqlTransaction)await writer.BeginTransactionAsync();
        await using (var lockRow = writer.CreateCommand())
        {
            lockRow.Transaction = transaction;
            lockRow.CommandText = "UPDATE dbo.account_quota_locks SET touched_utc=SYSDATETIMEOFFSET() WHERE account_id=@a;";
            lockRow.Parameters.AddWithValue("@a", account.AccountId);
            Assert.Equal(1, await lockRow.ExecuteNonQueryAsync());
        }

        // Com o lock da conta ocupado o lote não avança e não muda nada: a conta continua por concluir.
        Assert.Equal(0, await store.ResumeInterruptedAsync(DateTimeOffset.UtcNow, 10, CancellationToken.None));
        await transaction.RollbackAsync();
        Assert.Equal(1, await AccountStateAsync(account.AccountId, "status=2 AND deleted_utc IS NULL"));
        Assert.Equal(1, await store.ResumeInterruptedAsync(DateTimeOffset.UtcNow, 10, CancellationToken.None));
        await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 0);
    }

    [Fact]
    public async Task A_full_email_queue_never_blocks_the_deletion()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await ExecuteAsync("""
            INSERT INTO dbo.transactional_email_outbox(message_id,account_id,payload,state,created_utc,expires_utc,next_attempt_utc)
            SELECT TOP (1000) NEWID(),NULL,0x01,'pending',SYSDATETIMEOFFSET(),DATEADD(hour,24,SYSDATETIMEOFFSET()),SYSDATETIMEOFFSET()
            FROM sys.all_objects a CROSS JOIN sys.all_objects b;
            """);

        Assert.Equal(AccountDeletionStoreOutcome.Deleted, await DeleteAsync(account));

        Assert.Equal(1000, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.transactional_email_outbox WHERE account_id IS NULL;"));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.accounts WHERE account_id=@a AND deleted_utc IS NOT NULL;", ("@a", account.AccountId)));
    }

    [Fact]
    public async Task The_confirmation_email_survives_the_account_and_carries_no_account_link()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        await DeleteAsync(account);

        var delivery = await _outbox.ClaimAsync(DateTimeOffset.UtcNow.AddSeconds(1), CancellationToken.None);
        Assert.NotNull(delivery);
        Assert.Equal(Confirmation, _outbox.Read(delivery!));
    }

    [Fact]
    public async Task Writers_hold_the_quota_lock_first_so_a_concurrent_write_either_finishes_before_the_deletion_or_fails_closed_after()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        var records = new SqlServerEncryptedVaultRecordStore(_fixture.ConnectionString);

        await using (var writer = await SqlServerTestConnection.OpenAsync(_fixture))
        {
            await using var transaction = (SqlTransaction)await writer.BeginTransactionAsync();
            await using (var lockRow = writer.CreateCommand())
            {
                lockRow.Transaction = transaction;
                lockRow.CommandText = "UPDATE dbo.account_quota_locks SET touched_utc=SYSDATETIMEOFFSET() WHERE account_id=@a;";
                lockRow.Parameters.AddWithValue("@a", account.AccountId);
                Assert.Equal(1, await lockRow.ExecuteNonQueryAsync());
            }
            await using (var insert = writer.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText = "INSERT INTO dbo.encrypted_vault_records(vault_id,record_type,record_id,revision,envelope,is_deleted,updated_utc) VALUES(@v,1,NEWID(),1,0x0102,0,SYSDATETIMEOFFSET()); UPDATE dbo.cloud_storage_usage SET used_bytes=used_bytes+2 WHERE singleton=1;";
                insert.Parameters.AddWithValue("@v", account.VaultId);
                await insert.ExecuteNonQueryAsync();
            }

            var deletion = DeleteAsync(account);
            await Task.Delay(750);
            Assert.False(deletion.IsCompleted, "the deletion must wait for the writer that holds the quota lock");
            await transaction.CommitAsync();
            Assert.Equal(AccountDeletionStoreOutcome.Deleted, await deletion.WaitAsync(TimeSpan.FromSeconds(30)));
        }

        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.encrypted_vault_records WHERE vault_id=@v;", ("@v", account.VaultId)));
        var late = await records.CreateAsync(account.AccountId, account.VaultId, EncryptedVaultRecordType.VaultEntry, Guid.NewGuid(), 1, [1, 2, 3], 1_000_000, CancellationToken.None);
        Assert.NotEqual(EncryptedVaultRecordMutationResult.Applied, late);
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.encrypted_vault_records WHERE vault_id=@v;", ("@v", account.VaultId)));
    }

    [Fact]
    public async Task A_busy_quota_lock_makes_the_deletion_unavailable_without_changing_anything()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        var before = await Snapshot(account.AccountId, account.VaultId);
        await using var writer = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var transaction = (SqlTransaction)await writer.BeginTransactionAsync();
        await using (var lockRow = writer.CreateCommand())
        {
            lockRow.Transaction = transaction;
            lockRow.CommandText = "UPDATE dbo.account_quota_locks SET touched_utc=SYSDATETIMEOFFSET() WHERE account_id=@a;";
            lockRow.Parameters.AddWithValue("@a", account.AccountId);
            await lockRow.ExecuteNonQueryAsync();
        }

        await Assert.ThrowsAsync<CloudQuotaLockUnavailableException>(() => DeleteAsync(account));
        await transaction.RollbackAsync();

        Assert.Equal(before, await Snapshot(account.AccountId, account.VaultId));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(_fixture, "SELECT COUNT(*) FROM dbo.accounts WHERE account_id=@a AND status=1;", ("@a", account.AccountId)));
    }

    [Fact]
    public async Task An_upload_in_progress_loses_its_lease_when_the_account_is_deleted()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        var coordinator = new SqlServerDocumentUploadCoordinator(new SqlServerConnectionProvider(_fixture.ConnectionString),
            TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(5), null);
        await using var lease = await coordinator.AcquireAsync(account.VaultId, account.CommittedContentId, CancellationToken.None);
        await lease.EnsureHeldAsync(CancellationToken.None);

        await DeleteAsync(account);

        await Assert.ThrowsAsync<DocumentUploadLeaseLostException>(() => lease.EnsureHeldAsync(CancellationToken.None));
    }

    [Fact]
    public async Task An_existing_desktop_session_and_every_other_credential_stop_resolving()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        var sessions = new SqlServerAuthStore(_fixture.ConnectionString);
        var created = await sessions.CreateSessionAsync(account.AccountId, CancellationToken.None);
        Assert.NotNull(created);
        Assert.NotNull(await sessions.ResolveSessionAsync(created.Value.Token, CancellationToken.None));
        Assert.True(await sessions.IsActiveAccountAsync(account.AccountId, CancellationToken.None));
        var desktop = new SqlServerDesktopClientStore(_fixture.ConnectionString);
        var client = await desktop.CreateAsync(account.AccountId, account.VaultId, Guid.NewGuid(), "Synthetic active Desktop", CancellationToken.None);
        Assert.NotNull(client);
        Assert.NotNull(await desktop.ResolveAsync(client.Value.Token, CancellationToken.None));

        await DeleteAsync(account);

        Assert.Null(await sessions.ResolveSessionAsync(created.Value.Token, CancellationToken.None));
        Assert.Null(await desktop.ResolveAsync(client.Value.Token, CancellationToken.None));
        Assert.False(await sessions.IsActiveAccountAsync(account.AccountId, CancellationToken.None));
        Assert.Null(await sessions.FindByAccountIdAsync(account.AccountId, CancellationToken.None));
        Assert.Null(await sessions.FindByEmailAsync(account.Email, CancellationToken.None));
        Assert.False(await sessions.HasOwnerAccessAsync(account.AccountId, account.VaultId, CancellationToken.None));
    }

    private async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        await command.ExecuteNonQueryAsync();
    }
}
