// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>
/// Operação administrativa explícita de schema (ADR-0066 b, ADR-0076): desde 2026-11-11 assenta nas migrations EF de
/// <see cref="WebSchemaMigrationsDbContext"/>; o lock de schema e as validações de histórico/contrato mantêm-se.
/// </summary>
public sealed class SqlServerAuthSchemaMigrator : IAuthSchemaMigrator
{
    private readonly SqlServerConnectionProvider _provider;

    public SqlServerAuthSchemaMigrator(SqlServerConnectionProvider provider) => _provider = provider ?? throw new ArgumentNullException(nameof(provider));

    private static readonly Lazy<string[]> EfMigrationIds = new(() =>
    {
        // Só constrói o modelo de migrations; a ligação nunca é aberta.
        using var context = new WebSchemaMigrationsDbContext(WebSchemaMigrationsDbContext.CreateOptions("Data Source=(local);Initial Catalog=PocketVaultModelOnly"));
        return context.Database.GetMigrations().ToArray();
    });

    /// <summary>
    /// Comando explícito de migração (ADR-0076). Sob o lock exclusivo de schema: valida os dois históricos, reconhece
    /// uma base existente (completa passos históricos em falta com a semântica anterior e semeia o baseline no histórico
    /// EF sem reaplicar DDL), delega no migrator do EF as migrations posteriores e valida os contratos. Nunca corre no
    /// arranque normal.
    /// </summary>
    public Task MigrateAsync(CancellationToken cancellationToken = default) => MigrateAsync(null, cancellationToken);

