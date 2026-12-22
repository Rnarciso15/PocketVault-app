// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Infrastructure.SqlServer;
using PocketVault.Web.IntegrationTests.Rehearsal;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Ensaio local, em base descartável com dados sintéticos, das migrations pendentes de produção (2026-11-17 e 2026-11-24)
/// a partir do esquema anterior (<c>docs/operations/plano-migrations-producao-2026-11-24.md</c>). Nunca toca em produção.
/// </summary>
public sealed class ProductionMigrationRehearsalTests
{
    private static readonly string[] Pending =
    [
        "20261117000100_AccountCreatedUtc", "20261124000100_FamilyAvatarsAndRegistrationNames", "20261124000200_FeedbackEvaluationAndInvitations", "20261203000100_EndHistoricFamilyGroups", "20261204000100_AccountSharing", "20261204000200_AccountShareAcceptance", "20261204000300_SharingIdentityWrappedPrivate", "20261204000400_ShareEnvelopeFormat2", "20261204000500_ShareSenderBlocks", "20261212000100_FeedbackQuestionnaireOptions", "20261216000100_VaultChangesRetention", "20261216000200_ExternalIdentities", "20261218000100_FeedbackExtendedQuestions"
    ];

    [Theory]
    [InlineData(BaselineBuilder.ProductionBaselineTarget, 12)]
    [InlineData(BaselineBuilder.PrePhotoBaselineTarget, 13)]
    public async Task Pending_migrations_preserve_every_row_and_give_the_same_schema_as_a_fresh_database(string baseline, int pendingCount)
    {
        await using var old = new SqlServerDisposableFixture();
        await using var fresh = new SqlServerDisposableFixture();
        await old.InitializeAsync();
        await fresh.InitializeAsync();
        await BaselineBuilder.BuildAsync(old.ConnectionString, baseline);
        await SyntheticBaselineSeed.SeedAsync(old.ConnectionString, withBillingSandbox: false);
        var before = await DataSnapshot.CaptureAsync(old.ConnectionString);
        Assert.Equal(SqlServerAuthSchemaMigrator.GetEfMigrationIds().Count - pendingCount, await CountAsync(old, "dbo.__EFMigrationsHistory"));
        var schemaBefore = await SchemaFingerprint.ReadAsync(old.ConnectionString);

        var started = await ServerNowAsync(old);
        Assert.Equal("not-required-environment", await SqlServerSchemaMigrationCommand.RunAsync(old.ConnectionString, "Testing", null, TimeProvider.System));
        var finished = await ServerNowAsync(old);

        // Dados: nenhuma linha antiga foi alterada, apagada ou acrescentada; só o histórico EF cresce.
        var after = await DataSnapshot.CaptureAsync(old.ConnectionString, before);
        // Única mudança de dados intencional: a migration EndHistoricFamilyGroups encerra as associações familiares históricas.
        var changed = DataSnapshot.Differences(before, after).Select(d => d[..d.IndexOf(':')]).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["__EFMigrationsHistory", "family_audit", "family_groups", "family_invites", "family_memberships"], changed);
        var preserved = new[] { "accounts", "vaults", "vault_memberships", "vault_records", "family_member_caps", "family_member_avatars" };
        Assert.DoesNotContain(changed, preserved.Contains);
        Assert.Equal(0L, await ScalarAsync(old, "SELECT COUNT(*) FROM dbo.family_groups WHERE dissolved=0"));
        Assert.Equal(0L, await ScalarAsync(old, "SELECT COUNT(*) FROM dbo.family_memberships WHERE is_active=1"));
        Assert.Equal(0L, await ScalarAsync(old, "SELECT COUNT(*) FROM dbo.family_invites WHERE accepted_utc IS NULL AND revoked_utc IS NULL"));
        Assert.Equal(before["accounts"].Rows, after["accounts"].Rows);
        Assert.Equal(before["family_groups"].Rows, after["family_groups"].Rows);
        Assert.Equal(before["family_memberships"].Rows, after["family_memberships"].Rows);
        Assert.Equal(before["family_audit"].Rows + 1, after["family_audit"].Rows);
        Assert.Equal(SqlServerAuthSchemaMigrator.GetEfMigrationIds().Order(StringComparer.Ordinal), await ReadHistoryAsync(old));
        Assert.All(Pending, id => Assert.Contains(id, SqlServerAuthSchemaMigrator.GetEfMigrationIds()));

