// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using PocketVault.Core.Cryptography;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.Auth;
using PocketVault.Web.Infrastructure.Email;
using PocketVault.Web.Infrastructure.SqlServer;
using PocketVault.Web.IntegrationTests.Rehearsal;
using Xunit.Abstractions;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Ensaio local (LocalDB descartável, dados sintéticos) da migração da base de PRODUÇÃO REAL, cujo histórico é só o legado
/// (<c>web_schema_migrations</c> com 8 passos, sem <c>__EFMigrationsHistory</c>). Substitui a premissa do ensaio anterior (baseline EF
/// em 20261116010000). Ver <c>docs/operations/plano-migrations-producao-2026-11-24.md</c>. Nunca toca em produção.
/// </summary>
public sealed class ProductionLegacyMigrationRehearsalTests(ITestOutputHelper output)
{
    private static readonly string[] LegacyIds =
    [
        "20260920_w2a_auth", "20260921_w2b_encrypted_records", "20261011_admin_identity", "20261019_account_credentials",
        "20261019_commercial_catalog", "20261019_passkey_identity_data", "20261019_web_runtime_tables", "20261021_account_recovery_codes"
    ];

    [Fact]
    public async Task The_frozen_october_schema_equals_the_first_eight_current_legacy_steps_and_matches_the_production_shape()
    {
        var current = PocketVault.Web.Infrastructure.SqlServer.Migrations.LegacySchemaSteps.All.Take(8).ToArray();
        Assert.Equal(ProductionLegacySchema.Steps.Select(s => s.Id), current.Select(s => s.Id));
        Assert.Equal(ProductionLegacySchema.Steps.Select(s => s.Script.ReplaceLineEndings("\n")), current.Select(s => s.Script.ReplaceLineEndings("\n")));
        Assert.Equal(LegacyIds.Order(StringComparer.Ordinal), ProductionLegacySchema.Steps.Select(s => s.Id).Order(StringComparer.Ordinal));

        await using var db = new SqlServerDisposableFixture();
        await db.InitializeAsync();
        await ProductionLegacySchema.ApplyAsync(db.ConnectionString);
        var tables = await ScalarAsync(db, "SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0");
        output.WriteLine($"tabelas do esquema legado de outubro: {tables}");
        Assert.Equal(33L, tables); // igual às 33 tabelas observadas em produção
        Assert.Equal(0L, await ScalarAsync(db, "SELECT COUNT(*) FROM sys.tables WHERE name=N'__EFMigrationsHistory'"));
    }

    [Fact]
    public async Task The_current_version_refuses_the_legacy_schema_and_never_migrates_it_at_startup()
    {
        await using var db = new SqlServerDisposableFixture();
        await db.InitializeAsync();
        await ProductionLegacySchema.ApplyAsync(db.ConnectionString);
        await ProductionLegacySeed.SeedAsync(db.ConnectionString);
        var before = await DataSnapshot.CaptureAsync(db.ConnectionString);
        var schema = await SchemaFingerprint.ReadAsync(db.ConnectionString);

        var readiness = new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(db.ConnectionString));
        await Assert.ThrowsAsync<InvalidOperationException>(() => readiness.AcquireServingLeaseAsync(requireLeastPrivilege: false));

