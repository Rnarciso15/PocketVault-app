// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class EmailVerifiedMigrationCompatibilityTests : IAsyncLifetime
{
    private const string CanonicalMigration = "20261104_account_email_verification_contract";
    private const string DesktopMigration = "20261103_desktop_account_auth";
    private const string EmailTokensMigration = "20261102_account_email_tokens";
    private const string EmailOutboxMigration = "20261102_transactional_email_outbox";
    private const string ProofsMigration = "20261105_account_email_verification_proofs";
    private readonly SqlServerDisposableFixture _fixture = new();
    private SqlServerConnectionProvider Provider => new(_fixture.ConnectionString);

    public Task InitializeAsync() => _fixture.InitializeAsync();
    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task New_schema_uses_unverified_default()
    {
        await new SqlServerAuthSchemaMigrator(Provider).MigrateAsync();

        Assert.Equal("0", await ReadEmailVerifiedDefaultAsync());
        Assert.Contains(CanonicalMigration, SqlServerAuthSchemaMigrator.GetMigrationIds());
    }

    [Fact]
    public async Task Phase5_default_historical_account_keeps_its_value_gets_default_zero_and_no_fabricated_proof()
    {
        // Catálogo canónico (2026-11-04): o desenho da prova durável substituiu a verificação por «evidência» do
        // Desktop. A migração não falha nem inventa prova: preserva o valor histórico, repõe o default 0 e deixa a
        // tabela de prova vazia (a prova só nasce de uma confirmação real).
        await new SqlServerAuthSchemaMigrator(Provider).MigrateAsync();
        await RevertDesktopAndCanonicalSchemaAsync();
        var accountId = await InsertSyntheticAccountAsync();
        await ApplyPhase5SchemaAsync(defaultVerified: true, accountId, includeVerificationProof: false);

        await new SqlServerAuthSchemaMigrator(Provider).MigrateAsync();

        Assert.Equal(1, await ReadIntAsync("SELECT CONVERT(int,email_verified) FROM dbo.accounts WHERE account_id=@account;", accountId));
        Assert.Equal(1, await ReadIntAsync("SELECT COUNT(*) FROM sys.tables WHERE name=N'desktop_account_devices';"));
        Assert.Equal("0", await ReadEmailVerifiedDefaultAsync());
        Assert.Equal(1, await ReadIntAsync("SELECT COUNT(*) FROM dbo.web_schema_migrations WHERE migration_id=@id;", CanonicalMigration));
        Assert.Equal(0, await ReadIntAsync("SELECT COUNT(*) FROM dbo.account_email_proofs;"));
    }

    [Fact]
    public async Task Phase5_verified_account_with_consumed_matching_token_is_preserved_and_default_is_canonicalized()
    {
        await new SqlServerAuthSchemaMigrator(Provider).MigrateAsync();
        await RevertDesktopAndCanonicalSchemaAsync();
        var accountId = await InsertSyntheticAccountAsync();
        await ApplyPhase5SchemaAsync(defaultVerified: true, accountId, includeVerificationProof: true);

        var migrator = new SqlServerAuthSchemaMigrator(Provider);
        await migrator.MigrateAsync();
        await migrator.MigrateAsync();

        Assert.Equal(1, await ReadIntAsync("SELECT CONVERT(int,email_verified) FROM dbo.accounts WHERE account_id=@account;", accountId));
        Assert.Equal("0", await ReadEmailVerifiedDefaultAsync());
        Assert.Equal(1, await ReadIntAsync("SELECT COUNT(*) FROM dbo.web_schema_migrations WHERE migration_id=@id;", CanonicalMigration));
        Assert.Equal(0, await ReadIntAsync("SELECT COUNT(*) FROM dbo.account_email_proofs;"));
    }

    [Fact]
    public async Task Desktop_migration_applied_before_email_tokens_converges_without_changing_unverified_account()
    {
        await new SqlServerAuthSchemaMigrator(Provider).MigrateAsync();
        await RevertPhase5AndProofObjectsAsync();
        var accountId = await InsertSyntheticAccountAsync();
        await ApplyPhase5SchemaAsync(defaultVerified: false, accountId, includeVerificationProof: false);

        var migrator = new SqlServerAuthSchemaMigrator(Provider);
        await migrator.MigrateAsync();
        await migrator.MigrateAsync();

        Assert.Equal(0, await ReadIntAsync("SELECT CONVERT(int,email_verified) FROM dbo.accounts WHERE account_id=@account;", accountId));
        Assert.Equal("0", await ReadEmailVerifiedDefaultAsync());
        Assert.Equal(1, await ReadIntAsync("SELECT COUNT(*) FROM dbo.web_schema_migrations WHERE migration_id=@id;", CanonicalMigration));
    }

    [Fact]
    public async Task Migration_history_with_account_schema_dependency_applied_later_is_rejected()
    {
        await new SqlServerAuthSchemaMigrator(Provider).MigrateAsync();
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE dbo.web_schema_migrations SET applied_utc=DATEADD(day,1,(SELECT applied_utc FROM dbo.web_schema_migrations WHERE migration_id=@canonical)) WHERE migration_id=N'20260920_w2a_auth';";
            command.Parameters.AddWithValue("@canonical", CanonicalMigration);
            await command.ExecuteNonQueryAsync();
        }

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new SqlServerAuthSchemaMigrator(Provider).MigrateAsync());

        Assert.Contains("migration history", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, await ReadIntAsync("SELECT COUNT(*) FROM dbo.web_schema_migrations WHERE migration_id=@id;", DesktopMigration));
    }

    [Fact]
    public async Task Invalid_email_verified_type_is_rejected_before_any_migration_change()
    {
        await new SqlServerAuthSchemaMigrator(Provider).MigrateAsync();
        await RemoveMigrationHistoryAsync(CanonicalMigration);
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "ALTER TABLE dbo.accounts DROP CONSTRAINT DF_accounts_email_verified; ALTER TABLE dbo.accounts ALTER COLUMN email_verified int NOT NULL;";
            await command.ExecuteNonQueryAsync();
        }

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new SqlServerAuthSchemaMigrator(Provider).MigrateAsync());

        Assert.Contains("email verification schema", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, await ReadIntAsync("SELECT COUNT(*) FROM dbo.web_schema_migrations WHERE migration_id=@id;", CanonicalMigration));
    }

    private async Task RevertDesktopAndCanonicalSchemaAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        // Catálogo canónico: a cadeia completa já criou as tabelas de tokens e outbox (as reais, com todas as restrições
        // do contrato, que ficam); para simular uma base da era Fase 5/Desktop apaga-se a prova durável e o histórico
        // dessas migrações, que o cenário volta a registar à mão.
        command.CommandText = "DELETE FROM dbo.web_schema_migrations WHERE migration_id IN(@desktop,@canonical,@proofs,@tokens,@outbox); DROP TABLE IF EXISTS dbo.account_email_proofs; ALTER TABLE dbo.desktop_clients DROP CONSTRAINT FK_desktop_clients_account_device; ALTER TABLE dbo.desktop_clients DROP COLUMN account_device_id; DROP TABLE dbo.desktop_account_authorization_codes; DROP TABLE dbo.desktop_account_devices; ALTER TABLE dbo.accounts DROP CONSTRAINT DF_accounts_email_verified; ALTER TABLE dbo.accounts DROP COLUMN email_verified;";
        command.Parameters.AddWithValue("@desktop", DesktopMigration);
        command.Parameters.AddWithValue("@canonical", CanonicalMigration);
        command.Parameters.AddWithValue("@proofs", ProofsMigration);
        command.Parameters.AddWithValue("@tokens", EmailTokensMigration);
        command.Parameters.AddWithValue("@outbox", EmailOutboxMigration);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Cenário «Desktop aplicado antes dos tokens»: retiram-se só o que a Fase 5 e a prova criam depois.</summary>
    private async Task RevertPhase5AndProofObjectsAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM dbo.web_schema_migrations WHERE migration_id IN(@canonical,@proofs,@tokens,@outbox); DROP TABLE IF EXISTS dbo.account_email_proofs;";
        command.Parameters.AddWithValue("@canonical", CanonicalMigration);
        command.Parameters.AddWithValue("@proofs", ProofsMigration);
        command.Parameters.AddWithValue("@tokens", EmailTokensMigration);
        command.Parameters.AddWithValue("@outbox", EmailOutboxMigration);
        await command.ExecuteNonQueryAsync();
    }

    private async Task ApplyPhase5SchemaAsync(bool defaultVerified, Guid accountId, bool includeVerificationProof)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = $@"
