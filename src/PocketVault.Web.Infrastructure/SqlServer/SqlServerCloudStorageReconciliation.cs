// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Diagnostics.Metrics;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using PocketVault.Web.Application.Beta;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>Sinais operacionais do contador global (sem identificadores de contas nem de cofres).</summary>
internal static class CloudStorageTelemetry
{
    internal const string MeterName = "PocketVault.Web.CloudStorage";
    private static readonly Meter Meter = new(MeterName);

    /// <summary>Uma libertação maior do que o contador foi limitada a zero (ADR-0066): o contador estava abaixo da soma real.</summary>
    internal static readonly Counter<long> CounterSaturated = Meter.CreateCounter<long>("pocketvault.cloud_storage.counter_saturated");

    private const long LogIntervalMilliseconds = 60_000;
    private static ILogger? _logger;
    private static long _lastLoggedAt = long.MinValue;

    internal static void UseLogger(ILogger? logger) => Volatile.Write(ref _logger, logger);

    /// <summary>Mede sempre; só regista (aviso fixo, sem identificadores) no máximo uma vez por minuto.</summary>
    internal static void RecordSaturation()
    {
        CounterSaturated.Add(1);
        var logger = Volatile.Read(ref _logger);
        if (logger is null) return;
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref _lastLoggedAt);
        if (last != long.MinValue && now - last < LogIntervalMilliseconds) return;
        if (Interlocked.CompareExchange(ref _lastLoggedAt, now, last) != last) return;
        logger.LogWarning(new EventId(4551, "CloudStorageCounterSaturated"),
            "Uma libertação de armazenamento excedeu o contador global e foi limitada a zero; executar --recount-storage com o Server parado.");
    }

    internal static void ResetLogIntervalForTests() => Interlocked.Exchange(ref _lastLoggedAt, long.MinValue);
}

/// <summary>Liga os sinais do contador global ao registo da aplicação (chamado uma vez na composição).</summary>
public static class CloudStorageDiagnostics
{
    public static void UseLogger(ILogger? logger) => CloudStorageTelemetry.UseLogger(logger);
}

/// <summary>Soma real e comparação com o contador global; só leituras, sem locks de escrita.</summary>
public sealed class SqlServerCloudStorageReconciler(SqlServerConnectionProvider provider, TimeSpan? lockTimeout = null) : ICloudStorageReconciliation
{
    private readonly int _lockTimeoutMs = (int)Math.Clamp((lockTimeout ?? TimeSpan.FromSeconds(5)).TotalMilliseconds, 1, 60_000);

    internal const string ActualBytesSql = """
        COALESCE((SELECT SUM(CONVERT(bigint,DATALENGTH(envelope))) FROM dbo.encrypted_vault_records WHERE is_deleted=0 AND envelope IS NOT NULL),0)
        + COALESCE((SELECT SUM(CONVERT(bigint,ciphertext_bytes)) FROM dbo.document_contents WHERE state=2 AND ciphertext_bytes IS NOT NULL),0)
        + COALESCE((SELECT SUM(CONVERT(bigint,reserved_bytes)) FROM dbo.cloud_quota_reservations),0)
        + COALESCE((SELECT SUM(CONVERT(bigint,DATALENGTH(payload))+DATALENGTH(enc)+DATALENGTH(wrapped_item_key)+DATALENGTH(nonce)+DATALENGTH(signature)+256) FROM dbo.account_shares),0)
        """;

    private const int Attempts = 3;
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// Só declara divergência (ou concordância) quando duas leituras consecutivas coincidem: escritas a meio da leitura dão
    /// <see cref="CloudStorageReconciliationStatus.Unstable"/> em vez de um falso alarme.
    /// </summary>
    public async Task<CloudStorageReconciliation> CheckAsync(CancellationToken cancellationToken)
    {
        (long? Counter, long Actual)? previous = null;
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var current = await ReadAsync(cancellationToken).ConfigureAwait(false);
            if (previous == current)
                return new(current.Counter == current.Actual ? CloudStorageReconciliationStatus.InSync : CloudStorageReconciliationStatus.Drift,
                    current.Counter, current.Actual);
            previous = current;
            if (attempt < Attempts - 1) await Task.Delay(Settle, cancellationToken).ConfigureAwait(false);
        }
        return new(CloudStorageReconciliationStatus.Unstable, previous!.Value.Counter, previous.Value.Actual);
    }

    private async Task<(long? Counter, long Actual)> ReadAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(provider.ConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        // Diagnóstico secundário: nunca espera muito por locks de escritores nem escolhe a sua sessão como vencedora de um deadlock.
        await using var command = new SqlCommand($"SET LOCK_TIMEOUT {_lockTimeoutMs}; SET DEADLOCK_PRIORITY LOW; SELECT used_bytes,{ActualBytesSql} FROM dbo.cloud_storage_usage WHERE singleton=1;", connection)
        { CommandTimeout = 60 };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException("The SQL Server cloud storage usage singleton is missing.");
        return (reader.IsDBNull(0) ? null : reader.GetInt64(0), reader.GetInt64(1));
    }
}

