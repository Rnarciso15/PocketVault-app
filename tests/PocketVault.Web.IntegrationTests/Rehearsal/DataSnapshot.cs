// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace PocketVault.Web.IntegrationTests.Rehearsal;

/// <summary>Contagem e SHA-256 do conteúdo de uma tabela, calculados sobre uma lista fixa de colunas.</summary>
public sealed record TableSnapshot(long Rows, string Sha256, string[] Columns);

/// <summary>
/// Impressão digital do conteúdo das tabelas antes/depois de uma migração: por tabela, o SHA-256 dos SHA-256 de cada linha
/// ordenados (independente da ordem física). Ao verificar depois da migração usa-se a lista de colunas guardada no baseline,
/// pelo que colunas novas não alteram a prova; só valores existentes alterados, apagados ou acrescentados a linhas antigas o
/// fazem. Os valores nunca saem do processo: só contagens e hashes.
/// </summary>
public static class DataSnapshot
{
    public static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static async Task<SortedDictionary<string, TableSnapshot>> CaptureAsync(string connectionString,
        IReadOnlyDictionary<string, TableSnapshot>? fixedColumns = null, CancellationToken cancellationToken = default)
    {
        var result = new SortedDictionary<string, TableSnapshot>(StringComparer.Ordinal);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        var columnsByTable = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        await using (var meta = connection.CreateCommand())
        {
            meta.CommandText = "SELECT t.name, c.name FROM sys.tables t JOIN sys.columns c ON c.object_id=t.object_id WHERE t.is_ms_shipped=0 AND c.is_computed=0 ORDER BY t.name, c.column_id;";
            await using var reader = await meta.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var table = reader.GetString(0);
                if (!columnsByTable.TryGetValue(table, out var list)) columnsByTable[table] = list = [];
                list.Add(reader.GetString(1));
            }
        }

        foreach (var (table, actualColumns) in columnsByTable)
        {
            string[] columns;
            if (fixedColumns is null) columns = [.. actualColumns];
            else if (fixedColumns.TryGetValue(table, out var fixedTable)) columns = fixedTable.Columns;
            else continue; // tabela criada pelas migrations: não existia no baseline
            var select = string.Join(",", columns.Select(c => "[" + c.Replace("]", "]]", StringComparison.Ordinal) + "]"));
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT {select} FROM dbo.[{table}];";
            command.CommandTimeout = 120;
            var rowHashes = new List<byte[]>();
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    using var row = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    for (var i = 0; i < reader.FieldCount; i++) AppendValue(row, reader.GetValue(i));
                    rowHashes.Add(row.GetHashAndReset());
                }
            }
            rowHashes.Sort(static (a, b) => a.AsSpan().SequenceCompareTo(b));
            using var all = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var hash in rowHashes) all.AppendData(hash);
            result[table] = new TableSnapshot(rowHashes.Count, Convert.ToHexString(all.GetHashAndReset()), columns);
        }
        return result;
    }

    private static void AppendValue(IncrementalHash hash, object value)
    {
        byte[] bytes = value switch
        {
            DBNull => [0xFF],
            byte[] binary => [0x01, .. binary],
            DateTimeOffset moment => Encoding.UTF8.GetBytes(moment.ToString("O", CultureInfo.InvariantCulture)),
            IFormattable formattable => Encoding.UTF8.GetBytes(formattable.ToString(null, CultureInfo.InvariantCulture)),
            _ => Encoding.UTF8.GetBytes(value.ToString() ?? string.Empty)
        };
        hash.AppendData(BitConverter.GetBytes(bytes.Length));
        hash.AppendData(bytes);
    }

    /// <summary>Tabelas do baseline cujo conteúdo (linhas e hash) difere do capturado antes, ou desapareceram.</summary>
    public static IReadOnlyList<string> Differences(IReadOnlyDictionary<string, TableSnapshot> before, IReadOnlyDictionary<string, TableSnapshot> after)
    {
        var differences = new List<string>();
        foreach (var (table, snapshot) in before)
        {
            if (!after.TryGetValue(table, out var other)) differences.Add($"{table}: ausente");
            else if (other.Rows != snapshot.Rows || other.Sha256 != snapshot.Sha256)
                differences.Add($"{table}: {snapshot.Rows}->{other.Rows} linhas, hash {(other.Sha256 == snapshot.Sha256 ? "igual" : "diferente")}");
        }
        return differences;
    }

    public static string ToJson(IReadOnlyDictionary<string, TableSnapshot> snapshot) => JsonSerializer.Serialize(snapshot, JsonOptions);

    public static Dictionary<string, TableSnapshot> FromJson(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, TableSnapshot>>(json, JsonOptions) ?? throw new InvalidOperationException("Snapshot inválido.");
}
