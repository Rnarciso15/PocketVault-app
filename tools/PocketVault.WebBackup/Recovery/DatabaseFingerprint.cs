// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;

namespace PocketVault.WebBackup.Recovery;

/// <summary>
/// Impressão digital da linhagem de uma base: SHA-256 do histórico de migrations (legado, com datas, e EF). Mesma regra que
/// <c>MigrationDatabaseFingerprint</c> em Web.Infrastructure (o gate de migração compara-a com a base alvo); ambos têm o mesmo vetor de teste.
/// </summary>
public static class DatabaseFingerprint
{
    public static string Compute(IEnumerable<string> canonicalLines)
    {
        var ordered = canonicalLines.OrderBy(line => line, StringComparer.Ordinal).ToArray();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', ordered))));
    }

    public static string LegacyLine(string migrationId, DateTimeOffset appliedUtc) =>
        "legacy|" + migrationId + "|" + appliedUtc.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture);

    public static string EfLine(string migrationId) => "ef|" + migrationId;

    public static async Task<string> ReadAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        var lines = new List<string>();
        await using (var legacy = new SqlCommand("IF OBJECT_ID(N'dbo.web_schema_migrations') IS NOT NULL SELECT migration_id,applied_utc FROM dbo.web_schema_migrations;", connection))
        await using (var reader = await legacy.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                lines.Add(LegacyLine(reader.GetString(0), reader.GetDateTimeOffset(1)));
        await using (var ef = new SqlCommand("IF OBJECT_ID(N'dbo.__EFMigrationsHistory') IS NOT NULL SELECT MigrationId FROM dbo.__EFMigrationsHistory;", connection))
        await using (var reader = await ef.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                lines.Add(EfLine(reader.GetString(0)));
        return Compute(lines);
    }
}
