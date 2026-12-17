// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace PocketVault.Web.IntegrationTests.Rehearsal;

/// <summary>
/// Descrição textual ordenada do esquema (colunas, valores por omissão, CHECKs, chaves, índices, triggers) lida do catálogo,
/// para provar que migrar uma base existente dá o mesmo esquema que migrar uma base nova. Só leituras; cada consulta devolve
/// colunas separadas e a linha é composta no cliente (os nomes do catálogo e as definições têm colações diferentes).
/// </summary>
public static class SchemaFingerprint
{
    private static readonly System.Text.RegularExpressions.Regex AutoName =
        new(@"(?<=__[A-Za-z0-9_]*)[0-9A-F]{8}(?:[0-9A-F]{8})?(?=\s|$)", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static readonly (string Kind, string Sql)[] Queries =
    [
        ("COL", """
            SELECT t.name, c.name, ty.name, c.max_length, c.precision, c.scale, c.is_nullable, c.collation_name, c.is_identity, cc.definition
            FROM sys.tables t JOIN sys.columns c ON c.object_id=t.object_id JOIN sys.types ty ON ty.user_type_id=c.user_type_id
            LEFT JOIN sys.computed_columns cc ON cc.object_id=c.object_id AND cc.column_id=c.column_id WHERE t.is_ms_shipped=0
            """),
        ("DF", """
            SELECT OBJECT_NAME(d.parent_object_id), c.name, d.name, d.definition
            FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id
            """),
        ("CK", "SELECT OBJECT_NAME(k.parent_object_id), k.name, k.definition, k.is_disabled, 1-k.is_not_trusted FROM sys.check_constraints k WHERE k.is_ms_shipped=0"),
        ("FK", """
            SELECT OBJECT_NAME(f.parent_object_id), f.name, OBJECT_NAME(f.referenced_object_id), f.delete_referential_action_desc, f.update_referential_action_desc, f.is_disabled, 1-f.is_not_trusted
            FROM sys.foreign_keys f
            """),
        ("IX", """
            SELECT OBJECT_NAME(i.object_id), i.name, i.type_desc, i.is_unique, i.is_primary_key, i.filter_definition,
                   (SELECT STRING_AGG(c.name + CASE WHEN ic.is_descending_key=1 THEN ' DESC' ELSE '' END + CASE WHEN ic.is_included_column=1 THEN ' INC' ELSE '' END, ',')
                           WITHIN GROUP (ORDER BY ic.is_included_column, ic.key_ordinal, ic.index_column_id)
                    FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
                    WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id)
            FROM sys.indexes i JOIN sys.tables t ON t.object_id=i.object_id WHERE t.is_ms_shipped=0 AND i.name IS NOT NULL
            """),
        ("TR", "SELECT OBJECT_NAME(tr.parent_id), tr.name, tr.is_disabled, OBJECT_DEFINITION(tr.object_id) FROM sys.triggers tr WHERE tr.parent_class=1")
    ];

    public static async Task<IReadOnlyList<string>> ReadAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var lines = new List<string>();
        foreach (var (kind, sql) in Queries)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var fields = new string[reader.FieldCount];
                for (var i = 0; i < fields.Length; i++)
                    fields[i] = reader.IsDBNull(i) ? "-" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture) ?? "-";
                // Nomes gerados pelo SQL Server (PK__tabela__<hex>, DF__...__<hex>, CK__...) variam por base: normalizados.
                lines.Add(AutoName.Replace(kind + " " + string.Join(" | ", fields), "#"));
            }
        }
        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    /// <summary>Diferenças (linhas só de um lado) entre dois esquemas, limitadas para não inundar uma mensagem de falha.</summary>
    public static IReadOnlyList<string> Differences(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        var only = new List<string>();
        only.AddRange(expected.Except(actual, StringComparer.Ordinal).Select(l => "falta: " + l));
        only.AddRange(actual.Except(expected, StringComparer.Ordinal).Select(l => "a mais: " + l));
        return only;
    }
}
