// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using PocketVault.Web.Application.Kpi;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.Infrastructure.Kpi;

/// <summary>
/// Indicadores agregados lidos das tabelas autoritativas do servidor (ADR-0096). Só <c>SELECT</c> sobre tabelas que o papel de
/// runtime já lê (<see cref="SqlServerRuntimeGrantMatrix"/>); nenhuma coluna de conteúdo (envelope, email, password, nome) é
/// lida: apenas estados, datas e contagens. Sem escrita, sem tabela nova.
/// </summary>
public sealed class SqlServerKpiStore(SqlServerConnectionProvider provider) : IKpiStore
{
    private readonly string _connectionString = provider?.ConnectionString ?? throw new ArgumentNullException(nameof(provider));

    // Um comando por indicador, numa só ligação. Instantes e períodos viajam como parâmetros; nunca se concatena texto.
    private const string AccountsSql = """
        SELECT
          COALESCE(SUM(CASE WHEN status = 1 AND deleted_utc IS NULL THEN 1 ELSE 0 END), 0),
          COALESCE(SUM(CASE WHEN status = 1 AND deleted_utc IS NULL AND email_verified = 1 THEN 1 ELSE 0 END), 0),
          COALESCE(SUM(CASE WHEN status = 1 AND deleted_utc IS NULL AND email_verified = 0 THEN 1 ELSE 0 END), 0),
          COALESCE(SUM(CASE WHEN status = 1 AND deleted_utc IS NULL AND created_utc >= @since THEN 1 ELSE 0 END), 0)
        FROM dbo.accounts;
        """;
    private const string LimitsSql = "SELECT max_active_accounts, max_storage_bytes FROM dbo.beta_access_settings WHERE singleton = 1;";
    private const string UsageSql = "SELECT used_bytes FROM dbo.cloud_storage_usage WHERE singleton = 1;";
    private const string ActivationsSql = """
        SELECT COUNT_BIG(*), COUNT_BIG(DISTINCT account_id),
               COALESCE(SUM(CASE WHEN created_utc >= @since THEN 1 ELSE 0 END), 0)
        FROM dbo.desktop_account_devices
        WHERE revoked_utc IS NULL AND expires_utc > @now;
        """;
    private const string SyncClientsSql = "SELECT COUNT_BIG(*) FROM dbo.desktop_clients WHERE revoked_utc IS NULL AND expires_utc > @now;";
    private const string SyncSql = """
        SELECT
          COUNT_BIG(DISTINCT CASE WHEN is_deleted = 0 THEN vault_id END),
          COUNT_BIG(DISTINCT CASE WHEN updated_utc >= @since THEN vault_id END),
          COALESCE(SUM(CASE WHEN updated_utc >= @since THEN 1 ELSE 0 END), 0)
        FROM dbo.encrypted_vault_records;
        """;

    public async Task<PlatformKpis> ReadAsync(int days, DateTimeOffset now, CancellationToken ct)
    {
        if (days is not (7 or 30 or 90)) throw new ArgumentOutOfRangeException(nameof(days));
        var since = new DateTimeOffset(now.UtcDateTime.Date.AddDays(1 - days), TimeSpan.Zero);
        try
        {
            if (string.IsNullOrWhiteSpace(_connectionString)) throw new KpiUnavailableException();
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(ct).ConfigureAwait(false);

            var accounts = await Row(connection, AccountsSql, since, now, ct).ConfigureAwait(false);
            var limits = await Row(connection, LimitsSql, since, now, ct).ConfigureAwait(false);
            var usage = await Row(connection, UsageSql, since, now, ct).ConfigureAwait(false);
            var activations = await Row(connection, ActivationsSql, since, now, ct).ConfigureAwait(false);
            var clients = await Row(connection, SyncClientsSql, since, now, ct).ConfigureAwait(false);
            var sync = await Row(connection, SyncSql, since, now, ct).ConfigureAwait(false);

            var used = usage is { Length: 1 } ? usage[0] : 0L;
            long? ceilingBytes = limits is { Length: 2 } ? limits[1] : null;
            return new PlatformKpis(
                new AccountKpis(ToInt(accounts[0]), ToInt(accounts[1]), ToInt(accounts[2]), ToInt(accounts[3]),
                    limits is { Length: 2 } ? ToInt(limits[0]) : null),
                new DesktopKpis(ToInt(activations[0]), ToInt(activations[1]), ToInt(activations[2]), ToInt(clients[0])),
                new SyncKpis(ToInt(sync[0]), ToInt(sync[1]), ToInt(sync[2])),
                new StorageKpis(used, ceilingBytes, ceilingBytes is > 0 ? Math.Round(used * 100.0 / ceilingBytes.Value, 2) : null));
        }
        catch (Exception error) when (error is SqlException or InvalidOperationException or TimeoutException
            || SqlServerStoreFailures.IsDatabaseFailure(error)) { throw new KpiUnavailableException(); }
    }

    private static async Task<long[]> Row(SqlConnection connection, string sql, DateTimeOffset since, DateTimeOffset now, CancellationToken ct)
    {
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 15 };
        command.Parameters.Add(new SqlParameter("@since", System.Data.SqlDbType.DateTimeOffset) { Value = since });
        command.Parameters.Add(new SqlParameter("@now", System.Data.SqlDbType.DateTimeOffset) { Value = now });
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return [];
        var values = new long[reader.FieldCount];
        for (var i = 0; i < values.Length; i++) values[i] = reader.IsDBNull(i) ? 0 : Convert.ToInt64(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture);
        return values;
    }

    private static int ToInt(long value) => (int)Math.Min(value, int.MaxValue);
}