    /// <summary>Executa uma verificação da base sob o mesmo lock exclusivo que protege a migração.</summary>
    public async Task MigrateAsync(Func<SqlConnection, CancellationToken, Task>? underLockCheck, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqlConnection(_provider.ConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        if (!await TryAcquireLockAsync(connection, exclusive: true, timeoutMs: 0, cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException("A SQL Server schema migration is already in progress.");

        try
        {
            if (underLockCheck is not null)
                await underLockCheck(connection, cancellationToken).ConfigureAwait(false);

            var applied = await ReadLegacyHistoryAsync(connection, cancellationToken).ConfigureAwait(false);
            var efApplied = await ReadEfHistoryAsync(connection, cancellationToken).ConfigureAwait(false);
            ValidateEfHistory(efApplied);

            if (applied is not null)
            {
                var known = GetMigrationIds().ToHashSet(StringComparer.Ordinal);
                known.UnionWith(LegacySchemaSteps.CompatiblePhase5MigrationIds);
                if (applied.Keys.Any(id => !known.Contains(id)))
                    throw new InvalidOperationException("The SQL Server migration history contains an unknown version.");
                ValidateMigrationHistory(applied);
                await ValidateCompatiblePhase5SchemaAsync(connection, applied.Keys, cancellationToken).ConfigureAwait(false);
            }

            var fresh = applied is null && (efApplied is null || efApplied.Count == 0)
                && !await HasApplicationTablesAsync(connection, cancellationToken).ConfigureAwait(false);
            if (!fresh)
            {
                // Uma base com objetos mas sem o histórico legado não é reconhecível: nunca se adivinha o seu estado.
                if (applied is null)
                    throw new InvalidOperationException("The SQL Server database has objects without a recognised PocketVault schema history.");
                await ApplyMissingLegacyStepsAsync(connection, applied, cancellationToken).ConfigureAwait(false);
                await EnsureLegacyContractsAsync(connection, cancellationToken).ConfigureAwait(false);
                if (efApplied is null || !efApplied.Contains(LegacySchemaBaseline.Id))
                    await SeedBaselineHistoryAsync(connection, cancellationToken).ConfigureAwait(false);
            }

            await using (var context = new WebSchemaMigrationsDbContext(WebSchemaMigrationsDbContext.CreateOptions(_provider.ConnectionString)))
                await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);

            await InitializeCloudStorageUsageAsync(cancellationToken).ConfigureAwait(false);
            await EnsureLegacyContractsAsync(connection, cancellationToken).ConfigureAwait(false);
            await SqlServerSchemaContract.EnsurePostBaselineContractAsync(connection, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (!await ReleaseLockAsync(connection).ConfigureAwait(false))
                SqlConnection.ClearPool(connection);
        }
    }

    /// <summary>IDs das migrations EF conhecidas por esta versão, por ordem.</summary>
    public static IReadOnlyList<string> GetEfMigrationIds() => EfMigrationIds.Value;

    private async Task InitializeCloudStorageUsageAsync(CancellationToken cancellationToken)
    {
        await using var db = new VaultDbContext(new DbContextOptionsBuilder<VaultDbContext>()
            .UseSqlServer(_provider.ConnectionString).Options);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        var usage = await db.CloudStorageUsage.SingleOrDefaultAsync(x => x.Singleton, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The SQL Server cloud storage usage singleton is missing.");
        if (usage.UsedBytes is null)
        {
            var records = await db.Records.Where(x => !x.IsDeleted && x.Envelope != null)
                .Select(x => (long?)EF.Functions.DataLength(x.Envelope)).SumAsync(cancellationToken).ConfigureAwait(false);
            var documents = await db.Contents.Where(x => x.State == 2 && x.CiphertextBytes != null)
                .Select(x => x.CiphertextBytes).SumAsync(cancellationToken).ConfigureAwait(false);
            var reservations = await db.QuotaReservations.Select(x => (long?)x.ReservedBytes)
                .SumAsync(cancellationToken).ConfigureAwait(false);
            usage.UsedBytes = checked((records ?? 0) + (documents ?? 0) + (reservations ?? 0));
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Recusa um histórico EF com versões desconhecidas ou com migrations posteriores sem o baseline.</summary>
    public static void ValidateEfHistory(IReadOnlySet<string>? efApplied)
    {
        if (efApplied is null || efApplied.Count == 0) return;
        if (efApplied.Any(id => !EfMigrationIds.Value.Contains(id, StringComparer.Ordinal)))
            throw new InvalidOperationException("The SQL Server EF migration history contains an unknown version.");
        if (!efApplied.Contains(LegacySchemaBaseline.Id))
            throw new InvalidOperationException("The SQL Server EF migration history is incompatible: the schema baseline is missing.");
    }

    internal static async Task<Dictionary<string, DateTimeOffset>?> ReadLegacyHistoryAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        if (!await ObjectExistsAsync(connection, "dbo.web_schema_migrations", cancellationToken).ConfigureAwait(false)) return null;
        var applied = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        await using var command = new SqlCommand("SELECT migration_id,applied_utc FROM dbo.web_schema_migrations", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) applied.Add(reader.GetString(0), reader.GetDateTimeOffset(1));
        return applied;
    }

    /// <summary>Devolve null se a tabela de histórico EF não existir.</summary>
    public static async Task<IReadOnlySet<string>?> ReadEfHistoryAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        if (!await ObjectExistsAsync(connection, WebSchemaMigrationsDbContext.HistorySchema + "." + WebSchemaMigrationsDbContext.HistoryTable, cancellationToken).ConfigureAwait(false))
            return null;
        var applied = new HashSet<string>(StringComparer.Ordinal);
        await using var command = new SqlCommand("SELECT MigrationId FROM dbo.__EFMigrationsHistory", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) applied.Add(reader.GetString(0));
        return applied;
    }

    private static async Task<bool> ObjectExistsAsync(SqlConnection connection, string name, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("SELECT CASE WHEN OBJECT_ID(@name,N'U') IS NULL THEN 0 ELSE 1 END", connection);
        command.Parameters.Add("@name", SqlDbType.NVarChar, 256).Value = name;
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) == 1;
    }

    private static async Task<bool> HasApplicationTablesAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0 AND name<>N'__EFMigrationsHistory'", connection);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) != 0;
    }

    /// <summary>
    /// Base existente (pré-EF ou com histórico legado incompleto): aplica só os passos históricos em falta, cada um na
    /// sua transação e com as mesmas verificações de contrato do migrator anterior. Numa base completa não executa nada.
    /// </summary>
    private static async Task ApplyMissingLegacyStepsAsync(SqlConnection connection, IReadOnlyDictionary<string, DateTimeOffset> applied, CancellationToken cancellationToken)
    {
        foreach (var step in LegacySchemaSteps.All)
        {
            if (applied.ContainsKey(step.Id)) continue;
            await using var tx = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await using (var command = new SqlCommand(step.Script, connection, tx))
                    await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                if (step.Id == LegacySchemaSteps.EmailVerificationContractMigrationId)
                    await SqlServerSchemaContract.EnsureEmailVerificationContractAsync(connection, cancellationToken, tx).ConfigureAwait(false);
                if (step.Id == "20261102_account_email_tokens")
                    await SqlServerSchemaContract.EnsureEmailTokenContractAsync(connection, cancellationToken, tx).ConfigureAwait(false);
                if (step.Id == "20261102_transactional_email_outbox")
                    await SqlServerSchemaContract.EnsureEmailOutboxContractAsync(connection, cancellationToken, tx).ConfigureAwait(false);
                if (step.Id == "20261105_account_email_verification_proofs")
                    await SqlServerSchemaContract.EnsureEmailProofContractAsync(connection, cancellationToken, tx).ConfigureAwait(false);
                if (step.Id == "20261105_authentication_revocation_epoch")
                    await SqlServerSchemaContract.EnsureAuthRevocationContractAsync(connection, cancellationToken, tx).ConfigureAwait(false);
                // O contrato de upload exige também as colunas de ciclo de vida: valida-se depois do passo que as cria.
                if (step.Id == "20261102_document_content_lifecycle")
                    await SqlServerSchemaContract.EnsureQuotaUploadContractAsync(connection, cancellationToken, tx).ConfigureAwait(false);

                await using (var insert = new SqlCommand("INSERT INTO web_schema_migrations(migration_id, applied_utc) VALUES(@id, SYSDATETIMEOFFSET())", connection, tx))
                {
                    insert.Parameters.Add("@id", SqlDbType.NVarChar, 200).Value = step.Id;
                    await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                try { await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false); } catch { }
                throw;
            }
        }
    }

    private static async Task EnsureLegacyContractsAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        await SqlServerSchemaContract.EnsureQuotaUploadContractAsync(connection, cancellationToken).ConfigureAwait(false);
        await SqlServerSchemaContract.EnsureEmailVerificationContractAsync(connection, cancellationToken).ConfigureAwait(false);
        await SqlServerSchemaContract.EnsureEmailTokenContractAsync(connection, cancellationToken).ConfigureAwait(false);
        await SqlServerSchemaContract.EnsureEmailOutboxContractAsync(connection, cancellationToken).ConfigureAwait(false);
        await SqlServerSchemaContract.EnsureEmailProofContractAsync(connection, cancellationToken).ConfigureAwait(false);
        await SqlServerSchemaContract.EnsureAuthRevocationContractAsync(connection, cancellationToken).ConfigureAwait(false);
        await SqlServerSchemaContract.EnsureImmutabilityTriggersAsync(connection, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reconhecimento explícito de uma base existente: cria o histórico EF (script do próprio EF) e regista o baseline,
    /// numa transação, sem executar o DDL do baseline. Só é chamado depois de o histórico legado estar completo e de os
    /// contratos passarem.
    /// </summary>
    private static async Task SeedBaselineHistoryAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        string createScript, insertScript;
        await using (var context = new WebSchemaMigrationsDbContext(WebSchemaMigrationsDbContext.CreateOptions(connection)))
        {
            var history = context.GetService<IHistoryRepository>();
            createScript = history.GetCreateIfNotExistsScript();
            insertScript = history.GetInsertScript(new HistoryRow(LegacySchemaBaseline.Id, ProductInfo.GetVersion()));
        }

        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using (var create = new SqlCommand(createScript, connection, tx))
                await create.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await using (var insert = new SqlCommand(insertScript, connection, tx))
                await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            try { await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false); } catch { }
            throw;
        }
    }

    /// <summary>IDs históricos registados em <c>web_schema_migrations</c> (conteúdo do baseline).</summary>
    public static IReadOnlyCollection<string> GetMigrationIds() => LegacySchemaSteps.All.Select(step => step.Id).ToArray();

    public static IReadOnlySet<string> GetCompatibleHistoricalMigrationIds() => LegacySchemaSteps.CompatiblePhase5MigrationIds;

    public static void ValidateMigrationHistory(IReadOnlyDictionary<string, DateTimeOffset> applied)
    {
        if (applied.Count == 0) return;
        if (!applied.TryGetValue(LegacySchemaSteps.BaseMigrationId, out var baseAppliedUtc)
            || applied.Any(migration => migration.Key != LegacySchemaSteps.BaseMigrationId && migration.Value < baseAppliedUtc))
            throw new InvalidOperationException("The SQL Server migration history is incompatible: a schema migration predates its account schema dependency.");
    }

    public static async Task ValidateCompatiblePhase5SchemaAsync(SqlConnection connection, IEnumerable<string> appliedMigrationIds, CancellationToken cancellationToken)
    {
        var applied = appliedMigrationIds.ToHashSet(StringComparer.Ordinal);
        await using var command = new SqlCommand(@"
SELECT CASE WHEN
    (CASE WHEN OBJECT_ID(N'dbo.account_email_tokens',N'U') IS NOT NULL THEN 1 ELSE 0 END) = @has_tokens
    AND (CASE WHEN OBJECT_ID(N'dbo.transactional_email_outbox',N'U') IS NOT NULL THEN 1 ELSE 0 END) = @has_outbox
    AND (CASE WHEN OBJECT_ID(N'dbo.account_email_proofs',N'U') IS NOT NULL THEN 1 ELSE 0 END) = @has_proofs
THEN 1 ELSE 0 END;", connection);
        command.Parameters.Add("@has_tokens", System.Data.SqlDbType.Bit).Value = applied.Contains("20261102_account_email_tokens");
        command.Parameters.Add("@has_outbox", System.Data.SqlDbType.Bit).Value = applied.Contains("20261102_transactional_email_outbox");
        command.Parameters.Add("@has_proofs", System.Data.SqlDbType.Bit).Value = applied.Contains("20261105_account_email_verification_proofs");
        if (Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) != 1)
            throw new InvalidOperationException("The SQL Server migration history is incompatible: Phase 5 email migration records do not match the persisted schema.");
    }

    public static async Task<bool> TryAcquireLockAsync(SqlConnection connection, bool exclusive, int timeoutMs, CancellationToken cancellationToken)
    {
        var mode = exclusive ? "Exclusive" : "Shared";
        var sql = "DECLARE @res int; EXEC @res = sp_getapplock @Resource=@r, @LockMode=@mode, @LockOwner='Session', @LockTimeout=@timeout; SELECT @res";
        await using var cmd = new SqlCommand(sql, connection);
        cmd.Parameters.AddWithValue("@r", "PocketVault_Schema_Migration");
        cmd.Parameters.AddWithValue("@mode", mode);
        cmd.Parameters.AddWithValue("@timeout", timeoutMs);
        var obj = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (obj is int res) return res >= 0;
        return false;
    }

    public static async Task<bool> ReleaseLockAsync(SqlConnection connection)
    {
        try
        {
            await using var cmd = new SqlCommand("DECLARE @res int; EXEC @res = sp_releaseapplock @Resource=@r, @LockOwner='Session'; SELECT @res", connection);
            cmd.Parameters.AddWithValue("@r", "PocketVault_Schema_Migration");
            return await cmd.ExecuteScalarAsync().ConfigureAwait(false) is int result && result >= 0;
        }
        catch { return false; }
    }
}
