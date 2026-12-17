// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using PocketVault.Web.IntegrationTests.Rehearsal;
using PocketVault.WebBackup.Bundles;
using PocketVault.WebBackup.Recovery;

namespace PocketVault.WebBackup.Tests.Recovery;

/// <summary>
/// ADR-0099: o <c>restore-check</c> tem de conseguir validar o backup PRÉ-migração da produção (esquema legado de 8 passos,
/// 33 tabelas, sem <c>feedback_*</c>), senão a prova v2 exigida pelo gate nunca existe. Só usa dados sintéticos e bases
/// com nome único na LocalDB, apagadas no fim.
/// </summary>
public sealed class RecoveryValidatorProductionBaselineTests
{
    private const string LocalDb = "Server=(localdb)\\MSSQLLocalDB;Integrated Security=true;Initial Catalog=master;Encrypt=false;";

    [Fact]
    public async Task The_frozen_production_legacy_schema_restores_and_validates()
    {
        var report = await RestoreAndValidateAsync(connectionString => ProductionLegacySchema.ApplyAsync(connectionString));
        Assert.True(report.IsRecoveryValidated, string.Join(",", report.Failures.Select(f => f.Code)));
        Assert.Empty(report.Failures);
        Assert.Equal(33, report.RequiredTablesFound);
    }

    [Fact]
    public async Task A_legacy_baseline_missing_a_baseline_table_is_still_rejected()
    {
        var report = await RestoreAndValidateAsync(async connectionString =>
        {
            await ProductionLegacySchema.ApplyAsync(connectionString);
            await ExecuteAsync(connectionString, "DROP TABLE account_recovery_codes;");
        });
        Assert.False(report.IsRecoveryValidated);
        Assert.Contains(report.Failures, f => f.Code == "SQL_SCHEMA_INCOMPATIBLE");
    }

    [Fact]
    public async Task Feedback_tables_without_the_feedback_migration_are_rejected()
    {
        var report = await RestoreAndValidateAsync(async connectionString =>
        {
            await ProductionLegacySchema.ApplyAsync(connectionString);
            await ExecuteAsync(connectionString, "CREATE TABLE feedback_submissions(id int NULL); CREATE TABLE feedback_admin_audit(id int NULL);");
        });
        Assert.False(report.IsRecoveryValidated);
        Assert.Contains(report.Failures, f => f.Code == "SQL_SCHEMA_INCOMPATIBLE");
    }

    [Fact]
    public async Task The_feedback_migration_without_its_tables_is_rejected()
    {
        var report = await RestoreAndValidateAsync(async connectionString =>
        {
            await ProductionLegacySchema.ApplyAsync(connectionString);
            await ExecuteAsync(connectionString, "INSERT INTO web_schema_migrations(migration_id,applied_utc) VALUES(N'20261023_feedback_support',SYSDATETIMEOFFSET());");
        });
        Assert.False(report.IsRecoveryValidated);
        Assert.Contains(report.Failures, f => f.Code == "SQL_SCHEMA_INCOMPATIBLE");
    }

    [Fact]
    public async Task The_current_contract_with_feedback_tables_and_migration_still_validates()
    {
        var report = await RestoreAndValidateAsync(async connectionString =>
        {
            await ProductionLegacySchema.ApplyAsync(connectionString);
            await ExecuteAsync(connectionString, "CREATE TABLE feedback_submissions(id int NULL); CREATE TABLE feedback_admin_audit(id int NULL); INSERT INTO web_schema_migrations(migration_id,applied_utc) VALUES(N'20261023_feedback_support',SYSDATETIMEOFFSET());");
        });
        Assert.True(report.IsRecoveryValidated, string.Join(",", report.Failures.Select(f => f.Code)));
        Assert.Equal(35, report.RequiredTablesFound);
    }

    private static async Task<RecoveryValidationReport> RestoreAndValidateAsync(Func<string, Task> buildSchema)
    {
        var root = Path.Combine(Path.GetTempPath(), "pv-baseline-" + Guid.NewGuid().ToString("N"));
        var staging = Path.Combine(root, "stage");
        var bundleRoot = Path.Combine(root, "bundle");
        Directory.CreateDirectory(staging);
        Directory.CreateDirectory(Path.Combine(bundleRoot, "database"));
        var source = "PocketVaultTest_" + Guid.NewGuid().ToString("N");
        var created = false;
        try
        {
            await ExecuteAsync(LocalDb, $"CREATE DATABASE [{source}];");
            created = true;
            var cs = new SqlConnectionStringBuilder(LocalDb) { InitialCatalog = source }.ConnectionString;
            await buildSchema(cs);
            var bak = Path.Combine(bundleRoot, "database", "pocketvault.bak");
            await ExecuteAsync(LocalDb, $"BACKUP DATABASE [{source}] TO DISK=N'{bak.Replace("'", "''")}' WITH INIT,COPY_ONLY,CHECKSUM;");
            var info = new FileInfo(bak);
            var hash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(bak)));
            var manifest = new BackupManifest(1, DateTimeOffset.UtcNow, new string('A', 40), false,
                [new BackupManifestEntry("database/pocketvault.bak", info.Length, hash, DateTimeOffset.UtcNow)]);
            await using var target = await DisposableSqlTarget.CreateAsync(LocalDb, staging, CancellationToken.None);
            return await new RecoveryValidator().ValidateAsync(bundleRoot, manifest, target, CancellationToken.None);
        }
        finally
        {
            if (created) await ExecuteAsync(LocalDb, $"IF DB_ID(N'{source}') IS NOT NULL BEGIN ALTER DATABASE [{source}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{source}]; END;");
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 120 };
        await command.ExecuteNonQueryAsync();
    }
}