        Assert.Empty(DataSnapshot.Differences(before, await DataSnapshot.CaptureAsync(db.ConnectionString, before)));
        Assert.Equal(schema, await SchemaFingerprint.ReadAsync(db.ConnectionString));
        Assert.Equal(0L, await ScalarAsync(db, "SELECT COUNT(*) FROM sys.tables WHERE name=N'__EFMigrationsHistory'"));
    }

    [Fact]
    public async Task The_real_production_path_recognises_the_legacy_database_applies_everything_and_keeps_the_owner_able_to_sign_in()
    {
        await using var old = new SqlServerDisposableFixture();
        await using var fresh = new SqlServerDisposableFixture();
        await old.InitializeAsync();
        await fresh.InitializeAsync();
        var directory = Directory.CreateTempSubdirectory("pv-legacy-rehearsal-").FullName;
        try
        {
            await ProductionLegacySchema.ApplyAsync(old.ConnectionString);
            var owner = await ProductionLegacySeed.SeedAsync(old.ConnectionString);
            var before = await DataSnapshot.CaptureAsync(old.ConnectionString);
            var schemaBefore = await SchemaFingerprint.ReadAsync(old.ConnectionString);
            Assert.Equal(1L, before["accounts"].Rows);
            Assert.Equal(ProductionLegacySeed.AdminAuditRows, before["admin_auth_audit"].Rows);
            Assert.Equal(1L, before["account_login_challenges"].Rows);
            Assert.Equal(0L, before["encrypted_vault_records"].Rows);
            Assert.Equal(8L, before["web_schema_migrations"].Rows);

            // Sem prova: recusado antes de qualquer DDL.
            var rejected = await Assert.ThrowsAsync<ProductionMigrationBackupGateException>(() =>
                SqlServerSchemaMigrationCommand.RunAsync(old.ConnectionString, "Production", null, TimeProvider.System));
            Assert.Equal("proof-missing", rejected.ReasonCode);
            Assert.Equal(schemaBefore, await SchemaFingerprint.ReadAsync(old.ConnectionString));
            Assert.Empty(DataSnapshot.Differences(before, await DataSnapshot.CaptureAsync(old.ConnectionString, before)));

            // Backup e restauro reais + prova v2.
            var backup = await RehearsalBackup.CreateProofAsync(old, directory);
            output.WriteLine($"backup {backup.BakBytes} bytes: backup {backup.Backup.TotalSeconds:F2}s, verify {backup.Verify.TotalSeconds:F2}s, restore {backup.Restore.TotalSeconds:F2}s; {backup.Tables} tabelas, {backup.Rows} linhas");

            var clock = Stopwatch.StartNew();
            var status = await SqlServerSchemaMigrationCommand.RunAsync(old.ConnectionString, "Production", backup.ProofPath, TimeProvider.System);
            output.WriteLine($"--migrate-schema (Production, prova v2): {status} em {clock.Elapsed.TotalSeconds:F2}s");
            Assert.Equal(SqlServerSchemaMigrationCommand.StatusValidated, status);

            // Histórico: 20 legados + todas as migrations EF (baseline semeado + as posteriores).
            var allEf = SqlServerAuthSchemaMigrator.GetEfMigrationIds();
            Assert.Equal(allEf.Order(StringComparer.Ordinal), await ReadHistoryAsync(old));
            Assert.Equal(20L, await ScalarAsync(old, "SELECT COUNT(*) FROM dbo.web_schema_migrations"));
            output.WriteLine("passos legados aplicados: " + string.Join(", ", SqlServerAuthSchemaMigrator.GetMigrationIds().Except(LegacyIds)));
            output.WriteLine("migrations EF registadas (" + allEf.Count + "): " + string.Join(", ", allEf));

            // Dados: só web_schema_migrations (8 -> 20) muda nas tabelas antigas.
            var after = await DataSnapshot.CaptureAsync(old.ConnectionString, before);
            var differences = DataSnapshot.Differences(before, after);
            Assert.StartsWith("web_schema_migrations: 8->20", Assert.Single(differences), StringComparison.Ordinal);
            foreach (var table in before.Keys.Where(t => t != "web_schema_migrations"))
                Assert.True(before[table].Sha256 == after[table].Sha256 && before[table].Rows == after[table].Rows, table);

            // Esquema final = base nova; preflight; prontidão do Server.
            await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(fresh.ConnectionString)).MigrateAsync();
            Assert.Empty(SchemaFingerprint.Differences(await SchemaFingerprint.ReadAsync(fresh.ConnectionString), await SchemaFingerprint.ReadAsync(old.ConnectionString)));
            await using (var lease = await new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(old.ConnectionString)).AcquireServingLeaseAsync(requireLeastPrivilege: false))
                Assert.True(lease.IsHealthy);
            await AssertPreflightPassesAsync(old);

            // Efeitos da migração sobre a conta herdada: email_verified=1 (DEFAULT 1 da migration histórica), mas SEM prova duradoura.
            Assert.Equal(1L, await ScalarAsync(old, "SELECT COUNT(*) FROM dbo.accounts WHERE email_verified=1"));
            Assert.Equal(0L, await ScalarAsync(old, "SELECT COUNT(*) FROM dbo.account_email_proofs"));
            Assert.Equal(1L, await ScalarAsync(old, "SELECT COUNT(*) FROM dbo.account_quota_locks"));
            Assert.Equal(0L, await ScalarAsync(old, "SELECT used_bytes FROM dbo.cloud_storage_usage"));

            // O Owner autentica-se (password + TOTP) pelo serviço real.
            var auth = new SqlServerAuthStore(old.ConnectionString);
            var session = await SignInAsync(old, auth, owner);
            Assert.False(await auth.HasCurrentEmailProofAsync(owner.AccountId, CancellationToken.None));
            Assert.True((await auth.FindByAccountIdAsync(owner.AccountId, CancellationToken.None))!.EmailVerified);
            Assert.NotNull(await auth.ResolveSessionAsync(session, CancellationToken.None));

            // Caminho de recuperação desenhado: verificação por email dá a prova e revoga o acesso anterior.
            var outbox = new SqlServerEmailOutbox(old.ConnectionString, new EphemeralDataProtectionProvider());
            var withOutbox = new SqlServerAuthStore(old.ConnectionString, outbox);
            var email = new AccountEmailService(withOutbox, withOutbox, outbox, new PasswordHasher<AccountIdentity>(), "https://pocketvault.pt");
            await email.RequestVerificationAsync(owner.Email, CancellationToken.None);
            var delivery = await outbox.ClaimAsync(DateTimeOffset.UtcNow.AddSeconds(30), CancellationToken.None);
            Assert.NotNull(delivery);
            var match = Regex.Match(outbox.Read(delivery!).TextBody, @"#verify=([A-Za-z0-9_-]{43})", RegexOptions.CultureInvariant);
            Assert.True(match.Success);
            Assert.True(await email.ConfirmEmailAsync(match.Groups[1].Value, CancellationToken.None));
            Assert.True(await auth.HasCurrentEmailProofAsync(owner.AccountId, CancellationToken.None));
            Assert.Null(await auth.ResolveSessionAsync(session, CancellationToken.None));
            Assert.NotEmpty(await SignInAsync(old, auth, owner, skipCodeReplay: true));

            // Idempotência: sem prova nova a repetição é recusada (a base mudou); com prova nova é validada e nada muda.
            var again = await Assert.ThrowsAsync<ProductionMigrationBackupGateException>(() =>
                SqlServerSchemaMigrationCommand.RunAsync(old.ConnectionString, "Production", backup.ProofPath, TimeProvider.System));
            Assert.Equal("database-mismatch", again.ReasonCode);
            var second = await RehearsalBackup.CreateProofAsync(old, Path.Combine(directory, "second"));
            var schemaDone = await SchemaFingerprint.ReadAsync(old.ConnectionString);
            var dataDone = await DataSnapshot.CaptureAsync(old.ConnectionString);
            Assert.Equal("validated", await SqlServerSchemaMigrationCommand.RunAsync(old.ConnectionString, "Production", second.ProofPath, TimeProvider.System));
            Assert.Equal(schemaDone, await SchemaFingerprint.ReadAsync(old.ConnectionString));
            Assert.Empty(DataSnapshot.Differences(dataDone, await DataSnapshot.CaptureAsync(old.ConnectionString, dataDone)));

            // Reversão suportada: restaurar o .bak pré-migração repõe o esquema e os dados legados exatamente.
            await RehearsalBackup.RestoreOverAsync(old, backup.BakPath);
            Assert.Equal(schemaBefore, await SchemaFingerprint.ReadAsync(old.ConnectionString));
            Assert.Empty(DataSnapshot.Differences(before, await DataSnapshot.CaptureAsync(old.ConnectionString, before)));
            Assert.Equal(0L, await ScalarAsync(old, "SELECT COUNT(*) FROM sys.tables WHERE name=N'__EFMigrationsHistory'"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(old.ConnectionString)).AcquireServingLeaseAsync(false));
            var third = await RehearsalBackup.CreateProofAsync(old, Path.Combine(directory, "third"));
            Assert.Equal("validated", await SqlServerSchemaMigrationCommand.RunAsync(old.ConnectionString, "Production", third.ProofPath, TimeProvider.System));
        }
        finally { SqlConnection.ClearAllPools(); try { Directory.Delete(directory, true); } catch (IOException) { } }
    }

    [Theory]
    [InlineData("legacy")]
    [InlineData("ef")]
    public async Task A_failure_midway_keeps_completed_steps_needs_a_fresh_proof_and_the_rerun_completes(string where)
    {
        await using var db = new SqlServerDisposableFixture();
        await db.InitializeAsync();
        var directory = Directory.CreateTempSubdirectory("pv-legacy-midway-").FullName;
        try
        {
            await ProductionLegacySchema.ApplyAsync(db.ConnectionString);
            await ProductionLegacySeed.SeedAsync(db.ConnectionString);
            var before = await DataSnapshot.CaptureAsync(db.ConnectionString);
            // legacy: tabela malformada no último passo legado (THROW 51003); ef: objeto com o nome de uma tabela da última migration.
            if (where == "legacy") await ExecAsync(db, "CREATE TABLE dbo.account_quota_locks(account_id uniqueidentifier NOT NULL, x int NULL);");
            else await ExecAsync(db, "CREATE TABLE dbo.feedback_invitations(x int NOT NULL);");

            var first = await RehearsalBackup.CreateProofAsync(db, Path.Combine(directory, "a"));
            await Assert.ThrowsAnyAsync<Exception>(() => SqlServerSchemaMigrationCommand.RunAsync(db.ConnectionString, "Production", first.ProofPath, TimeProvider.System));
            var legacyDone = await ScalarAsync(db, "SELECT COUNT(*) FROM dbo.web_schema_migrations");
            output.WriteLine($"{where}: após a falha, histórico legado {legacyDone}; EF history existe: {await ScalarAsync(db, "SELECT COUNT(*) FROM sys.tables WHERE name=N'__EFMigrationsHistory'")}");
            Assert.Equal(where == "legacy" ? 19L : 20L, legacyDone);
            Assert.Empty(DataSnapshot.Differences(before.Where(p => p.Key != "web_schema_migrations").ToDictionary(), await DataSnapshot.CaptureAsync(db.ConnectionString, before)));

            // O fingerprint mudou: a prova antiga já não serve; remover a causa e refazer backup e prova.
            await ExecAsync(db, where == "legacy" ? "DROP TABLE dbo.account_quota_locks;" : "DROP TABLE dbo.feedback_invitations;");
            var stale = await Assert.ThrowsAsync<ProductionMigrationBackupGateException>(() =>
                SqlServerSchemaMigrationCommand.RunAsync(db.ConnectionString, "Production", first.ProofPath, TimeProvider.System));
            Assert.Equal("database-mismatch", stale.ReasonCode);
            var second = await RehearsalBackup.CreateProofAsync(db, Path.Combine(directory, "b"));
            Assert.Equal("validated", await SqlServerSchemaMigrationCommand.RunAsync(db.ConnectionString, "Production", second.ProofPath, TimeProvider.System));
            Assert.Equal(SqlServerAuthSchemaMigrator.GetEfMigrationIds().Order(StringComparer.Ordinal), await ReadHistoryAsync(db));
            var done = await DataSnapshot.CaptureAsync(db.ConnectionString, before);
            Assert.StartsWith("web_schema_migrations: 8->20", Assert.Single(DataSnapshot.Differences(before, done)), StringComparison.Ordinal);
        }
        finally { SqlConnection.ClearAllPools(); try { Directory.Delete(directory, true); } catch (IOException) { } }
    }

    [Fact]
    public async Task The_migrated_legacy_database_works_with_the_least_privilege_runtime_role_and_both_grant_scripts()
    {
        await using var db = new SqlServerDisposableFixture();
        await using var other = new SqlServerDisposableFixture();
        await db.InitializeAsync();
        await other.InitializeAsync();
        await ProductionLegacySchema.ApplyAsync(db.ConnectionString);
        var owner = await ProductionLegacySeed.SeedAsync(db.ConnectionString);
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(db.ConnectionString)).MigrateAsync();
        await using var runtime = await SqlServerRuntimePrincipal.CreateAsync(db, other);

        // Sem billing_*: o script principal basta; o de billing falha sem conceder nada.
        await runtime.GrantCombinedRuntimePermissionsAsync();
        var runtimeConnection = runtime.ForDatabase(db);
        await using (var lease = await new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(runtimeConnection)).AcquireServingLeaseAsync(requireLeastPrivilege: true))
            Assert.True(lease.IsHealthy);

        // O Owner entra com a identidade de menor privilégio (INSERT em web_sessions, UPDATE do TOTP, consumo do desafio).
        var session = await SignInAsync(db, new SqlServerAuthStore(runtimeConnection), owner, runtimeConnection);
        Assert.NotEmpty(session);

    }

    private async Task<string> SignInAsync(SqlServerDisposableFixture db, SqlServerAuthStore auth, ProductionLegacyOwner owner,
        string? connection = null, bool skipCodeReplay = false)
    {
        connection ??= db.ConnectionString;
        var totpStore = new SqlServerTotpStore(connection, owner.VaultId);
        var totp = new TotpAccountService(totpStore, auth, new PassThroughProtector(), new NoQr(), NullLogger<TotpAccountService>.Instance);
        var login = new AccountPasswordService(auth, new PasswordHasher<AccountIdentity>(), totp);
        var start = await login.BeginAsync(owner.Email, owner.Password, CancellationToken.None);
        var unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (skipCodeReplay ? TotpVerification.PeriodSeconds : 0);
        var result = await login.CompleteTotpAsync(start.ChallengeId, Totp.Compute(owner.TotpSecret, unix), CancellationToken.None);
        Assert.Equal(TotpSignInOutcome.Signed, result.Outcome);
        return result.Token!;
    }

    private static async Task AssertPreflightPassesAsync(SqlServerDisposableFixture db, bool billingSandboxExpected = false)
    {
        await using var connection = new SqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        async Task<List<string>> ColumnAsync(string sql)
        {
            var list = new List<string>();
            await using var command = new SqlCommand(sql, connection);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) list.Add(reader.GetString(0));
            return list;
        }
        string server, principal;
        int level;
        await using (var command = new SqlCommand("SELECT CONVERT(nvarchar(256),SERVERPROPERTY('ServerName')), ORIGINAL_LOGIN(), compatibility_level FROM sys.databases WHERE database_id=DB_ID();", connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            server = reader.GetString(0); principal = reader.GetString(1); level = reader.GetByte(2);
        }
        var builder = new SqlConnectionStringBuilder(db.ConnectionString);
        PocketVault.DatabasePreflight.SqlServerPreflightPolicy.Validate(builder, builder.DataSource, server, builder.InitialCatalog, principal,
            new PocketVault.DatabasePreflight.SqlServerPreflightIdentity(server, builder.InitialCatalog, principal, level,
                await ColumnAsync("SELECT migration_id FROM web_schema_migrations;"),
                await ColumnAsync("SELECT name FROM sys.tables WHERE is_ms_shipped=0;"),
                await ColumnAsync("SELECT MigrationId FROM dbo.__EFMigrationsHistory;")), billingSandboxExpected);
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

    private static async Task<List<string>> ReadHistoryAsync(SqlServerDisposableFixture fixture)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        var ids = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var id in await SqlServerAuthSchemaMigrator.ReadEfHistoryAsync(connection, default) ?? new HashSet<string>()) ids.Add(id);
        return [.. ids];
    }

    private sealed class PassThroughProtector : ITotpSecretProtector
    {
        public byte[] Protect(ReadOnlySpan<byte> secret) => secret.ToArray();
        public byte[]? Unprotect(byte[] protectedSecret) => protectedSecret.ToArray();
    }

    private sealed class NoQr : ITotpQrRenderer
    {
        public string[] Rows(string text) => [];
    }
}