        // Esquema: igual ao de uma base nova (ignorando as tabelas Sandbox de billing, que só existem na base de ensaio).
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(fresh.ConnectionString)).MigrateAsync();
        var expected = (await SchemaFingerprint.ReadAsync(fresh.ConnectionString)).ToList();
        var actual = (await SchemaFingerprint.ReadAsync(old.ConnectionString)).Where(l => !l.Contains("billing_", StringComparison.Ordinal)).ToList();
        var unexpectedDifferences = SchemaFingerprint.Differences(expected, actual).Where(d => !d.Contains("billing_", StringComparison.Ordinal)).ToList();
        Assert.Empty(unexpectedDifferences);
        Assert.NotEmpty(SchemaFingerprint.Differences(schemaBefore, await SchemaFingerprint.ReadAsync(old.ConnectionString)));

        // created_utc: instante da migration para todas as contas, incluindo o tombstone e as não verificadas; default nomeado.
        var created = await ScalarAsync(old, "SELECT COUNT(DISTINCT created_utc) FROM dbo.accounts");
        Assert.Equal(1L, created);
        await using (var connection = await SqlServerTestConnection.OpenAsync(old))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT MIN(created_utc) FROM dbo.accounts";
            var instant = (DateTimeOffset)(await command.ExecuteScalarAsync())!;
            Assert.InRange(instant, started, finished);
        }
        Assert.Equal(1L, await ScalarAsync(old, "SELECT COUNT(*) FROM sys.default_constraints WHERE name=N'DF_accounts_created_utc'"));

        // Colunas novas: valores seguros nas linhas antigas.
        Assert.Equal(4L, await ScalarAsync(old, "SELECT COUNT(*) FROM dbo.feedback_submissions WHERE forward_state='none' AND answer_twofactor IS NULL AND answer_insecure IS NULL AND submission_key_hash IS NULL"));
        Assert.Equal(2L, await ScalarAsync(old, "SELECT COUNT(*) FROM dbo.pending_account_registrations WHERE display_name IS NULL"));
        Assert.Equal(0L, await ScalarAsync(old, "SELECT COUNT(*) FROM dbo.family_member_avatars"));
        Assert.Equal(0L, await ScalarAsync(old, "SELECT COUNT(*) FROM dbo.feedback_invitations"));

        // «Sem nome» na leitura (regra R-17): nome igual ao email conta como sem nome; o vazio nem existe no esquema anterior.
        Assert.Null(NameOrNone(await ReadNameAsync(old, SyntheticBaselineSeed.AccountNameIsEmail)));
        Assert.Null(NameOrNone(await ReadNameAsync(old, SyntheticBaselineSeed.FamilyMemberNameIsEmail)));
        Assert.Equal("Ana Silva", NameOrNone(await ReadNameAsync(old, SyntheticBaselineSeed.AccountVerifiedNamed)));

        // Contratos e idempotência: a segunda execução não altera dados, histórico nem esquema.
        var schemaAfter = await SchemaFingerprint.ReadAsync(old.ConnectionString);
        await SqlServerSchemaMigrationCommand.RunAsync(old.ConnectionString, "Testing", null, TimeProvider.System);
        Assert.Empty(DataSnapshot.Differences(after, await DataSnapshot.CaptureAsync(old.ConnectionString, before)));
        Assert.Equal(schemaAfter, await SchemaFingerprint.ReadAsync(old.ConnectionString));
        Assert.Equal(1L, await ScalarAsync(old, "SELECT COUNT(DISTINCT created_utc) FROM dbo.accounts"));
        // A prontidão aceita as tabelas Sandbox de billing só quando a composição Academic as declara (como no Program).
        var readiness = new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(old.ConnectionString),
            new SqlServerAdditionalSchemaTables(new HashSet<string>(StringComparer.Ordinal)));
        await using var lease = await readiness.AcquireServingLeaseAsync(requireLeastPrivilege: false);
        Assert.True(lease.IsHealthy);
    }

    private static string? NameOrNone(string? name) => string.IsNullOrWhiteSpace(name) || name.Contains('@') ? null : name;

    [Fact]
    public async Task The_schema_contract_refuses_a_database_missing_the_avatar_size_check_or_the_feedback_unique_indexes()
    {
        await using var fixture = new SqlServerDisposableFixture();
        await fixture.InitializeAsync();
        var provider = new SqlServerConnectionProvider(fixture.ConnectionString);
        await new SqlServerAuthSchemaMigrator(provider).MigrateAsync();

        foreach (var sabotage in new[]
        {
            "ALTER TABLE dbo.family_member_avatars DROP CONSTRAINT CK_family_member_avatars_size;",
            "DROP INDEX UX_feedback_submissions_key ON dbo.feedback_submissions;",
            "ALTER TABLE dbo.feedback_submissions DROP CONSTRAINT CK_feedback_submissions_forward;",
            "DROP INDEX UX_feedback_invitations_token ON dbo.feedback_invitations;"
        })
        {
            await using (var connection = await SqlServerTestConnection.OpenAsync(fixture))
            {
                await using var command = connection.CreateCommand();
                command.CommandText = sabotage;
                await command.ExecuteNonQueryAsync();
            }
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => new SqlServerAuthSchemaMigrator(provider).MigrateAsync());
            Assert.Contains("incompatible", failure.Message, StringComparison.Ordinal);
            // Repor para o caso seguinte: reaplicar o contrato exige a base nova.
            await using var restore = await SqlServerTestConnection.OpenAsync(fixture);
            await using var reset = restore.CreateCommand();
            reset.CommandText = sabotage switch
            {
                var s when s.Contains("CK_family_member_avatars_size", StringComparison.Ordinal) => "ALTER TABLE dbo.family_member_avatars ADD CONSTRAINT CK_family_member_avatars_size CHECK (DATALENGTH(image)>=1 AND DATALENGTH(image)<=16384);",
                var s when s.Contains("UX_feedback_submissions_key", StringComparison.Ordinal) => "CREATE UNIQUE INDEX UX_feedback_submissions_key ON dbo.feedback_submissions(submission_key_hash) WHERE [submission_key_hash] IS NOT NULL;",
                var s when s.Contains("CK_feedback_submissions_forward", StringComparison.Ordinal) => "ALTER TABLE dbo.feedback_submissions ADD CONSTRAINT CK_feedback_submissions_forward CHECK (forward_state IN ('none','pending','queued'));",
                _ => "CREATE UNIQUE INDEX UX_feedback_invitations_token ON dbo.feedback_invitations(token_hash);"
            };
            await reset.ExecuteNonQueryAsync();
            await new SqlServerAuthSchemaMigrator(provider).MigrateAsync();
        }
    }

    [Fact]
    public async Task A_migration_that_fails_midway_rolls_back_only_itself_and_the_rerun_completes_after_the_cause_is_removed()
    {
        await using var fixture = new SqlServerDisposableFixture();
        await fixture.InitializeAsync();
        await BaselineBuilder.BuildAsync(fixture.ConnectionString, BaselineBuilder.ProductionBaselineTarget);
        await SyntheticBaselineSeed.SeedAsync(fixture.ConnectionString, withBillingSandbox: false);
        var before = await DataSnapshot.CaptureAsync(fixture.ConnectionString);
        // Causa externa da falha na ÚLTIMA migration, depois de ela já ter acrescentado colunas: o objeto já existe.
        await ExecAsync(fixture, "CREATE TABLE dbo.feedback_invitations(x int NOT NULL);");

        await Assert.ThrowsAnyAsync<Exception>(() => SqlServerSchemaMigrationCommand.RunAsync(fixture.ConnectionString, "Testing", null, TimeProvider.System));

        var history = await ReadHistoryAsync(fixture);
        Assert.Contains("20261117000100_AccountCreatedUtc", history);
        Assert.Contains("20261124000100_FamilyAvatarsAndRegistrationNames", history);
        Assert.DoesNotContain("20261124000200_FeedbackEvaluationAndInvitations", history);
        // A migration falhada não deixou colunas a meio (rollback da própria migration) e os dados antigos estão intactos.
        Assert.Equal(0L, await ScalarAsync(fixture, "SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.feedback_submissions') AND name IN (N'answer_insecure',N'answer_twofactor',N'forward_state',N'submission_key_hash')"));
        // Só o histórico EF muda (duas migrations concluídas: 10 -> 12 linhas).
        var partial = DataSnapshot.Differences(before, await DataSnapshot.CaptureAsync(fixture.ConnectionString, before));
        Assert.Single(partial);
        Assert.StartsWith("__EFMigrationsHistory: 10->12", partial[0], StringComparison.Ordinal);

        await ExecAsync(fixture, "DROP TABLE dbo.feedback_invitations;");
        await SqlServerSchemaMigrationCommand.RunAsync(fixture.ConnectionString, "Testing", null, TimeProvider.System);
        Assert.Equal(SqlServerAuthSchemaMigrator.GetEfMigrationIds().Order(StringComparer.Ordinal), await ReadHistoryAsync(fixture));
        var final = DataSnapshot.Differences(before, await DataSnapshot.CaptureAsync(fixture.ConnectionString, before));
        Assert.Contains(final, d => d.StartsWith("__EFMigrationsHistory: 10->22", StringComparison.Ordinal));
        Assert.Equal(["__EFMigrationsHistory", "family_audit", "family_groups", "family_invites", "family_memberships"],
            final.Select(d => d[..d.IndexOf(':')]).Order(StringComparer.Ordinal).ToArray());
    }

    private static async Task<DateTimeOffset> ServerNowAsync(SqlServerDisposableFixture fixture)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT SYSDATETIMEOFFSET()";
        return (DateTimeOffset)(await command.ExecuteScalarAsync())!;
    }

    private static async Task ExecAsync(SqlServerDisposableFixture fixture, string sql)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> ScalarAsync(SqlServerDisposableFixture fixture, string sql)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }

    private static Task<long> CountAsync(SqlServerDisposableFixture fixture, string table) => ScalarAsync(fixture, $"SELECT COUNT(*) FROM {table}");

    private static async Task<string> ReadNameAsync(SqlServerDisposableFixture fixture, Guid accountId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT display_name FROM dbo.accounts WHERE account_id=@id";
        command.Parameters.AddWithValue("@id", accountId);
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<List<string>> ReadHistoryAsync(SqlServerDisposableFixture fixture)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        var ids = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var id in await SqlServerAuthSchemaMigrator.ReadEfHistoryAsync(connection, default) ?? new HashSet<string>()) ids.Add(id);
        return [.. ids];
    }
}
