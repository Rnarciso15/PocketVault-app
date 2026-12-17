// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Infrastructure.SqlServer;

public sealed partial class SqlServerAuthSchemaReadinessChecker
{
    private readonly SqlServerConnectionProvider _provider;

    private static readonly string[] RequiredMigrationIds = SqlServerAuthSchemaMigrator.GetMigrationIds().ToArray();

    private readonly IReadOnlySet<string> _additionalTables;

    /// <param name="additionalTables">
    /// Tabelas obrigatórias de um schema adicional explicitamente composto. Vazio quando a funcionalidade não está ativa.
    /// </param>
    public SqlServerAuthSchemaReadinessChecker(SqlServerConnectionProvider provider, SqlServerAdditionalSchemaTables? additionalTables = null)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _additionalTables = additionalTables?.TableNames ?? new HashSet<string>(StringComparer.Ordinal);
    }

    public async Task<SqlServerSchemaServingLease> AcquireServingLeaseAsync(bool requireLeastPrivilege = true, CancellationToken cancellationToken = default)
    {
        var connection = new SqlConnection(_provider.ConnectionString);
        var lockAcquired = false;
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            if (!await SqlServerAuthSchemaMigrator.TryAcquireLockAsync(connection, exclusive: false, timeoutMs: 0, cancellationToken).ConfigureAwait(false))
                throw new InvalidOperationException("A SQL Server schema migration is in progress; the Server will not start.");
            lockAcquired = true;

            var applied = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
            await using (var cmd = new SqlCommand("SELECT migration_id,applied_utc FROM web_schema_migrations", connection))
            {
                await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) applied.Add(reader.GetString(0), reader.GetDateTimeOffset(1));
            }

            var knownMigrations = RequiredMigrationIds.Concat(SqlServerAuthSchemaMigrator.GetCompatibleHistoricalMigrationIds()).ToHashSet(StringComparer.Ordinal);
            if (RequiredMigrationIds.Any(id => !applied.ContainsKey(id))
                || applied.Keys.Any(id => !knownMigrations.Contains(id)))
                throw new InvalidOperationException("The SQL Server schema migration history is not compatible.");
            SqlServerAuthSchemaMigrator.ValidateMigrationHistory(applied);
            await SqlServerAuthSchemaMigrator.ValidateCompatiblePhase5SchemaAsync(connection, applied.Keys, cancellationToken).ConfigureAwait(false);

            // ADR-0076: o histórico EF tem de coincidir exatamente com as migrations desta versão (nem pendentes, nem
            // desconhecidas). A versão do Server não migra; só o comando explícito o faz.
            var efApplied = await SqlServerAuthSchemaMigrator.ReadEfHistoryAsync(connection, cancellationToken).ConfigureAwait(false);
            if (efApplied is null || !efApplied.SetEquals(SqlServerAuthSchemaMigrator.GetEfMigrationIds()))
                throw new InvalidOperationException("The SQL Server schema migration history is not compatible.");

            var actualTables = new HashSet<string>(StringComparer.Ordinal);
            await using (var cmd = new SqlCommand("SELECT name FROM sys.tables WHERE is_ms_shipped=0", connection))
            await using (var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) actualTables.Add(reader.GetString(0));
            if (_additionalTables.Any(table => !actualTables.Contains(table)))
                throw new InvalidOperationException("The SQL Server schema structure is incompatible with this Server version.");
            actualTables.ExceptWith(_additionalTables);
            var expectedTables = new HashSet<string>(SqlServerSchemaContract.RequiredTableNames, StringComparer.Ordinal);
            if (applied.ContainsKey("20261102_account_email_tokens")) expectedTables.Add("account_email_tokens");
            if (applied.ContainsKey("20261102_transactional_email_outbox")) expectedTables.Add("transactional_email_outbox");
            if (!actualTables.SetEquals(expectedTables))
                throw new InvalidOperationException("The SQL Server schema structure is incompatible with this Server version.");

            var actualColumns = new HashSet<string>(StringComparer.Ordinal);
            await using (var cmd = new SqlCommand("SELECT t.name + N'.' + c.name FROM sys.tables t JOIN sys.columns c ON c.object_id=t.object_id WHERE t.is_ms_shipped=0", connection))
            await using (var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) actualColumns.Add(reader.GetString(0));
            if (!SqlServerSchemaContract.RequiredColumnNames.IsSubsetOf(actualColumns))
                throw new InvalidOperationException("The SQL Server schema structure is incompatible with this Server version.");

            var actualIndexes = new HashSet<string>(StringComparer.Ordinal);
            await using (var cmd = new SqlCommand("SELECT t.name + N'.' + i.name FROM sys.tables t JOIN sys.indexes i ON i.object_id=t.object_id WHERE t.is_ms_shipped=0 AND i.name IS NOT NULL", connection))
            await using (var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) actualIndexes.Add(reader.GetString(0));
            if (!SqlServerSchemaContract.RequiredIndexNames.IsSubsetOf(actualIndexes))
                throw new InvalidOperationException("The SQL Server schema indexes are incompatible with this Server version.");

            await SqlServerSchemaContract.EnsureQuotaUploadContractAsync(connection, cancellationToken).ConfigureAwait(false);
            await SqlServerSchemaContract.EnsureEmailVerificationContractAsync(connection, cancellationToken).ConfigureAwait(false);
            await SqlServerSchemaContract.EnsureEmailTokenContractAsync(connection, cancellationToken).ConfigureAwait(false);
            await SqlServerSchemaContract.EnsureEmailOutboxContractAsync(connection, cancellationToken).ConfigureAwait(false);
            await SqlServerSchemaContract.EnsureEmailProofContractAsync(connection, cancellationToken).ConfigureAwait(false);
            await SqlServerSchemaContract.EnsureAuthRevocationContractAsync(connection, cancellationToken).ConfigureAwait(false);
            await SqlServerSchemaContract.EnsureImmutabilityTriggersAsync(connection, cancellationToken).ConfigureAwait(false);
            await SqlServerSchemaContract.EnsurePostBaselineContractAsync(connection, cancellationToken).ConfigureAwait(false);

            if (requireLeastPrivilege)
            {
                await using var privilege = new SqlCommand("SELECT CASE WHEN IS_ROLEMEMBER('db_owner')=1 OR IS_ROLEMEMBER('db_ddladmin')=1 OR HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','ALTER')=1 OR HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CONTROL')=1 OR HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE TABLE')=1 THEN 1 ELSE 0 END", connection);
                if (Convert.ToInt32(await privilege.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) != 0)
                    throw new InvalidOperationException("The SQL Server runtime identity has schema modification privileges.");

                // Falha fechada: a ausência de DDL não prova que o runtime consegue servir (ADR-0076, scripts/sql).
                var missing = await FindMissingRuntimePrivilegesAsync(connection, cancellationToken).ConfigureAwait(false);
                if (missing.Count > 0)
                    throw new InvalidOperationException("The SQL Server runtime identity lacks required privileges (" + missing.Count
                        + "): " + string.Join("; ", missing.Take(8)) + (missing.Count > 8 ? "; ..." : string.Empty)
                        + ". Apply scripts/sql/Grant-RuntimePermissions.sql.");

                // Negações: o que o runtime nunca pode ter, mesmo que o resto esteja certo (ADR-0076, runbook).
                var forbidden = await FindForbiddenRuntimePrivilegesAsync(connection, cancellationToken).ConfigureAwait(false);
                if (forbidden.Count > 0)
                    throw new InvalidOperationException("The SQL Server runtime identity holds forbidden privileges (" + forbidden.Count
                        + "): " + string.Join("; ", forbidden.Take(8)) + (forbidden.Count > 8 ? "; ..." : string.Empty) + ".");
            }

            lockAcquired = false;
            return new SqlServerSchemaServingLease(connection);
        }
        catch (Exception exception)
        {
            if (lockAcquired && connection.State == ConnectionState.Open
                && !await SqlServerAuthSchemaMigrator.ReleaseLockAsync(connection).ConfigureAwait(false))
                SqlConnection.ClearPool(connection);
            await connection.DisposeAsync().ConfigureAwait(false);
            if (exception is SqlException sql)
                throw new InvalidOperationException("The SQL Server schema is unavailable or incompatible; the Server will not start."
                    // Caso mais comum num arranque novo: o papel de runtime ainda não recebeu os privilégios (sem nomes nem detalhes).
                    + (requireLeastPrivilege && sql.Number is 208 or 229 or 230 or 297 or 300
                        ? " If the runtime role was just created, apply scripts/sql/Grant-RuntimePermissions.sql." : string.Empty));
            throw;
        }
    }
}

