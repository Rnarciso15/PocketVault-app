// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using PocketVault.Web.Infrastructure.SqlServer;
using System.IO;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerSchemaMigrationTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();

    public Task InitializeAsync() => _fixture.InitializeAsync();

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public void Explicit_migration_history_includes_snapshot_record_integrity()
    {
        Assert.Contains("20261025_snapshot_record_cascade", SqlServerAuthSchemaMigrator.GetMigrationIds());
        Assert.Contains("20261103_desktop_account_auth", SqlServerAuthSchemaMigrator.GetMigrationIds());
    }

    [Fact]
    public async Task Explicit_migration_creates_all_tables_and_readiness_accepts_the_schema()
    {
        var provider = new SqlServerConnectionProvider(_fixture.ConnectionString);
        await new SqlServerAuthSchemaMigrator(provider).MigrateAsync();

        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped = 0;";
        Assert.Equal(SqlServerSchemaContract.RequiredTableNames.Count, (int)(await command.ExecuteScalarAsync())!);

        var checker = new SqlServerAuthSchemaReadinessChecker(provider);
        await using var lease = await checker.AcquireServingLeaseAsync(requireLeastPrivilege: false);
        Assert.True(lease.IsHealthy);
    }

    [Fact]
    public async Task Cloud_storage_backfill_counts_only_live_data_and_all_reservations_and_is_repeatable()
    {
        var migrator = new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString));
        await migrator.MigrateAsync();
        var account = Guid.NewGuid();
        var vault = Guid.NewGuid();
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                INSERT INTO dbo.accounts(account_id,display_name,status) VALUES(@account,N'Synthetic backfill',1);
                INSERT INTO dbo.vaults(vault_id) VALUES(@vault);
                INSERT INTO dbo.vault_memberships(account_id,vault_id,role) VALUES(@account,@vault,1);
                INSERT INTO dbo.encrypted_vault_records(vault_id,record_type,record_id,revision,envelope,is_deleted,updated_utc)
                VALUES(@vault,1,NEWID(),1,@envelope,0,@now),(@vault,1,NEWID(),2,NULL,1,@now);
                INSERT INTO dbo.document_contents(vault_id,content_id,state,total_chunks,total_plaintext_bytes,ciphertext_bytes,header,created_utc,committed_utc)
                VALUES(@vault,NEWID(),2,1,1,13,0x01,@now,@now),
                      (@vault,NEWID(),1,1,1,NULL,NULL,@now,NULL),
                      (@vault,NEWID(),3,1,1,NULL,NULL,@now,NULL);
                INSERT INTO dbo.cloud_quota_reservations(account_id,vault_id,reservation_id,reserved_bytes,created_utc,expires_utc)
                VALUES(@account,@vault,NEWID(),17,DATEADD(day,-2,@now),DATEADD(day,1,@now)),
                      (@account,@vault,NEWID(),19,DATEADD(day,-2,@now),DATEADD(day,-1,@now));
                UPDATE dbo.cloud_storage_usage SET used_bytes=NULL WHERE singleton=1;
                """;
            command.Parameters.AddWithValue("@account", account);
            command.Parameters.AddWithValue("@vault", vault);
            command.Parameters.AddWithValue("@envelope", new byte[11]);
            command.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow);
            await command.ExecuteNonQueryAsync();
        }

        var before = await CustomerAccountTestData.ComputeSchemaDataDigestAsync(_fixture);
        for (var repeat = 0; repeat < 2; repeat++)
        {
            await migrator.MigrateAsync();
            await CustomerAccountTestData.AssertStorageCounterAsync(_fixture, 60);
            Assert.Equal(before, await CustomerAccountTestData.ComputeSchemaDataDigestAsync(_fixture));
            await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT
                    (SELECT COUNT(*) FROM dbo.encrypted_vault_records WHERE vault_id=@vault AND is_deleted=0 AND DATALENGTH(envelope)=11),
                    (SELECT COUNT(*) FROM dbo.encrypted_vault_records WHERE vault_id=@vault AND is_deleted=1 AND envelope IS NULL),
                    (SELECT COUNT(*) FROM dbo.document_contents WHERE vault_id=@vault AND state=1),
                    (SELECT COUNT(*) FROM dbo.document_contents WHERE vault_id=@vault AND state=2 AND ciphertext_bytes=13),
                    (SELECT COUNT(*) FROM dbo.document_contents WHERE vault_id=@vault AND state=3),
                    (SELECT COUNT(*) FROM dbo.cloud_quota_reservations WHERE vault_id=@vault AND reserved_bytes=17 AND expires_utc>SYSDATETIMEOFFSET()),
                    (SELECT COUNT(*) FROM dbo.cloud_quota_reservations WHERE vault_id=@vault AND reserved_bytes=19 AND expires_utc<SYSDATETIMEOFFSET());
                """;
            command.Parameters.AddWithValue("@vault", vault);
            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            for (var ordinal = 0; ordinal < 7; ordinal++) Assert.Equal(1, reader.GetInt32(ordinal));
        }
    }

    [Fact]
    public async Task Explicit_migration_is_idempotent()
    {
        var migrator = new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString));
        await migrator.MigrateAsync();
        await migrator.MigrateAsync();

        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM web_schema_migrations;";
        Assert.Equal(SqlServerAuthSchemaMigrator.GetMigrationIds().Count, (int)(await command.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Explicit_migration_preserves_existing_customer_accounts_and_memberships()
    {
        var seeded = await CustomerAccountTestData.SeedAsync(_fixture);
        Assert.NotEqual(seeded.AccountA, seeded.AccountB);
        Assert.NotEqual(seeded.VaultA, seeded.VaultB);
        Assert.False(await HasMembershipAsync(seeded.AccountWithoutVault));

        var before = await CustomerAccountTestData.ComputeSchemaDataDigestAsync(_fixture);
        try
        {
            await RevertB1SchemaForTestAsync();
            var migrator = new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString));
            await migrator.MigrateAsync();
            await migrator.MigrateAsync();
            var after = await CustomerAccountTestData.ComputeSchemaDataDigestAsync(_fixture);

            Assert.True(System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(before, after),
                "Synthetic account/vault schema data changed after repeating the explicit migration.");
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(before);
        }
    }

    [Fact]
    public async Task Activity_migration_failure_rolls_back_schema_and_history_then_can_be_retried()
    {
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "DELETE FROM web_schema_migrations WHERE migration_id=N'20261024_document_upload_activity'; DROP INDEX ix_document_contents_upload_activity ON document_contents; ALTER TABLE document_contents DROP CONSTRAINT DF_document_contents_last_activity_utc; ALTER TABLE document_contents DROP COLUMN last_activity_utc;";
            await command.ExecuteNonQueryAsync();
        }
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "CREATE TRIGGER pv_test_fail_activity_migration ON DATABASE FOR ALTER_TABLE AS BEGIN ;THROW 51099, 'synthetic migration fault', 1; END;";
            await command.ExecuteNonQueryAsync();
        }

        var migrator = new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString));
        try
        {
            await Assert.ThrowsAsync<SqlException>(() => migrator.MigrateAsync());
            await using var verify = await SqlServerTestConnection.OpenAsync(_fixture);
            await using var check = verify.CreateCommand();
            check.CommandText = "SELECT IIF(COL_LENGTH(N'dbo.document_contents',N'last_activity_utc') IS NULL,1,0), COUNT(*) FROM web_schema_migrations WHERE migration_id=N'20261024_document_upload_activity';";
            await using var reader = await check.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(1, reader.GetInt32(0));
            Assert.Equal(0, reader.GetInt32(1));
        }
        finally
        {
            await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
            await using var cleanup = connection.CreateCommand();
            cleanup.CommandText = "DROP TRIGGER IF EXISTS pv_test_fail_activity_migration ON DATABASE;";
            await cleanup.ExecuteNonQueryAsync();
        }

        await migrator.MigrateAsync();
        await using var finalConnection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var finalCheck = finalConnection.CreateCommand();
        finalCheck.CommandText = "SELECT COUNT(*) FROM web_schema_migrations WHERE migration_id=N'20261024_document_upload_activity';";
        Assert.Equal(1, Convert.ToInt32(await finalCheck.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task Activity_migration_rejects_an_incompatible_partial_index_without_recording_success()
    {
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "DELETE FROM web_schema_migrations WHERE migration_id=N'20261024_document_upload_activity'; DROP INDEX ix_document_contents_upload_activity ON document_contents; CREATE INDEX ix_document_contents_upload_activity ON document_contents(state,content_id);";
            await command.ExecuteNonQueryAsync();
        }

        var migrator = new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString));
        await Assert.ThrowsAsync<SqlException>(() => migrator.MigrateAsync());

        await using var verify = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var check = verify.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM web_schema_migrations WHERE migration_id=N'20261024_document_upload_activity';";
        Assert.Equal(0, Convert.ToInt32(await check.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task Applied_migration_history_does_not_hide_an_incompatible_upload_schema()
    {
        var provider = new SqlServerConnectionProvider(_fixture.ConnectionString);
        await new SqlServerAuthSchemaMigrator(provider).MigrateAsync();
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "DROP INDEX ix_document_contents_upload_activity ON document_contents; CREATE INDEX ix_document_contents_upload_activity ON document_contents(state,content_id);";
            await command.ExecuteNonQueryAsync();
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => new SqlServerAuthSchemaMigrator(provider).MigrateAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => new SqlServerAuthSchemaReadinessChecker(provider)
            .AcquireServingLeaseAsync(requireLeastPrivilege: false));
    }

    [Fact]
    public async Task Applied_migration_history_rejects_a_semantically_weaker_quota_check()
    {
        var provider = new SqlServerConnectionProvider(_fixture.ConnectionString);
        await new SqlServerAuthSchemaMigrator(provider).MigrateAsync();
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "ALTER TABLE cloud_quota_reservations DROP CONSTRAINT CK_cloud_quota_reservations_bytes; ALTER TABLE cloud_quota_reservations ADD CONSTRAINT CK_cloud_quota_reservations_bytes CHECK(reserved_bytes > 0 OR reserved_bytes < 0);";
            await command.ExecuteNonQueryAsync();
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => new SqlServerAuthSchemaMigrator(provider).MigrateAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => new SqlServerAuthSchemaReadinessChecker(provider)
            .AcquireServingLeaseAsync(requireLeastPrivilege: false));
    }

    [Fact]
    public async Task Invalid_activity_index_does_not_record_the_migration_as_applied()
    {
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "DELETE FROM web_schema_migrations WHERE migration_id=N'20261024_document_upload_activity'; DROP INDEX ix_document_contents_upload_activity ON document_contents; CREATE INDEX ix_document_contents_upload_activity ON document_contents(state,last_activity_utc,created_utc) INCLUDE(vault_id,content_id,cleanup_attempted_utc);";
            await command.ExecuteNonQueryAsync();
        }

        await Assert.ThrowsAsync<SqlException>(() => new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync());

        await using var verify = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var check = verify.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM web_schema_migrations WHERE migration_id=N'20261024_document_upload_activity';";
        Assert.Equal(0, Convert.ToInt32(await check.ExecuteScalarAsync()));
    }

    private async Task RevertB1SchemaForTestAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM web_schema_migrations WHERE migration_id IN(N'20261023_cloud_quota_reservations',N'20261024_document_upload_activity'); DROP INDEX ix_document_contents_upload_activity ON document_contents; ALTER TABLE document_contents DROP CONSTRAINT DF_document_contents_last_activity_utc; ALTER TABLE document_contents DROP COLUMN last_activity_utc; DROP TABLE cloud_quota_reservations;";
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Explicit_migration_does_not_reset_or_consume_owner_bootstrap_state()
    {
        await CustomerAccountTestData.SeedAsync(_fixture);
        var before = await ReadBootstrapConsumedUtcAsync();
        Assert.NotNull(before);

        var migrator = new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString));
        await migrator.MigrateAsync();
        await migrator.MigrateAsync();
        var after = await ReadBootstrapConsumedUtcAsync();

        Assert.Equal(before, after);
    }

    private async Task<bool> HasMembershipAsync(Guid accountId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT IIF(EXISTS(SELECT 1 FROM vault_memberships WHERE account_id=@account),1,0);";
        command.Parameters.AddWithValue("@account", accountId);
        return (int)(await command.ExecuteScalarAsync())! == 1;
    }

    private async Task<DateTimeOffset?> ReadBootstrapConsumedUtcAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT consumed_utc FROM bootstrap_state WHERE singleton=1;";
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? null : (DateTimeOffset)value;
    }

    [Fact]
    public async Task Explicit_migration_rejects_unknown_history_without_applying_known_migrations()
    {
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "CREATE TABLE web_schema_migrations(migration_id nvarchar(200) PRIMARY KEY, applied_utc datetimeoffset NOT NULL); INSERT INTO web_schema_migrations VALUES(N'unknown_version', SYSDATETIMEOFFSET());";
            await command.ExecuteNonQueryAsync();
        }

        var migrator = new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString));
        await Assert.ThrowsAsync<InvalidOperationException>(() => migrator.MigrateAsync());

        await using var verify = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var count = verify.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0;";
        Assert.Equal(1, (int)(await count.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Administrative_and_commercial_history_rejects_mutation()
    {
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        var auditId = Guid.NewGuid();
        var administratorId = Guid.NewGuid();
        await using (var insert = connection.CreateCommand())
        {
            insert.CommandText = "INSERT INTO admin_auth_audit(audit_id,administrator_id,event_type,at_utc) VALUES(@audit,NULL,N'test',SYSDATETIMEOFFSET()); INSERT INTO commercial_catalog_versions(version,payload,administrator_id,published_utc,reason) VALUES(1,N'{\"Version\":1}',@admin,SYSDATETIMEOFFSET(),N'test');";
            insert.Parameters.AddWithValue("@audit", auditId);
            insert.Parameters.AddWithValue("@admin", administratorId);
            await insert.ExecuteNonQueryAsync();
        }

        await using var mutateAudit = connection.CreateCommand();
        mutateAudit.CommandText = "UPDATE admin_auth_audit SET event_type=N'changed' WHERE audit_id=@id;";
        mutateAudit.Parameters.AddWithValue("@id", auditId);
        await Assert.ThrowsAsync<SqlException>(() => mutateAudit.ExecuteNonQueryAsync());

        await using var mutateVersion = connection.CreateCommand();
        mutateVersion.CommandText = "UPDATE commercial_catalog_versions SET reason=N'changed' WHERE version=1;";
        await Assert.ThrowsAsync<SqlException>(() => mutateVersion.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task Synthetic_database_backup_can_restore_schema_and_data()
    {
        var databaseName = _fixture.DatabaseName;
        Assert.StartsWith("PocketVaultTest_", databaseName, StringComparison.Ordinal);
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        var backupPath = Path.Combine(Path.GetTempPath(), $"{databaseName}_{Guid.NewGuid():N}.bak");
        var builder = new SqlConnectionStringBuilder(_fixture.ConnectionString) { InitialCatalog = "master" };
        var marker = Guid.NewGuid();

        try
        {
            await using (var setup = await SqlServerTestConnection.OpenAsync(_fixture))
            await using (var command = setup.CreateCommand())
            {
                command.CommandText = "CREATE TABLE backup_restore_probe(marker uniqueidentifier NOT NULL PRIMARY KEY); INSERT INTO backup_restore_probe(marker) VALUES(@marker);";
                command.Parameters.AddWithValue("@marker", marker);
                await command.ExecuteNonQueryAsync();
            }

            await using (var connection = new SqlConnection(builder.ConnectionString))
            {
                await connection.OpenAsync();
                await using var backup = connection.CreateCommand();
                backup.CommandText = $"BACKUP DATABASE [{databaseName}] TO DISK = @path WITH INIT;";
                backup.Parameters.AddWithValue("@path", backupPath);
                await backup.ExecuteNonQueryAsync();
            }

            await using (var changed = await SqlServerTestConnection.OpenAsync(_fixture))
            await using (var command = changed.CreateCommand())
            {
                command.CommandText = "DELETE FROM backup_restore_probe;";
                await command.ExecuteNonQueryAsync();
            }

            await using (var connection = new SqlConnection(builder.ConnectionString))
            {
                await connection.OpenAsync();
                await using var restore = connection.CreateCommand();
                restore.CommandText = $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; RESTORE DATABASE [{databaseName}] FROM DISK = @path WITH REPLACE, RECOVERY; ALTER DATABASE [{databaseName}] SET MULTI_USER;";
                restore.Parameters.AddWithValue("@path", backupPath);
                await restore.ExecuteNonQueryAsync();
            }

            await using var restored = await SqlServerTestConnection.OpenAsync(_fixture);
            await using var verify = restored.CreateCommand();
            verify.CommandText = "SELECT marker FROM backup_restore_probe;";
            Assert.Equal(marker, await verify.ExecuteScalarAsync());
            verify.CommandText = "SELECT COUNT(*) FROM web_schema_migrations;";
            Assert.Equal(SqlServerAuthSchemaMigrator.GetMigrationIds().Count, Convert.ToInt32(await verify.ExecuteScalarAsync()));
        }
        finally
        {
            if (File.Exists(backupPath)) File.Delete(backupPath);
            await using var connection = new SqlConnection(builder.ConnectionString);
            await connection.OpenAsync();
            await using var restore = connection.CreateCommand();
            restore.CommandText = $"IF DB_ID(@name) IS NOT NULL ALTER DATABASE [{databaseName}] SET MULTI_USER;";
            restore.Parameters.AddWithValue("@name", databaseName);
            await restore.ExecuteNonQueryAsync();
        }
    }
}