/// <summary>
/// Comando operacional <c>--recount-storage</c>: recalcula o contador global com o lock exclusivo de schema (nenhum Server
/// novo a servir) e regista a correção na auditoria append-only. Só com a ligação de migração.
/// </summary>
public static class SqlServerCloudStorageRecountCommand
{
    public const string Argument = "--recount-storage";

    public sealed record Result(long? CounterBefore, long CounterAfter, string BackupProof);

    /// <exception cref="ProductionMigrationBackupGateException">A prova de backup é exigida (como na migração) e foi rejeitada; nada foi escrito.</exception>
    /// <exception cref="InvalidOperationException">Server em execução, migração em curso ou falha sanitizada; nada foi alterado.</exception>
    public static async Task<Result> RunAsync(string migrationConnectionString, string operatorName, TimeProvider time,
        string? environmentName, string? backupProofPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(migrationConnectionString);
        await using var connection = new SqlConnection(migrationConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            // O Server mantém o lock partilhado enquanto serve: com o exclusivo garantimos que não há escritores desta versão.
            if (!await SqlServerAuthSchemaMigrator.TryAcquireLockAsync(connection, exclusive: true, timeoutMs: 0, cancellationToken).ConfigureAwait(false))
                throw new InvalidOperationException("A Server instance or a schema migration is running; stop the Server before recounting.");
            try
            {
                // Mesmo gate da migração, sob o lock e antes de qualquer escrita.
                var proof = await SqlServerSchemaMigrationCommand.EnforceBackupGateAsync(connection, migrationConnectionString, environmentName,
                    backupProofPath, time, cancellationToken).ConfigureAwait(false);
                await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
                await using (var lockTimeout = new SqlCommand("SET LOCK_TIMEOUT 30000;", connection, transaction))
                    await lockTimeout.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

                // Lock exclusivo da linha do contador: escritores de versões anteriores esperam até ao commit.
                long? before;
                await using (var read = new SqlCommand("UPDATE dbo.cloud_storage_usage SET used_bytes=used_bytes WHERE singleton=1; SELECT used_bytes FROM dbo.cloud_storage_usage WHERE singleton=1;", connection, transaction))
                {
                    var value = await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    before = value is long counter ? counter : null;
                }

                long actual;
                await using (var sum = new SqlCommand($"SELECT {SqlServerCloudStorageReconciler.ActualBytesSql};", connection, transaction))
                    actual = (long)(await sum.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;

                await using (var update = new SqlCommand("UPDATE dbo.cloud_storage_usage SET used_bytes=@actual WHERE singleton=1;", connection, transaction))
                {
                    update.Parameters.AddWithValue("@actual", actual);
                    if (await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
                        throw new InvalidOperationException("The SQL Server cloud storage usage singleton is missing.");
                }

                // Sem acção própria no CK da auditoria: 'limits-updated' com o detalhe explícito (ver ADR-0066).
                var name = OperatorLabel(operatorName);
                await using (var audit = new SqlCommand("INSERT INTO dbo.beta_access_audit(audit_id,at_utc,administrator_id,action,invite_id,detail,correlation_id) VALUES(NEWID(),@at,NULL,N'limits-updated',NULL,@detail,NEWID());", connection, transaction))
                {
                    audit.Parameters.AddWithValue("@at", time.GetUtcNow());
                    audit.Parameters.AddWithValue("@detail", $"storage-recount before={(before?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "null")};after={actual};operator={name}");
                    await audit.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return new(before, actual, proof);
            }
            finally
            {
                if (!await SqlServerAuthSchemaMigrator.ReleaseLockAsync(connection).ConfigureAwait(false))
                    SqlConnection.ClearPool(connection);
            }
        }
        catch (SqlException failure)
        {
            throw new InvalidOperationException($"The SQL Server storage recount failed (SQL error {failure.Number}).");
        }
        catch (Exception failure) when (failure is not (OperationCanceledException or InvalidOperationException))
        {
            // Sem a mensagem original: pode conter caminhos, servidores ou nomes.
            throw new InvalidOperationException("The SQL Server storage recount failed.");
        }
    }

    /// <summary>
    /// Identificação do operador na auditoria: só carateres seguros e, se algo foi removido ou truncado, um sufixo com parte do
    /// SHA-256 do nome original, para que dois operadores diferentes nunca fiquem com o mesmo registo.
    /// </summary>
    internal static string OperatorLabel(string? operatorName)
    {
        var raw = operatorName?.Trim() ?? string.Empty;
        if (raw.Length == 0) return "unknown";
        var safe = new string(raw.Where(c => char.IsAsciiLetterOrDigit(c) || c is '\\' or '.' or '-' or '_').Take(60).ToArray());
        if (safe.Length == raw.Length) return safe;
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw)))[..12].ToLowerInvariant();
        return (safe.Length == 0 ? "unknown" : safe) + "~" + digest;
    }
}
