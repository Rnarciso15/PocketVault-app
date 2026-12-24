// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using PocketVault.Web.Infrastructure.SqlServer;
using PocketVault.Web.Infrastructure.SqlServer.Migrations;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Compatibilidade da passagem do DDL escrito à mão para migrations EF (ADR-0076), com o migrator antigo congelado como
/// oráculo. Bases sintéticas e descartáveis.
/// </summary>
public sealed class EfSchemaMigrationCompatibilityTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _legacy = new();
    private readonly SqlServerDisposableFixture _ef = new();

    public async Task InitializeAsync()
    {
        await _legacy.InitializeAsync();
        await _ef.InitializeAsync();
    }

    public async Task DisposeAsync()
    {
        await _ef.DisposeAsync();
        await _legacy.DisposeAsync();
    }

    [Fact]
    public async Task Fresh_database_gets_exactly_the_legacy_schema_from_the_ef_baseline()
    {
        await new LegacySchemaMigratorOracle(new SqlServerConnectionProvider(_legacy.ConnectionString)).MigrateAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_ef.ConnectionString)).MigrateAsync();

        var legacy = await ReadSchemaAsync(_legacy);
        var ef = await ReadSchemaAsync(_ef);
        Assert.NotEmpty(legacy);
        Assert.Equal(legacy, ef);

        Assert.Equal(await ReadLegacyIdsAsync(_legacy), await ReadLegacyIdsAsync(_ef));
        Assert.Equal(SqlServerAuthSchemaMigrator.GetEfMigrationIds().Order(StringComparer.Ordinal), await ReadEfIdsAsync(_ef));
        Assert.Equal(await ReadSeedRowsAsync(_legacy), await ReadSeedRowsAsync(_ef));

        // FeedbackQuestionnaireOptions: comentário vazio só é aceite no feedback; o limite de 4000 mantém-se.
        Assert.Equal(["<sys>|(len([comment])>=(1) AND len([comment])<=(4000))|0|0"], await ReadCommentChecksAsync(_legacy));
        Assert.Equal(["CK_feedback_submissions_comment|(len([comment])>=(1) AND len([comment])<=(4000) OR [kind]='feedback' AND len([comment])=(0))|0|0"], await ReadCommentChecksAsync(_ef));
    }

    [Fact]
    public async Task Existing_legacy_database_is_recognised_without_reapplying_the_baseline()
    {
        await new LegacySchemaMigratorOracle(new SqlServerConnectionProvider(_legacy.ConnectionString)).MigrateAsync();
        var seeded = await CustomerAccountTestData.SeedAsync(_legacy);
        var historyBefore = await ReadLegacyHistoryAsync(_legacy);
        var objectsBefore = await ReadTableObjectIdsAsync(_legacy);
        var dataBefore = await CustomerAccountTestData.ComputeSchemaDataDigestAsync(_legacy);

        var migrator = new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_legacy.ConnectionString));
        await migrator.MigrateAsync();

        Assert.Equal(historyBefore, await ReadLegacyHistoryAsync(_legacy));
        var objectsAfter = await ReadTableObjectIdsAsync(_legacy);
        foreach (var (table, objectId) in objectsBefore) Assert.Equal(objectId, objectsAfter[table]);
        Assert.Contains(DocumentUploadLeases.TableName, objectsAfter.Keys);
        Assert.Equal(SqlServerAuthSchemaMigrator.GetEfMigrationIds().Order(StringComparer.Ordinal), await ReadEfIdsAsync(_legacy));
        Assert.Equal(dataBefore, await CustomerAccountTestData.ComputeSchemaDataDigestAsync(_legacy));
        Assert.NotEqual(seeded.AccountA, seeded.AccountB);

        // (c) Re-execução: nada muda.
        await migrator.MigrateAsync();
        await migrator.MigrateAsync();
        Assert.Equal(historyBefore, await ReadLegacyHistoryAsync(_legacy));
        Assert.Equal(SqlServerAuthSchemaMigrator.GetEfMigrationIds().Count, (await ReadEfIdsAsync(_legacy)).Count);

        var readiness = new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(_legacy.ConnectionString));
        await using var lease = await readiness.AcquireServingLeaseAsync(requireLeastPrivilege: false);
        Assert.True(lease.IsHealthy);

        // A base adotada e a base nova ficam com o mesmo schema (incluindo a tabela de leases).
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_ef.ConnectionString)).MigrateAsync();
        Assert.Equal(await ReadSchemaAsync(_ef, includeEf: true), await ReadSchemaAsync(_legacy, includeEf: true));
    }

    [Fact]
    public async Task Legacy_database_is_not_served_before_the_explicit_ef_migration()
    {
        await new LegacySchemaMigratorOracle(new SqlServerConnectionProvider(_legacy.ConnectionString)).MigrateAsync();
        var readiness = new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(_legacy.ConnectionString));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => readiness.AcquireServingLeaseAsync(requireLeastPrivilege: false));
        AssertSanitized(error, _legacy);
    }

    [Theory]
    [InlineData("unknown-ef-version")]
    [InlineData("ef-without-baseline")]
    [InlineData("objects-without-history")]
    [InlineData("unknown-legacy-version")]
    public async Task Divergent_database_is_refused_with_a_sanitized_message(string divergence)
    {
        if (divergence != "objects-without-history")
            await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_legacy.ConnectionString)).MigrateAsync();
        var sql = divergence switch
        {
            "unknown-ef-version" => "INSERT INTO dbo.__EFMigrationsHistory(MigrationId,ProductVersion) VALUES(N'29991231000000_FutureVersion',N'10.0.11');",
            "ef-without-baseline" => $"DELETE FROM dbo.__EFMigrationsHistory WHERE MigrationId=N'{LegacySchemaBaseline.Id}';",
            "objects-without-history" => "CREATE TABLE dbo.synthetic_unrelated(id int NOT NULL PRIMARY KEY);",
            _ => "INSERT INTO dbo.web_schema_migrations(migration_id,applied_utc) VALUES(N'29991231_unknown',SYSDATETIMEOFFSET());"
        };
        await ExecuteAsync(_legacy, sql);
        var before = await ReadSchemaAsync(_legacy, includeEf: true);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_legacy.ConnectionString)).MigrateAsync());
        AssertSanitized(error, _legacy);
        Assert.Equal(before, await ReadSchemaAsync(_legacy, includeEf: true));
    }

    [Fact]
    public async Task Disabled_or_missing_immutability_trigger_is_refused_by_migrator_and_readiness()
    {
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_legacy.ConnectionString)).MigrateAsync();
        await ExecuteAsync(_legacy, "DISABLE TRIGGER trg_commercial_audit_immutable ON dbo.commercial_catalog_audit;");

        var readiness = new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(_legacy.ConnectionString));
        AssertSanitized(await Assert.ThrowsAsync<InvalidOperationException>(() => readiness.AcquireServingLeaseAsync(requireLeastPrivilege: false)), _legacy);
        AssertSanitized(await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_legacy.ConnectionString)).MigrateAsync()), _legacy);

        await ExecuteAsync(_legacy, "DROP TRIGGER trg_admin_auth_audit_immutable;");
        AssertSanitized(await Assert.ThrowsAsync<InvalidOperationException>(() => readiness.AcquireServingLeaseAsync(requireLeastPrivilege: false)), _legacy);
    }

    [Fact]
    public async Task Altered_lease_table_is_refused_by_readiness()
    {
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_legacy.ConnectionString)).MigrateAsync();
        await ExecuteAsync(_legacy, "ALTER TABLE dbo.document_upload_leases DROP CONSTRAINT CK_document_upload_leases_window;");
        var readiness = new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(_legacy.ConnectionString));
        AssertSanitized(await Assert.ThrowsAsync<InvalidOperationException>(() => readiness.AcquireServingLeaseAsync(requireLeastPrivilege: false)), _legacy);
    }

    [Theory]
    [InlineData("ALTER TABLE dbo.accounts DROP CONSTRAINT CK_accounts_deleted_tombstone;")]
    [InlineData("ALTER TABLE dbo.document_content_purges DROP CONSTRAINT CK_document_content_purges_attempts;")]
    [InlineData("DROP INDEX ix_document_content_purges_requested ON dbo.document_content_purges;")]
    [InlineData("DROP TABLE dbo.document_content_purges;")]
    public async Task Altered_account_deletion_schema_is_refused_by_readiness(string sql)
    {
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_legacy.ConnectionString)).MigrateAsync();
        await ExecuteAsync(_legacy, sql);
        var readiness = new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(_legacy.ConnectionString));
        AssertSanitized(await Assert.ThrowsAsync<InvalidOperationException>(() => readiness.AcquireServingLeaseAsync(requireLeastPrivilege: false)), _legacy);
    }

    [Fact]
    public async Task Beta_access_schema_is_created_with_the_seeded_limits_and_an_immutable_audit()
    {
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_ef.ConnectionString)).MigrateAsync();

        Assert.Equal(["1|25|15000000000|0"], await ReadRowsAsync(_ef,
            "SELECT CONVERT(nvarchar(4),singleton),CONVERT(nvarchar(16),max_active_accounts),CONVERT(nvarchar(32),max_storage_bytes),CONVERT(nvarchar(4),emergency_stop) FROM dbo.beta_access_settings;"));
        Assert.Contains(BetaInvitesAndLimits.Id, await ReadEfIdsAsync(_ef));

        var audit = Guid.NewGuid();
        await ExecuteAsync(_ef, $"INSERT INTO dbo.beta_access_audit(audit_id,at_utc,administrator_id,action,correlation_id) VALUES('{audit}',SYSDATETIMEOFFSET(),NULL,N'limits-updated','{Guid.NewGuid()}');");
        await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(_ef, $"UPDATE dbo.beta_access_audit SET detail=N'x' WHERE audit_id='{audit}';"));
        await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(_ef, $"DELETE FROM dbo.beta_access_audit WHERE audit_id='{audit}';"));
        await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(_ef, $"INSERT INTO dbo.beta_access_audit(audit_id,at_utc,action,correlation_id) VALUES('{Guid.NewGuid()}',SYSDATETIMEOFFSET(),N'anything',  '{Guid.NewGuid()}');"));
    }

    [Theory]
    [InlineData("DISABLE TRIGGER trg_beta_access_audit_immutable ON dbo.beta_access_audit;")]
    [InlineData("DROP TRIGGER trg_beta_access_audit_immutable;")]
    [InlineData("ALTER TABLE dbo.account_invites DROP CONSTRAINT CK_account_invites_terminal;")]
    [InlineData("ALTER TABLE dbo.account_invites DROP CONSTRAINT CK_account_invites_used_pair;")]
    [InlineData("DROP INDEX ux_account_invites_code_hash ON dbo.account_invites;")]
    [InlineData("DELETE FROM dbo.beta_access_settings;")]
    [InlineData("ALTER TABLE dbo.beta_access_settings DROP CONSTRAINT CK_beta_access_settings_singleton;")]
    [InlineData("ALTER TABLE dbo.beta_access_settings DROP CONSTRAINT CK_beta_access_settings_accounts; ALTER TABLE dbo.beta_access_settings ADD CONSTRAINT CK_beta_access_settings_accounts CHECK(max_active_accounts BETWEEN 1 AND 1000000);")]
    [InlineData("ALTER TABLE dbo.beta_access_settings DROP CONSTRAINT CK_beta_access_settings_storage; ALTER TABLE dbo.beta_access_settings ADD CONSTRAINT CK_beta_access_settings_storage CHECK(max_storage_bytes>0);")]
    [InlineData("ALTER TABLE dbo.pro_cloud_demo_terms DROP CONSTRAINT CK_pro_cloud_demo_terms_window;")]
    [InlineData("ALTER TABLE dbo.pending_account_registrations DROP CONSTRAINT FK_pending_account_registrations_invite;")]
    public async Task Altered_beta_access_schema_is_refused_by_readiness(string tamper)
    {
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_legacy.ConnectionString)).MigrateAsync();
        await ExecuteAsync(_legacy, tamper);
        var readiness = new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(_legacy.ConnectionString));
        AssertSanitized(await Assert.ThrowsAsync<InvalidOperationException>(() => readiness.AcquireServingLeaseAsync(requireLeastPrivilege: false)), _legacy);
    }

    private static void AssertSanitized(Exception error, SqlServerDisposableFixture fixture)
    {
        Assert.DoesNotContain(fixture.DatabaseName, error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("localdb", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("The SQL Server", error.Message, StringComparison.Ordinal);
    }

    private static async Task ExecuteAsync(SqlServerDisposableFixture fixture, string sql)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<List<string>> ReadRowsAsync(SqlServerDisposableFixture fixture, string sql)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var rows = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var values = new string[reader.FieldCount];
            for (var index = 0; index < reader.FieldCount; index++)
                values[index] = reader.IsDBNull(index) ? "<null>" : Convert.ToString(reader.GetValue(index), System.Globalization.CultureInfo.InvariantCulture)!;
            rows.Add(string.Join("|", values));
        }
        rows.Sort(StringComparer.Ordinal);
        return rows;
    }

    private static Task<List<string>> ReadLegacyIdsAsync(SqlServerDisposableFixture fixture) =>
        ReadRowsAsync(fixture, "SELECT migration_id FROM dbo.web_schema_migrations;");

    private static Task<List<string>> ReadLegacyHistoryAsync(SqlServerDisposableFixture fixture) =>
        ReadRowsAsync(fixture, "SELECT migration_id, CONVERT(nvarchar(64),applied_utc,127) FROM dbo.web_schema_migrations;");

    private static Task<List<string>> ReadEfIdsAsync(SqlServerDisposableFixture fixture) =>
        ReadRowsAsync(fixture, "SELECT MigrationId FROM dbo.__EFMigrationsHistory;");

    private static Task<List<string>> ReadSeedRowsAsync(SqlServerDisposableFixture fixture) =>
        ReadRowsAsync(fixture, "SELECT N'bootstrap', CONVERT(nvarchar(8),singleton), CONVERT(nvarchar(64),consumed_utc,127) FROM dbo.bootstrap_state UNION ALL SELECT N'catalog', CONVERT(nvarchar(8),singleton), CONVERT(nvarchar(32),revision) FROM dbo.commercial_catalog_active;");

    private static async Task<Dictionary<string, int>> ReadTableObjectIdsAsync(SqlServerDisposableFixture fixture)
    {
        var rows = await ReadRowsAsync(fixture, "SELECT name, object_id FROM sys.tables WHERE is_ms_shipped=0;");
        return rows.Select(row => row.Split('|')).ToDictionary(parts => parts[0], parts => int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), StringComparer.Ordinal);
    }

    private static Task<List<string>> ReadCommentChecksAsync(SqlServerDisposableFixture fixture) =>
        ReadRowsAsync(fixture, "SELECT CASE WHEN is_system_named=1 THEN N'<sys>' ELSE name END, definition, CONVERT(nvarchar(4),is_disabled), CONVERT(nvarchar(4),is_not_trusted) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.feedback_submissions') AND CHARINDEX(N'len([comment])',definition)>0;");

    /// <summary>
    /// Metadados comparáveis do schema: colunas (tipo, tamanho, nulidade, colação, identidade, default), chaves, índices
    /// (incluindo filtros e colunas incluídas), CHECKs, FKs, triggers e propriedades da base. Nomes gerados pelo sistema
    /// são omitidos (diferem entre bases por desenho do SQL Server); as definições não.
    /// </summary>
    private static async Task<List<string>> ReadSchemaAsync(SqlServerDisposableFixture fixture, bool includeEf = false)
    {
        var exclusion = includeEf ? "N'<none>'" : "N'__EFMigrationsHistory',N'document_upload_leases',N'document_content_purges',N'account_invites',N'beta_access_settings',N'beta_access_audit',N'pro_cloud_demo_terms',N'academic_account_onboarding',N'family_groups',N'family_memberships',N'family_invites',N'family_quota_locks',N'family_member_caps',N'family_audit',N'cloud_storage_usage',N'account_profile_photos',N'family_member_avatars',N'feedback_invitations',N'account_sharing_identities',N'account_shares',N'account_share_blocks',N'account_external_identities'";
        // Objetos introduzidos por migrations EF posteriores ao baseline, preservados nas verificações completas.
        var efColumn = includeEf ? "" : " AND NOT (t.name=N'accounts' AND c.name IN(N'deleted_utc',N'created_utc')) AND NOT (t.name=N'pending_account_registrations' AND c.name IN(N'invite_id',N'academic_plan',N'display_name')) AND NOT (t.name=N'feedback_submissions' AND c.name IN(N'answer_insecure',N'answer_twofactor',N'answer_twofactor_why',N'answer_language',N'answer_language_why',N'submission_key_hash',N'forward_state',N'usage_context',N'guidance_needed',N'improvement_priority',N'area_ease',N'pain_points',N'usage_duration')) AND NOT (t.name=N'vault_state' AND c.name=N'min_cursor') AND NOT (t.name=N'desktop_account_devices' AND c.name=N'scope') AND NOT (t.name=N'desktop_account_authorization_codes' AND c.name=N'scope')";
        var efCheck = includeEf ? "" : " AND NOT (t.name=N'feedback_submissions' AND CHARINDEX(N'len([comment])',k.definition)>0) AND k.name NOT IN(N'CK_accounts_deleted_tombstone',N'CK_pending_academic_plan',N'CK_account_profile_photos_size',N'CK_feedback_submissions_twofactor',N'CK_feedback_submissions_language',N'CK_feedback_submissions_forward',N'CK_feedback_submissions_comment',N'CK_account_sharing_identities_keys',N'CK_account_sharing_identities_wrapped',N'CK_account_shares_parties',N'CK_account_shares_state',N'CK_account_shares_shape',N'CK_account_share_blocks_parties') AND NOT (t.name IN(N'extension_grants',N'extension_auth_transactions',N'extension_authorization_codes') AND k.definition LIKE N'%vault.read%') AND NOT (t.name=N'feedback_submissions' AND k.is_system_named=1 AND COL_NAME(k.parent_object_id,k.parent_column_id)=N'comment')";
        var efIndex = includeEf ? "" : " AND NOT (t.name=N'feedback_submissions' AND i.name=N'UX_feedback_submissions_key') AND NOT (t.name=N'vault_changes' AND i.name=N'ix_vault_changes_record')";
        var excludeInviteForeignKey = includeEf ? "1=1" : "f.name<>N'FK_pending_account_registrations_invite'";
        var sql = $@"
SELECT N'col' COLLATE Latin1_General_BIN2, t.name COLLATE Latin1_General_BIN2, c.name COLLATE Latin1_General_BIN2, TYPE_NAME(c.user_type_id) COLLATE Latin1_General_BIN2,
       CONVERT(nvarchar(16),c.max_length) COLLATE Latin1_General_BIN2, CONVERT(nvarchar(8),c.precision) COLLATE Latin1_General_BIN2, CONVERT(nvarchar(8),c.scale) COLLATE Latin1_General_BIN2,
       CONVERT(nvarchar(4),c.is_nullable) COLLATE Latin1_General_BIN2, COALESCE(c.collation_name,N'') COLLATE Latin1_General_BIN2, CONVERT(nvarchar(4),c.is_identity) COLLATE Latin1_General_BIN2,
       COALESCE(d.definition,N'') COLLATE Latin1_General_BIN2,
       CASE WHEN d.object_id IS NULL OR d.is_system_named=1 THEN N'' ELSE d.name END COLLATE Latin1_General_BIN2, CONVERT(nvarchar(8),c.column_id) COLLATE Latin1_General_BIN2
FROM sys.tables t JOIN sys.columns c ON c.object_id=t.object_id LEFT JOIN sys.default_constraints d ON d.object_id=c.default_object_id
WHERE t.is_ms_shipped=0 AND t.name NOT IN ({exclusion}){efColumn}
UNION ALL
SELECT N'key', t.name, CASE WHEN k.is_system_named=1 THEN N'<sys>' ELSE k.name END, k.type, N'', N'', N'', N'', N'', N'', N'', N'', N''
FROM sys.key_constraints k JOIN sys.tables t ON t.object_id=k.parent_object_id WHERE t.name NOT IN ({exclusion})
UNION ALL
SELECT N'idx', t.name, CASE WHEN i.is_primary_key=1 OR i.is_unique_constraint=1 THEN N'<key>' ELSE i.name END, i.type_desc,
       CONVERT(nvarchar(4),i.is_unique), CONVERT(nvarchar(4),i.has_filter), COALESCE(i.filter_definition,N''), CONVERT(nvarchar(4),i.is_disabled),
       COALESCE((SELECT STRING_AGG(c.name+CASE WHEN ic.is_descending_key=1 THEN N' DESC' ELSE N'' END,N',') WITHIN GROUP(ORDER BY ic.key_ordinal) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.key_ordinal>0),N''),
       COALESCE((SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY c.name) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.is_included_column=1),N''),
       N'', N'', N''
