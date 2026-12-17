// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using PocketVault.Web.Infrastructure.Auth;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>Comando explícito de migração do esquema Web SQL Server (única via de DDL).</summary>
public static class SqlServerSchemaMigrationCommand
{
    public const string Argument = "--migrate-schema";

    /// <summary>Chave de configuração do caminho da prova de restauro (<c>*.pvb.age.restore-proof.json</c>).</summary>
    public const string BackupProofPathKey = "PocketVault:Migration:BackupProofPath";

    public const string StatusValidated = "validated";
    public const string StatusNotRequiredEmpty = "not-required-empty";
    public const string StatusNotRequiredEnvironment = "not-required-environment";

    /// <summary>
    /// Lista de permissão explícita: só Development/Testing a apontar a um servidor local (LocalDB ou localhost) dispensam a
    /// prova. Qualquer outro ambiente (incluindo nome desconhecido ou omisso) exige-a sempre que a base tenha tabelas.
    /// </summary>
    public static bool IsBackupProofExempt(string? environmentName, string connectionString)
    {
        if (environmentName is not ("Development" or "Testing")) return false;
        try
        {
            var server = new SqlConnectionStringBuilder(connectionString).DataSource.Trim().ToLowerInvariant();
            if (server.StartsWith("tcp:", StringComparison.Ordinal)) server = server[4..];
            var host = server.Split(',', '\\')[0];
            return server.StartsWith("(localdb)\\", StringComparison.Ordinal) || host is "localhost" or "127.0.0.1" or "::1" or "[::1]" or "." or "(local)";
        }
        catch (Exception) { return false; }
    }

    /// <returns>O estado do gate: <c>validated</c>, <c>not-required-empty</c> ou <c>not-required-environment</c>.</returns>
    /// <exception cref="ProductionMigrationBackupGateException">A prova é exigida e foi rejeitada; nenhum DDL foi executado.</exception>
    public static async Task<string> RunAsync(string migrationConnectionString, string? environmentName, string? backupProofPath,
        TimeProvider time, CancellationToken cancellationToken = default)
    {
        var status = string.Empty;
        try
        {
            await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(migrationConnectionString)).MigrateAsync(async (connection, token) =>
                status = await EnforceBackupGateAsync(connection, migrationConnectionString, environmentName, backupProofPath, time, token).ConfigureAwait(false),
                cancellationToken).ConfigureAwait(false);
        }
        catch (SqlException failure)
        {
            // Sem servidor, base nem texto do motor: só o número do erro SQL.
            throw new InvalidOperationException($"The SQL Server schema migration failed (SQL error {failure.Number}).");
        }
        return status;
    }

    /// <summary>
    /// O mesmo gate para qualquer operação explícita que escreva numa base existente (migração, recontagem): ambiente isento,
    /// base vazia ou prova válida; caso contrário recusa antes de qualquer escrita.
    /// </summary>
    /// <exception cref="ProductionMigrationBackupGateException">A prova é exigida e foi rejeitada.</exception>
    public static async Task<string> EnforceBackupGateAsync(SqlConnection connection, string migrationConnectionString, string? environmentName,
        string? backupProofPath, TimeProvider time, CancellationToken cancellationToken)
    {
        if (IsBackupProofExempt(environmentName, migrationConnectionString)) return StatusNotRequiredEnvironment;
        var fingerprint = await ReadFingerprintIfNotEmptyAsync(connection, cancellationToken).ConfigureAwait(false);
        if (fingerprint is null) return StatusNotRequiredEmpty;
        ProductionMigrationBackupGate.Validate(backupProofPath, time.GetUtcNow(), fingerprint);
        return StatusValidated;
    }

    /// <returns>A impressão digital da base, ou <c>null</c> se não tem tabelas de utilizador (primeira instalação).</returns>
    private static async Task<string?> ReadFingerprintIfNotEmptyAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            await using var command = new SqlCommand("SELECT CASE WHEN EXISTS(SELECT 1 FROM sys.tables WHERE is_ms_shipped=0) THEN 1 ELSE 0 END", connection);
            if (Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) == 0)
                return null;
            return await MigrationDatabaseFingerprint.ReadAsync(connection, cancellationToken).ConfigureAwait(false);
        }
        catch (SqlException)
        {
            throw new InvalidOperationException("The SQL Server migration database could not be inspected; no schema change was made.");
        }
    }
}
