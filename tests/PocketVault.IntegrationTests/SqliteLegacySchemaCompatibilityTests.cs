// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

// O DDL passou a ser gerado pelo EF (ADR-0068). O ficheiro em disco tem de continuar compatível com o
// código anterior: mesmas tabelas, colunas, chaves e CHECKs, sem AUTOINCREMENT nem sqlite_sequence.
public sealed class SqliteLegacySchemaCompatibilityTests
{
    [Fact]
    public async Task Ef_generated_schema_has_no_autoincrement_and_no_sqlite_sequence()
    {
        await using var connection = await CreateEfGeneratedSchemaAsync();

        var ddl = ReadTableSql(connection);
        Assert.DoesNotContain(ddl, pair => pair.Value.Contains("AUTOINCREMENT", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, ScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'sqlite_sequence';"));

        Execute(connection, "INSERT INTO vault_header VALUES (1, 1, 1, zeroblob(16), 1, 1, 1, 1, zeroblob(16), zeroblob(16), zeroblob(1));");
        Execute(connection, "INSERT INTO migrations VALUES (7, 'synthetic');");
        Assert.Equal(0, ScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'sqlite_sequence';"));
    }

    [Fact]
    public async Task Real_vault_file_has_no_sqlite_sequence_after_creating_every_lazy_table()
    {
        var root = Path.Combine(Path.GetTempPath(), $"PocketVault-sqlite-seq-{Guid.NewGuid():N}");
        try
        {
            var path = Path.Combine(root, "vault.db");
            var repository = new SqliteVaultRepository(path);
            await repository.CreateAsync(SyntheticHeader());
            await repository.ReadNotesAsync();
            await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
            await connection.OpenAsync();
            Assert.DoesNotContain(ReadTableSql(connection), pair => pair.Value.Contains("AUTOINCREMENT", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(0, ScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'sqlite_sequence';"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) TestDirectory.Delete(root);
        }
    }

    [Fact]
    public async Task Ef_generated_schema_is_structurally_identical_to_legacy_ddl()
    {
        await using var legacy = new SqliteConnection("Data Source=:memory:");
        await legacy.OpenAsync();
        Execute(legacy, LegacySqliteVaultDdl.All);
        await using var generated = await CreateEfGeneratedSchemaAsync();

        // Só os nomes das constraints (PK_*, AK_*, CK_*) diferem: o legado usava constraints anónimas.
        Assert.Equal(DescribeStructure(legacy), DescribeStructure(generated));
    }

    [Fact]
    public void Structure_comparison_detects_a_missing_check_and_an_extra_autoincrement()
    {
        using var legacy = new SqliteConnection("Data Source=:memory:");
        legacy.Open();
        Execute(legacy, LegacySqliteVaultDdl.All);
        using var weaker = new SqliteConnection("Data Source=:memory:");
        weaker.Open();
        Execute(weaker, LegacySqliteVaultDdl.All.Replace(" CHECK (revision > 0)", "", StringComparison.Ordinal));
        using var sequenced = new SqliteConnection("Data Source=:memory:");
        sequenced.Open();
        Execute(sequenced, LegacySqliteVaultDdl.All.Replace("singleton INTEGER PRIMARY KEY CHECK (singleton = 1), format_version",
            "singleton INTEGER PRIMARY KEY AUTOINCREMENT CHECK (singleton = 1), format_version", StringComparison.Ordinal));

        Assert.NotEqual(DescribeStructure(legacy), DescribeStructure(weaker));
        Assert.NotEqual(DescribeStructure(legacy), DescribeStructure(sequenced));
    }

    internal static async Task<SqliteConnection> CreateEfGeneratedSchemaAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var transaction = connection.BeginTransaction();
        await CreateAsync<SqliteVaultHeaderRow>(connection, transaction);
        await CreateAsync<SqliteVaultEntryRow>(connection, transaction);
        await CreateAsync<SqliteVaultNoteRow>(connection, transaction);
        await CreateAsync<SqliteVaultDocumentRow>(connection, transaction);
        await CreateAsync<SqliteVaultSecurityRow>(connection, transaction);
        await CreateAsync<SqliteVaultRecoveryKitRow>(connection, transaction);
        await CreateAsync<SqliteVaultMigrationRow>(connection, transaction);
        await CreateAsync<SqliteSyncCursorRow>(connection, transaction);
        await CreateAsync<SqliteSyncTombstoneRow>(connection, transaction);
        await CreateAsync<SqliteSyncOutboxRow>(connection, transaction);
        await transaction.CommitAsync();
        return connection;
    }

    private static async Task CreateAsync<TEntity>(SqliteConnection connection, SqliteTransaction transaction) where TEntity : class
    {
        var options = new DbContextOptionsBuilder<SqliteVaultSchemaDbContext<TEntity>>().UseSqlite(connection).Options;
        await using var context = new SqliteVaultSchemaDbContext<TEntity>(options);
        context.Database.UseTransaction(transaction);
        await SqliteVaultSchemaCreator.CreateTablesAsync(context, connection, transaction, CancellationToken.None);
    }

    internal static PocketVault.Core.Vaults.VaultHeader SyntheticHeader() => new(
        PocketVault.Core.Cryptography.CryptoEnvelope.CurrentVersion, 1, Guid.NewGuid(),
        PocketVault.Core.Vaults.KdfAlgorithm.Argon2id, new PocketVault.Core.Cryptography.KdfParameters(65536, 3, 1),
        new byte[16], Guid.NewGuid(), [1, 2, 3]);

    internal static SortedDictionary<string, string> ReadTableSql(SqliteConnection connection)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name, sql FROM sqlite_master WHERE type = 'table' AND sql IS NOT NULL;";
        using var reader = command.ExecuteReader();
        while (reader.Read()) result[reader.GetString(0)] = reader.GetString(1);
        return result;
    }

    internal static string DescribeStructure(SqliteConnection connection)
    {
        var text = new StringBuilder();
        foreach (var (table, sql) in ReadTableSql(connection))
        {
            text.Append("TABLE ").Append(table).Append('\n');
            foreach (var column in Rows(connection,
                         "SELECT name || '|' || type || '|' || \"notnull\" || '|' || IFNULL(dflt_value, '') || '|' || pk FROM pragma_table_info($t) ORDER BY cid;", table))
                text.Append("  COL ").Append(column).Append('\n');
            var indexes = new List<string>();
            foreach (var index in Rows(connection, "SELECT name FROM pragma_index_list($t);", table))
            {
                var detail = Rows(connection, "SELECT \"unique\" || '|' || origin || '|' || partial FROM pragma_index_list($t) WHERE name = $n;", table, index).Single();
                var columns = string.Join(",", Rows(connection, "SELECT name FROM pragma_index_info($n) ORDER BY seqno;", null, index));
                indexes.Add($"{detail}|{columns}");
            }
            foreach (var index in indexes.Order(StringComparer.Ordinal)) text.Append("  IDX ").Append(index).Append('\n');
            foreach (var fk in Rows(connection, "SELECT \"table\" FROM pragma_foreign_key_list($t);", table)) text.Append("  FK ").Append(fk).Append('\n');
            text.Append("  AUTOINCREMENT ").Append(sql.Contains("AUTOINCREMENT", StringComparison.OrdinalIgnoreCase)).Append('\n');
            text.Append("  WITHOUT_ROWID ").Append(sql.Contains("WITHOUT ROWID", StringComparison.OrdinalIgnoreCase)).Append('\n');
            foreach (var check in ExtractChecks(sql).Order(StringComparer.Ordinal)) text.Append("  CHECK ").Append(check).Append('\n');
        }
        text.Append("SQLITE_SEQUENCE ").Append(ScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'sqlite_sequence';"));
        return text.ToString();
    }

    private static IEnumerable<string> ExtractChecks(string sql)
    {
        foreach (Match match in Regex.Matches(sql, @"CHECK\s*\(", RegexOptions.IgnoreCase))
        {
            var depth = 1;
            var index = match.Index + match.Length;
            var start = index;
            while (depth > 0 && index < sql.Length)
            {
                if (sql[index] == '(') depth++;
                else if (sql[index] == ')') depth--;
                index++;
            }
            yield return Regex.Replace(sql[start..(index - 1)].Replace("\"", "", StringComparison.Ordinal), @"\s+", "").ToLowerInvariant();
        }
    }

    private static List<string> Rows(SqliteConnection connection, string sql, string? table, string? name = null)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (table is not null) command.Parameters.AddWithValue("$t", table);
        if (name is not null) command.Parameters.AddWithValue("$n", name);
        using var reader = command.ExecuteReader();
        var values = new List<string>();
        while (reader.Read()) values.Add(reader.GetString(0));
        return values;
    }

    internal static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    internal static long ScalarLong(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }
}