public sealed partial class SqlServerAuthSchemaReadinessChecker
{
    /// <summary>Privilégios da matriz que a identidade atual não tem. Só nomes de objetos do schema; nunca identidades.</summary>
    private static async Task<List<string>> FindMissingRuntimePrivilegesAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        var rows = new List<string>();
        foreach (var table in SqlServerRuntimeGrantMatrix.HistoryTables)
            rows.Add($"(N'dbo.{table}',N'SELECT',NULL)");
        foreach (var (table, permission) in SqlServerRuntimeGrantMatrix.TablePermissions)
            rows.Add($"(N'dbo.{table}',N'{permission}',NULL)");
        foreach (var (table, column) in SqlServerRuntimeGrantMatrix.UpdateColumns)
            rows.Add($"(N'dbo.{table}',N'UPDATE',N'{column}')");

        var sql = "SELECT t.obj,t.perm,t.col FROM (VALUES " + string.Join(",", rows) + ") AS t(obj,perm,col) "
            + "WHERE ISNULL(CASE WHEN t.col IS NULL THEN HAS_PERMS_BY_NAME(t.obj,N'OBJECT',t.perm) "
            + "ELSE HAS_PERMS_BY_NAME(t.obj,N'OBJECT',t.perm,t.col,N'COLUMN') END,0)<>1 ORDER BY t.obj,t.perm,t.col;";
        var missing = new List<string>();
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            missing.Add(reader.GetString(1) + " " + reader.GetString(0) + (reader.IsDBNull(2) ? string.Empty : "(" + reader.GetString(2) + ")"));
        return missing;
    }
}