IF OBJECT_ID(N'dbo.account_email_tokens',N'U') IS NULL CREATE TABLE dbo.account_email_tokens(
    token_hash varbinary(32) NOT NULL PRIMARY KEY,
    account_id uniqueidentifier NOT NULL REFERENCES dbo.accounts(account_id),
    purpose varchar(16) NOT NULL,
    email_at_issue nvarchar(320) NOT NULL,
    target_email nvarchar(320) NULL,
    created_utc datetimeoffset NOT NULL,
    expires_utc datetimeoffset NOT NULL,
    consumed_utc datetimeoffset NULL);
IF OBJECT_ID(N'dbo.transactional_email_outbox',N'U') IS NULL CREATE TABLE dbo.transactional_email_outbox(message_id uniqueidentifier NOT NULL PRIMARY KEY);
IF COL_LENGTH(N'dbo.accounts',N'email_verified') IS NULL
    ALTER TABLE dbo.accounts ADD email_verified bit NOT NULL CONSTRAINT DF_accounts_email_verified DEFAULT({(defaultVerified ? 1 : 0)}) WITH VALUES;
INSERT INTO dbo.web_schema_migrations(migration_id,applied_utc) VALUES(@tokens,SYSDATETIMEOFFSET()),(@outbox,DATEADD(millisecond,1,SYSDATETIMEOFFSET()));
";
        command.Parameters.AddWithValue("@tokens", EmailTokensMigration);
        command.Parameters.AddWithValue("@outbox", EmailOutboxMigration);
        await command.ExecuteNonQueryAsync();

        if (!includeVerificationProof) return;
        await using var proof = connection.CreateCommand();
        proof.CommandText = @"