FROM sys.indexes i JOIN sys.tables t ON t.object_id=i.object_id WHERE t.is_ms_shipped=0 AND i.type>0 AND t.name NOT IN ({exclusion}){efIndex}
UNION ALL
SELECT N'chk', t.name, CASE WHEN k.is_system_named=1 THEN N'<sys>' ELSE k.name END, k.definition, CONVERT(nvarchar(4),k.is_disabled), CONVERT(nvarchar(4),k.is_not_trusted),
       COALESCE(COL_NAME(k.parent_object_id,k.parent_column_id),N''), N'', N'', N'', N'', N'', N''
FROM sys.check_constraints k JOIN sys.tables t ON t.object_id=k.parent_object_id WHERE t.name NOT IN ({exclusion}){efCheck}
UNION ALL
SELECT N'fk', t.name, CASE WHEN f.is_system_named=1 THEN N'<sys>' ELSE f.name END, OBJECT_NAME(f.referenced_object_id),
       (SELECT STRING_AGG(p.name+N'>'+r.name,N',') WITHIN GROUP(ORDER BY fc.constraint_column_id) FROM sys.foreign_key_columns fc JOIN sys.columns p ON p.object_id=fc.parent_object_id AND p.column_id=fc.parent_column_id JOIN sys.columns r ON r.object_id=fc.referenced_object_id AND r.column_id=fc.referenced_column_id WHERE fc.constraint_object_id=f.object_id),
       f.delete_referential_action_desc, f.update_referential_action_desc, CONVERT(nvarchar(4),f.is_disabled), CONVERT(nvarchar(4),f.is_not_trusted), N'', N'', N'', N''
FROM sys.foreign_keys f JOIN sys.tables t ON t.object_id=f.parent_object_id WHERE t.name NOT IN ({exclusion}) AND {excludeInviteForeignKey}
UNION ALL
SELECT N'trg', OBJECT_NAME(tr.parent_id), tr.name, OBJECT_DEFINITION(tr.object_id), CONVERT(nvarchar(4),tr.is_disabled), CONVERT(nvarchar(4),tr.is_instead_of_trigger),
       (SELECT STRING_AGG(e.type_desc,N',') WITHIN GROUP(ORDER BY e.type_desc) FROM sys.trigger_events e WHERE e.object_id=tr.object_id), N'', N'', N'', N'', N'', N''
FROM sys.triggers tr WHERE tr.parent_class=1 AND OBJECT_NAME(tr.parent_id) NOT IN ({exclusion})
UNION ALL
SELECT N'db', N'', N'', collation_name, CONVERT(nvarchar(8),compatibility_level), N'', N'', N'', N'', N'', N'', N'', N'' FROM sys.databases WHERE database_id=DB_ID();";
        return await ReadRowsAsync(fixture, sql);
    }
}