public sealed partial class SqlServerAuthSchemaReadinessChecker
{
    private static readonly string[] AppendOnlyTables =
        ["admin_auth_audit", "feedback_admin_audit", "commercial_catalog_audit", "commercial_catalog_versions", "beta_access_audit"];

    /// <summary>Privilégios proibidos ao runtime que a identidade atual tem. Só nomes de papéis fixos e de objetos do schema.</summary>
    private static async Task<List<string>> FindForbiddenRuntimePrivilegesAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        // As causas mais amplas primeiro: a mensagem mostra só as primeiras e as derivadas (DELETE em tudo) vêm depois.
        var parts = new List<string>
        {
            "SELECT N'CONTROL SCHEMA::dbo' AS item WHERE HAS_PERMS_BY_NAME(N'dbo',N'SCHEMA',N'CONTROL')=1",
            "SELECT N'ALTER SCHEMA::dbo' WHERE HAS_PERMS_BY_NAME(N'dbo',N'SCHEMA',N'ALTER')=1"
        };
        foreach (var role in new[] { "db_datawriter", "db_datareader", "db_securityadmin", "db_accessadmin" })
            parts.Add($"SELECT N'{role}' WHERE IS_ROLEMEMBER(N'{role}')=1");
        parts.Add("SELECT N'DELETE dbo.accounts' WHERE HAS_PERMS_BY_NAME(N'dbo.accounts',N'OBJECT',N'DELETE')=1");
        parts.Add("SELECT N'INSERT dbo.admin_principals' WHERE HAS_PERMS_BY_NAME(N'dbo.admin_principals',N'OBJECT',N'INSERT')=1");
        parts.Add("SELECT N'DELETE dbo.admin_principals' WHERE HAS_PERMS_BY_NAME(N'dbo.admin_principals',N'OBJECT',N'DELETE')=1");
        foreach (var table in AppendOnlyTables)
        {
            parts.Add($"SELECT N'DELETE dbo.{table}' WHERE HAS_PERMS_BY_NAME(N'dbo.{table}',N'OBJECT',N'DELETE')=1");
            parts.Add($"SELECT N'UPDATE dbo.{table}' WHERE EXISTS(SELECT 1 FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.{table}') "
                + $"AND HAS_PERMS_BY_NAME(N'dbo.{table}',N'OBJECT',N'UPDATE',c.name,N'COLUMN')=1)");
        }
        var found = new List<string>();
        await using var command = new SqlCommand(string.Join(" UNION ALL ", parts), connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) found.Add(reader.GetString(0));
        return found;
    }
}

/// <summary>Tabelas obrigatórias de uma composição com schema adicional; não aplica nem migra schema.</summary>
public sealed record SqlServerAdditionalSchemaTables(IReadOnlySet<string> TableNames);

public sealed class SqlServerSchemaServingLease : IAsyncDisposable
{
    private readonly SqlConnection _connection;
    private Action? _lossCallback;
    private int _disposed;

    public SqlServerSchemaServingLease(SqlConnection connection)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _connection.StateChange += OnStateChange;
    }

    public bool IsHealthy => Volatile.Read(ref _disposed) == 0 && _connection.State == ConnectionState.Open;

    public void RegisterLossCallback(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        _lossCallback = callback;
        if (!IsHealthy) Interlocked.Exchange(ref _lossCallback, null)?.Invoke();
    }

    private void OnStateChange(object? sender, StateChangeEventArgs args)
    {
        if (args.CurrentState is ConnectionState.Broken or ConnectionState.Closed)
            Interlocked.Exchange(ref _lossCallback, null)?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _connection.StateChange -= OnStateChange;
        if (_connection.State == ConnectionState.Open)
            _ = await SqlServerAuthSchemaMigrator.ReleaseLockAsync(_connection).ConfigureAwait(false);
        await _connection.DisposeAsync().ConfigureAwait(false);
    }
}