INSERT INTO dbo.account_email_tokens(token_hash,account_id,purpose,email_at_issue,target_email,created_utc,expires_utc,consumed_utc)
VALUES(HASHBYTES('SHA2_256',CONVERT(varchar(36),NEWID())),@account,'verify',N'synthetic@example.invalid',NULL,SYSDATETIMEOFFSET(),DATEADD(minute,30,SYSDATETIMEOFFSET()),SYSDATETIMEOFFSET());";
        proof.Parameters.AddWithValue("@account", accountId);
        await proof.ExecuteNonQueryAsync();
    }

    private async Task<Guid> InsertSyntheticAccountAsync()
    {
        var accountId = Guid.NewGuid();
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO dbo.accounts(account_id,display_name,status,email_normalized,password_hash) VALUES(@account,N'Synthetic legacy',1,N'synthetic@example.invalid',N'synthetic-password-hash');";
        command.Parameters.AddWithValue("@account", accountId);
        await command.ExecuteNonQueryAsync();
        return accountId;
    }

    private async Task RemoveMigrationHistoryAsync(string id)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM dbo.web_schema_migrations WHERE migration_id=@id;";
        command.Parameters.AddWithValue("@id", id);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<int> ReadIntAsync(string sql, object? value = null)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (value is Guid accountId) command.Parameters.AddWithValue("@account", accountId);
        else if (value is string id) command.Parameters.AddWithValue("@id", id);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private async Task<string?> ReadEmailVerifiedDefaultAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT REPLACE(REPLACE(REPLACE(definition,N'(',N''),N')',N''),N' ',N'') FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID(N'dbo.accounts') AND c.name=N'email_verified';";
        return await command.ExecuteScalarAsync() as string;
    }
}
