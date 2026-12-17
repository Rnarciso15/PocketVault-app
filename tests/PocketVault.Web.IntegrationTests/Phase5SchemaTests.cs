// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class Phase5SchemaTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private SqlServerConnectionProvider Provider => new(_fixture.ConnectionString);
    public Task InitializeAsync() => _fixture.InitializeAsync();
    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Email_migrations_preserve_existing_accounts_and_are_idempotent()
    {
        var migrator = new SqlServerAuthSchemaMigrator(Provider);
        await migrator.MigrateAsync();
        await ExecuteAsync("DELETE FROM web_schema_migrations WHERE migration_id IN(N'20261102_account_email_tokens',N'20261102_transactional_email_outbox',N'20261104_account_email_verification_contract',N'20261105_account_email_verification_proofs'); DROP TABLE dbo.account_email_proofs; DROP TABLE dbo.transactional_email_outbox; DROP TABLE dbo.account_email_tokens; ALTER TABLE dbo.accounts DROP CONSTRAINT DF_accounts_email_verified; ALTER TABLE dbo.accounts DROP COLUMN email_verified; INSERT INTO dbo.accounts(account_id,display_name,status,email_normalized,password_hash) VALUES(NEWID(),N'Synthetic existing account',1,N'EXISTING@EXAMPLE.INVALID',N'synthetic-password-hash');");
        await migrator.MigrateAsync();
        await migrator.MigrateAsync();
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT email_verified FROM dbo.accounts WHERE email_normalized=N'EXISTING@EXAMPLE.INVALID';";
        Assert.True((bool)(await command.ExecuteScalarAsync())!);
        command.CommandText = "SELECT COUNT(*) FROM dbo.account_email_proofs WHERE email_normalized=N'EXISTING@EXAMPLE.INVALID';";
        Assert.Equal(0, Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture));
        await using var lease = await new SqlServerAuthSchemaReadinessChecker(Provider).AcquireServingLeaseAsync(false);
        Assert.True(lease.IsHealthy);
    }

    [Fact]
    public async Task Proof_migration_does_not_backfill_from_a_retained_consumed_token()
    {
        var migrator = new SqlServerAuthSchemaMigrator(Provider);
        await migrator.MigrateAsync();
        var accountId = Guid.NewGuid();
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash,email_verified)
                VALUES(@account,N'Synthetic legacy account',1,N'LEGACY@EXAMPLE.INVALID',N'synthetic-password-hash',1);
                INSERT INTO account_email_tokens(token_hash,account_id,purpose,email_at_issue,target_email,created_utc,expires_utc,consumed_utc)
                VALUES(HASHBYTES('SHA2_256','synthetic-retained-token'),@account,'verify',N'LEGACY@EXAMPLE.INVALID',NULL,
                    DATEADD(minute,-2,SYSDATETIMEOFFSET()),DATEADD(minute,28,SYSDATETIMEOFFSET()),DATEADD(minute,-1,SYSDATETIMEOFFSET()));
                DELETE FROM web_schema_migrations WHERE migration_id=N'20261105_account_email_verification_proofs';
                DROP TABLE dbo.account_email_proofs;
                """;
            command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = accountId;
            await command.ExecuteNonQueryAsync();
        }

        await migrator.MigrateAsync();

        await using var verify = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var check = verify.CreateCommand();
        check.CommandText = "SELECT (SELECT COUNT(*) FROM account_email_proofs WHERE account_id=@account),(SELECT CONVERT(int,email_verified) FROM accounts WHERE account_id=@account),(SELECT COUNT(*) FROM account_email_tokens WHERE account_id=@account AND consumed_utc IS NOT NULL);";
        check.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = accountId;
        await using var reader = await check.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(0, reader.GetInt32(0));
        Assert.Equal(1, reader.GetInt32(1));
        Assert.Equal(1, reader.GetInt32(2));
    }

    [Fact]
    public async Task Readiness_rejects_a_weakened_email_proof_method_constraint()
    {
        await new SqlServerAuthSchemaMigrator(Provider).MigrateAsync();
        await ExecuteAsync("ALTER TABLE dbo.account_email_proofs DROP CONSTRAINT CK_account_email_proofs_method; ALTER TABLE dbo.account_email_proofs ADD CONSTRAINT CK_account_email_proofs_method CHECK(method IN('verify','change-email','legacy'));");

        await Assert.ThrowsAsync<InvalidOperationException>(() => new SqlServerAuthSchemaReadinessChecker(Provider).AcquireServingLeaseAsync(false));
    }

    [Fact]
    public async Task Readiness_rejects_a_misindexed_email_proof_event_constraint()
    {
        await new SqlServerAuthSchemaMigrator(Provider).MigrateAsync();
        await ExecuteAsync("ALTER TABLE dbo.account_email_proofs DROP CONSTRAINT UQ_account_email_proofs_event; CREATE UNIQUE INDEX UQ_account_email_proofs_event ON dbo.account_email_proofs(email_normalized);");

        await Assert.ThrowsAsync<InvalidOperationException>(() => new SqlServerAuthSchemaReadinessChecker(Provider).AcquireServingLeaseAsync(false));
    }

    [Fact]
    public async Task Readiness_rejects_weakened_email_token_check()
    {
        await new SqlServerAuthSchemaMigrator(Provider).MigrateAsync();
        await ExecuteAsync("DECLARE @name sysname=(SELECT TOP(1) name FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.account_email_tokens') AND definition LIKE N'%expires_utc%'); DECLARE @sql nvarchar(max)=N'ALTER TABLE dbo.account_email_tokens DROP CONSTRAINT '+QUOTENAME(@name); EXEC(@sql); ALTER TABLE dbo.account_email_tokens ADD CONSTRAINT CK_synthetic_weakened_expiry CHECK(expires_utc>created_utc OR expires_utc<created_utc);");
        await Assert.ThrowsAsync<InvalidOperationException>(() => new SqlServerAuthSchemaReadinessChecker(Provider).AcquireServingLeaseAsync(false));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new SqlServerAuthSchemaMigrator(Provider).MigrateAsync());
    }

    [Fact]
    public async Task Readiness_rejects_payload_check_with_the_same_tokens_but_weakened_grouping()
    {
        await new SqlServerAuthSchemaMigrator(Provider).MigrateAsync();
        await ExecuteAsync("ALTER TABLE dbo.transactional_email_outbox DROP CONSTRAINT CK_transactional_email_outbox_payload; ALTER TABLE dbo.transactional_email_outbox ADD CONSTRAINT CK_transactional_email_outbox_payload CHECK(state='pending' OR state='processing' AND payload IS NOT NULL AND DATALENGTH(payload)<=65536 OR state='sent' OR state='failed' AND payload IS NULL);");
        await Assert.ThrowsAsync<InvalidOperationException>(() => new SqlServerAuthSchemaReadinessChecker(Provider).AcquireServingLeaseAsync(false));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new SqlServerAuthSchemaMigrator(Provider).MigrateAsync());
    }

    [Fact]
    public async Task Readiness_rejects_outbox_index_with_correct_name_but_wrong_columns()
    {
        await new SqlServerAuthSchemaMigrator(Provider).MigrateAsync();
        await ExecuteAsync("DROP INDEX ix_transactional_email_outbox_due ON dbo.transactional_email_outbox; CREATE INDEX ix_transactional_email_outbox_due ON dbo.transactional_email_outbox(created_utc);");
        await Assert.ThrowsAsync<InvalidOperationException>(() => new SqlServerAuthSchemaReadinessChecker(Provider).AcquireServingLeaseAsync(false));
    }

    [Fact]
    public async Task Outbox_migration_failure_rolls_back_and_can_be_retried()
    {
        var migrator = new SqlServerAuthSchemaMigrator(Provider);
        await migrator.MigrateAsync();
        await ExecuteAsync("DELETE FROM web_schema_migrations WHERE migration_id=N'20261102_transactional_email_outbox'; DROP TABLE dbo.transactional_email_outbox;");
        await ExecuteAsync("CREATE TRIGGER pv_test_fail_email_outbox ON DATABASE FOR CREATE_TABLE AS BEGIN ;THROW 51099, 'synthetic migration fault', 1; END;");
        try
        {
            await Assert.ThrowsAsync<SqlException>(() => migrator.MigrateAsync());
            await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM web_schema_migrations WHERE migration_id=N'20261102_transactional_email_outbox';";
            Assert.Equal(0, Convert.ToInt32(await command.ExecuteScalarAsync()));
            command.CommandText = "SELECT IIF(OBJECT_ID(N'dbo.transactional_email_outbox',N'U') IS NULL,1,0);";
            Assert.Equal(1, Convert.ToInt32(await command.ExecuteScalarAsync()));
        }
        finally { await ExecuteAsync("DROP TRIGGER IF EXISTS pv_test_fail_email_outbox ON DATABASE;"); }
        await migrator.MigrateAsync();
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
