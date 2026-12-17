// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

public sealed class SqliteSchemaCreationTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PocketVault-sqlite-schema-{Guid.NewGuid():N}");
    private string DatabasePath => Path.Combine(_root, "vault.db");
    private readonly VaultHeader _header = new(CryptoEnvelope.CurrentVersion, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id,
        new KdfParameters(65536, 3, 1), new byte[16], Guid.NewGuid(), [1, 2, 3]);

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        await new SqliteVaultRepository(DatabasePath).CreateAsync(_header);
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) TestDirectory.Delete(_root);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Ef_generated_schema_enforces_every_legacy_check_constraint()
    {
        await using var connection = await CreateEfGeneratedSchemaAsync();
        var invalidRows = new (string Sql, string Constraint)[]
        {
            ("INSERT INTO vault_header VALUES (2, 1, 1, zeroblob(16), 1, 1, 1, 1, zeroblob(16), zeroblob(16), zeroblob(1));", "CK_vault_header_singleton"),
            ("INSERT INTO vault_header VALUES (1, 1, 1, zeroblob(15), 1, 1, 1, 1, zeroblob(16), zeroblob(16), zeroblob(1));", "CK_vault_header_vault_id_length"),
            ("INSERT INTO vault_header VALUES (1, 1, 1, zeroblob(16), 1, 1, 1, 1, zeroblob(15), zeroblob(16), zeroblob(1));", "CK_vault_header_salt_length"),
            ("INSERT INTO vault_header VALUES (1, 1, 1, zeroblob(16), 1, 1, 1, 1, zeroblob(16), zeroblob(15), zeroblob(1));", "CK_vault_header_vault_key_id_length"),
            ("INSERT INTO entries (entry_id, rowid, revision, envelope) VALUES (zeroblob(15), 1, 1, zeroblob(1));", "CK_entries_id_length"),
            ("INSERT INTO entries (entry_id, rowid, revision, envelope) VALUES (zeroblob(16), 2, 0, zeroblob(1));", "CK_entries_revision_positive"),
            ("INSERT INTO notes VALUES (zeroblob(15), 1, zeroblob(1));", "CK_notes_id_length"),
            ("INSERT INTO notes VALUES (zeroblob(16), 0, zeroblob(1));", "CK_notes_revision_positive"),
            ("INSERT INTO documents VALUES (zeroblob(15), 1, zeroblob(1));", "CK_documents_id_length"),
            ("INSERT INTO documents VALUES (zeroblob(16), 0, zeroblob(1));", "CK_documents_revision_positive"),
            ("INSERT INTO vault_security VALUES (2, zeroblob(16), 1, zeroblob(1));", "CK_vault_security_singleton"),
            ("INSERT INTO vault_security VALUES (1, zeroblob(15), 1, zeroblob(1));", "CK_vault_security_vault_id_length"),
            ("INSERT INTO vault_security VALUES (1, zeroblob(16), 0, zeroblob(1));", "CK_vault_security_generation_positive"),
            ("INSERT INTO vault_recovery_kit VALUES (2, zeroblob(16), zeroblob(16), 1, zeroblob(191));", "CK_vault_recovery_kit_singleton"),
            ("INSERT INTO vault_recovery_kit VALUES (1, zeroblob(15), zeroblob(16), 1, zeroblob(191));", "CK_vault_recovery_kit_vault_id_length"),
            ("INSERT INTO vault_recovery_kit VALUES (1, zeroblob(16), zeroblob(15), 1, zeroblob(191));", "CK_vault_recovery_kit_recovery_id_length"),
            ("INSERT INTO vault_recovery_kit VALUES (1, zeroblob(16), zeroblob(16), 0, zeroblob(191));", "CK_vault_recovery_kit_generation_positive"),
            ("INSERT INTO vault_recovery_kit VALUES (1, zeroblob(16), zeroblob(16), 1, zeroblob(190));", "CK_vault_recovery_kit_descriptor_length"),
            ("INSERT INTO sync_outbox VALUES (zeroblob(15), 1, 1, zeroblob(16), NULL, 1, zeroblob(1), zeroblob(16), 'synthetic', 1);", "CK_sync_outbox_operation_id_length"),
            ("INSERT INTO sync_outbox VALUES (zeroblob(16), 4, 1, zeroblob(16), NULL, 1, zeroblob(1), zeroblob(16), 'synthetic', 1);", "CK_sync_outbox_record_type"),
            ("INSERT INTO sync_outbox VALUES (zeroblob(16), 1, 4, zeroblob(16), NULL, 1, zeroblob(1), zeroblob(16), 'synthetic', 1);", "CK_sync_outbox_envelope_by_operation"),
            ("INSERT INTO sync_outbox VALUES (zeroblob(16), 1, 1, zeroblob(15), NULL, 1, zeroblob(1), zeroblob(16), 'synthetic', 1);", "CK_sync_outbox_record_id_length"),
            ("INSERT INTO sync_outbox VALUES (zeroblob(16), 1, 2, zeroblob(16), 0, 1, zeroblob(1), zeroblob(16), 'synthetic', 1);", "CK_sync_outbox_expected_revision"),
            ("INSERT INTO sync_outbox VALUES (zeroblob(16), 1, 1, zeroblob(16), NULL, 0, zeroblob(1), zeroblob(16), 'synthetic', 1);", "CK_sync_outbox_revision_positive"),
            ("INSERT INTO sync_outbox VALUES (zeroblob(16), 1, 1, zeroblob(16), NULL, 1, zeroblob(1), zeroblob(15), 'synthetic', 1);", "CK_sync_outbox_idempotency_key_length"),
            ("INSERT INTO sync_outbox VALUES (zeroblob(16), 1, 1, zeroblob(16), NULL, 1, zeroblob(1), zeroblob(16), 'synthetic', 4);", "CK_sync_outbox_state"),
            ("INSERT INTO sync_outbox VALUES (zeroblob(16), 1, 3, zeroblob(16), 1, 1, zeroblob(1), zeroblob(16), 'synthetic', 1);", "CK_sync_outbox_envelope_by_operation"),
            ("INSERT INTO sync_outbox VALUES (zeroblob(16), 1, 2, zeroblob(16), NULL, 1, zeroblob(1), zeroblob(16), 'synthetic', 1);", "CK_sync_outbox_expected_revision_by_operation"),
            ("INSERT INTO sync_cursor VALUES (2, 0);", "CK_sync_cursor_singleton"),
            ("INSERT INTO sync_cursor VALUES (1, -1);", "CK_sync_cursor_store_version_nonnegative"),
            ("INSERT INTO sync_tombstones VALUES (4, zeroblob(16), 1);", "CK_sync_tombstones_record_type"),
            ("INSERT INTO sync_tombstones VALUES (1, zeroblob(15), 1);", "CK_sync_tombstones_record_id_length"),
            ("INSERT INTO sync_tombstones VALUES (1, zeroblob(16), 0);", "CK_sync_tombstones_revision_positive")
        };

        // Com operation_kind = 4 falham também as regras por operação, e o SQLite reporta a primeira (ordem
        // alfabética no DDL do EF); o CHECK do próprio operation_kind é confirmado pelo texto do DDL abaixo.
        foreach (var (sql, constraint) in invalidRows) AssertRejectedByConstraint(connection, sql, constraint);
        var ddl = string.Concat(ReadSchemaSql(connection));
        foreach (var name in invalidRows.Select(row => row.Constraint).Append("CK_sync_outbox_operation_kind").Distinct())
            Assert.Contains($"CONSTRAINT \"{name}\" CHECK", ddl, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ef_generated_unique_table_constraint_matches_legacy_index_shape_and_rejects_duplicates()
    {
        await using var connection = await CreateEfGeneratedSchemaAsync();
        var uniqueIndex = ScalarText(connection,
            "SELECT name || '|' || origin FROM pragma_index_list('sync_outbox') WHERE \"unique\" = 1 AND origin <> 'pk';");
        Assert.NotNull(uniqueIndex);
        var indexName = uniqueIndex!.Split('|')[0];
        Assert.Equal("u", uniqueIndex.Split('|')[1]);
        Assert.Equal("idempotency_key", ScalarText(connection,
            $"SELECT name FROM pragma_index_info('{indexName.Replace("'", "''")}');"));

        Execute(connection, "INSERT INTO sync_outbox VALUES (zeroblob(16), 1, 1, zeroblob(16), NULL, 1, zeroblob(1), zeroblob(16), 'synthetic', 1);");
        AssertRejected(connection,
            "INSERT INTO sync_outbox VALUES (X'00000000000000000000000000000001', 1, 1, zeroblob(16), NULL, 1, zeroblob(1), zeroblob(16), 'synthetic', 1);");
    }

    [Fact]
    public async Task Entity_schema_context_generates_one_legacy_table_without_physical_rowid_and_uses_caller_transaction()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteVaultSchemaDbContext<SqliteVaultEntryRow>>()
            .UseSqlite(connection).Options;

        await using (var context = new SqliteVaultSchemaDbContext<SqliteVaultEntryRow>(options))
        {
            var script = context.Database.GenerateCreateScript();
            Assert.Contains("CREATE TABLE \"entries\"", script, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("CREATE TABLE \"vault_header\"", script, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("rowid", script, StringComparison.OrdinalIgnoreCase);

            await using var transaction = connection.BeginTransaction();
            context.Database.UseTransaction(transaction);
            await SqliteVaultSchemaCreator.CreateTablesAsync(context, connection, transaction, CancellationToken.None);
            Assert.True(await TableExistsAsync(connection, transaction, "entries"));
            Assert.Equal(["entry_id", "revision", "envelope"], await ColumnNamesAsync(connection, transaction, "entries"));
            AssertRejected(connection, transaction, "INSERT INTO entries VALUES (zeroblob(15), 1, zeroblob(1));");
            AssertRejected(connection, transaction, "INSERT INTO entries VALUES (zeroblob(16), 0, zeroblob(1));");
            await transaction.RollbackAsync();
        }

        Assert.False(await TableExistsAsync(connection, null, "entries"));
    }

    [Fact]
    public async Task Cancelling_generated_schema_creation_leaves_no_table()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var transaction = connection.BeginTransaction();
        var options = new DbContextOptionsBuilder<SqliteVaultSchemaDbContext<SqliteVaultNoteRow>>()
            .UseSqlite(connection).Options;
        await using var context = new SqliteVaultSchemaDbContext<SqliteVaultNoteRow>(options);
        context.Database.UseTransaction(transaction);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SqliteVaultSchemaCreator.CreateTablesAsync(context, connection, transaction, cancellation.Token));

        Assert.False(await TableExistsAsync(connection, transaction, "notes"));
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task Each_entity_schema_context_creates_only_its_legacy_table_shape()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var transaction = connection.BeginTransaction();
        await CreateSchemaTableAsync<SqliteVaultHeaderRow>(connection, transaction);
        Assert.Equal(["vault_header"], await TableNamesAsync(connection, transaction));
        await CreateSchemaTableAsync<SqliteVaultEntryRow>(connection, transaction);
        await CreateSchemaTableAsync<SqliteVaultNoteRow>(connection, transaction);
        await CreateSchemaTableAsync<SqliteVaultDocumentRow>(connection, transaction);
        await CreateSchemaTableAsync<SqliteVaultSecurityRow>(connection, transaction);
        await CreateSchemaTableAsync<SqliteVaultRecoveryKitRow>(connection, transaction);
        await CreateSchemaTableAsync<SqliteVaultMigrationRow>(connection, transaction);
        await CreateSchemaTableAsync<SqliteSyncCursorRow>(connection, transaction);
        await CreateSchemaTableAsync<SqliteSyncTombstoneRow>(connection, transaction);
        await CreateSchemaTableAsync<SqliteSyncOutboxRow>(connection, transaction);

        Assert.Equal(["documents", "entries", "migrations", "notes", "sync_cursor", "sync_outbox",
            "sync_tombstones", "vault_header", "vault_recovery_kit", "vault_security"], await TableNamesAsync(connection, transaction));
        Assert.Equal(["singleton|INTEGER|0|1", "format_version|INTEGER|1|0", "schema_version|INTEGER|1|0",
            "vault_id|BLOB|1|0", "kdf_algorithm|INTEGER|1|0", "kdf_memory_kib|INTEGER|1|0", "kdf_iterations|INTEGER|1|0",
            "kdf_parallelism|INTEGER|1|0", "salt|BLOB|1|0", "vault_key_id|BLOB|1|0", "wrapped_vault_key|BLOB|1|0"],
            await ColumnShapesAsync(connection, transaction, "vault_header"));
        Assert.Equal(["entry_id|BLOB|1|1", "revision|INTEGER|1|0", "envelope|BLOB|1|0"], await ColumnShapesAsync(connection, transaction, "entries"));
        Assert.Equal(["note_id|BLOB|1|1", "revision|INTEGER|1|0", "envelope|BLOB|1|0"], await ColumnShapesAsync(connection, transaction, "notes"));
        Assert.Equal(["document_id|BLOB|1|1", "revision|INTEGER|1|0", "envelope|BLOB|1|0"], await ColumnShapesAsync(connection, transaction, "documents"));
        Assert.Equal(["singleton|INTEGER|0|1", "vault_id|BLOB|1|0", "generation|INTEGER|1|0", "metadata|BLOB|1|0"],
            await ColumnShapesAsync(connection, transaction, "vault_security"));
        Assert.Equal(["singleton|INTEGER|0|1", "vault_id|BLOB|1|0", "recovery_id|BLOB|1|0", "generation|INTEGER|1|0", "descriptor|BLOB|1|0"],
            await ColumnShapesAsync(connection, transaction, "vault_recovery_kit"));
        Assert.Equal(["schema_version|INTEGER|0|1", "applied_utc|TEXT|1|0"], await ColumnShapesAsync(connection, transaction, "migrations"));
        Assert.Equal(["singleton|INTEGER|0|1", "store_version|INTEGER|1|0"], await ColumnShapesAsync(connection, transaction, "sync_cursor"));
        Assert.Equal(["record_type|INTEGER|1|1", "record_id|BLOB|1|2", "revision|INTEGER|1|0"],
            await ColumnShapesAsync(connection, transaction, "sync_tombstones"));
        Assert.Equal(["operation_id|BLOB|1|1", "record_type|INTEGER|1|0", "operation_kind|INTEGER|1|0", "record_id|BLOB|1|0",
            "expected_revision|INTEGER|0|0", "revision|INTEGER|1|0", "envelope|BLOB|0|0", "idempotency_key|BLOB|1|0",
            "created_utc|TEXT|1|0", "state|INTEGER|1|0"], await ColumnShapesAsync(connection, transaction, "sync_outbox"));

        await transaction.RollbackAsync();
        Assert.Empty(await TableNamesAsync(connection, null));
    }

    [Fact]
    public async Task Vault_creation_keeps_entries_rowid_implicit_and_optional_tables_lazy()
    {
        Assert.Equal(["entries", "migrations", "vault_header", "vault_security"], await TableNamesAsync(DatabasePath));
        Assert.Equal(["entry_id", "revision", "envelope"], await ColumnNamesAsync(DatabasePath, "entries"));

        Assert.Empty(await new SqliteVaultRepository(DatabasePath).ReadNotesAsync());
        Assert.Empty(await new SqliteVaultRepository(DatabasePath).ReadDocumentsAsync());
        Assert.False(await new SqliteVaultRepository(DatabasePath).HasSyncSchemaAsync());

        Assert.Equal(["entries", "migrations", "notes", "vault_header", "vault_security"], await TableNamesAsync(DatabasePath));
    }

    [Fact]
    public async Task Concurrent_note_reads_create_the_lazy_table_once()
    {
        var repositories = Enumerable.Range(0, 8).Select(_ => new SqliteVaultRepository(DatabasePath)).ToArray();
        var reads = await Task.WhenAll(repositories.Select(repository => repository.ReadNotesAsync()));

        Assert.All(reads, Assert.Empty);
        Assert.Equal(1, await ScalarLongAsync(DatabasePath, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='notes';"));
    }

    [Fact]
    public async Task Creating_a_vault_over_a_partial_legacy_database_preserves_existing_entries_schema()
    {
        var path = Path.Combine(_root, "partial", "vault.db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE entries (entry_id BLOB PRIMARY KEY NOT NULL CHECK (length(entry_id) = 16), revision INTEGER NOT NULL CHECK (revision > 0), envelope BLOB NOT NULL);";
            await command.ExecuteNonQueryAsync();
        }
        var before = await ScalarTextAsync(path, "SELECT sql FROM sqlite_master WHERE type='table' AND name='entries';");

        await new SqliteVaultRepository(path).CreateAsync(_header);

        Assert.Equal(before, await ScalarTextAsync(path, "SELECT sql FROM sqlite_master WHERE type='table' AND name='entries';"));
        Assert.Equal(["entries", "migrations", "vault_header", "vault_security"], await TableNamesAsync(path));
    }

    private static async Task<SqliteConnection> CreateEfGeneratedSchemaAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var transaction = connection.BeginTransaction();
        await CreateSchemaTableAsync<SqliteVaultHeaderRow>(connection, transaction);
        await CreateSchemaTableAsync<SqliteVaultEntryRow>(connection, transaction);
        await CreateSchemaTableAsync<SqliteVaultNoteRow>(connection, transaction);
        await CreateSchemaTableAsync<SqliteVaultDocumentRow>(connection, transaction);
        await CreateSchemaTableAsync<SqliteVaultSecurityRow>(connection, transaction);
        await CreateSchemaTableAsync<SqliteVaultRecoveryKitRow>(connection, transaction);
        await CreateSchemaTableAsync<SqliteVaultMigrationRow>(connection, transaction);
        await CreateSchemaTableAsync<SqliteSyncCursorRow>(connection, transaction);
        await CreateSchemaTableAsync<SqliteSyncTombstoneRow>(connection, transaction);
        await CreateSchemaTableAsync<SqliteSyncOutboxRow>(connection, transaction);
        await transaction.CommitAsync();
        return connection;
    }

    private static List<string> ReadSchemaSql(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND sql IS NOT NULL;";
        using var reader = command.ExecuteReader();
        var result = new List<string>();
        while (reader.Read()) result.Add(reader.GetString(0));
        return result;
    }

    private static void AssertRejectedByConstraint(SqliteConnection connection, string sql, string constraint)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        var exception = Assert.Throws<SqliteException>(() => command.ExecuteNonQuery());
        Assert.True(exception.Message.Contains($"CHECK constraint failed: {constraint}", StringComparison.Ordinal), $"{constraint} <> {exception.Message} :: {sql}");
    }

    private static void AssertRejected(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        Assert.Throws<SqliteException>(() => command.ExecuteNonQuery());
    }

    private static string? ScalarText(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (string?)command.ExecuteScalar();
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void AssertRejected(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        Assert.Throws<SqliteException>(() => command.ExecuteNonQuery());
    }

    private static async Task<string[]> ColumnNamesAsync(SqliteConnection connection, SqliteTransaction? transaction, string table)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT name FROM pragma_table_info($table) ORDER BY cid;";
        command.Parameters.AddWithValue("$table", table);
        await using var reader = await command.ExecuteReaderAsync();
        var names = new List<string>();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        return [.. names];
    }

    private static async Task<bool> TableExistsAsync(SqliteConnection connection, SqliteTransaction? transaction, string table)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$table;";
        command.Parameters.AddWithValue("$table", table);
        return await command.ExecuteScalarAsync() is not null;
    }

    private static async Task CreateSchemaTableAsync<TEntity>(SqliteConnection connection, SqliteTransaction transaction)
        where TEntity : class
    {
        var options = new DbContextOptionsBuilder<SqliteVaultSchemaDbContext<TEntity>>().UseSqlite(connection).Options;
        await using var context = new SqliteVaultSchemaDbContext<TEntity>(options);
        context.Database.UseTransaction(transaction);
        await SqliteVaultSchemaCreator.CreateTablesAsync(context, connection, transaction, CancellationToken.None);
    }

    private static async Task<string[]> TableNamesAsync(SqliteConnection connection, SqliteTransaction? transaction)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name;";
        await using var reader = await command.ExecuteReaderAsync();
        var names = new List<string>();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        return [.. names];
    }

    private static async Task<string[]> ColumnShapesAsync(SqliteConnection connection, SqliteTransaction? transaction, string table)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT name || '|' || type || '|' || \"notnull\" || '|' || pk FROM pragma_table_info($table) ORDER BY cid;";
        command.Parameters.AddWithValue("$table", table);
        await using var reader = await command.ExecuteReaderAsync();
        var shapes = new List<string>();
        while (await reader.ReadAsync()) shapes.Add(reader.GetString(0));
        return [.. shapes];
    }

    private static async Task<string[]> TableNamesAsync(string path)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name;";
        await using var reader = await command.ExecuteReaderAsync();
        var names = new List<string>();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        return [.. names];
    }

    private static async Task<string[]> ColumnNamesAsync(string path, string table)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info($table) ORDER BY cid;";
        command.Parameters.AddWithValue("$table", table);
        await using var reader = await command.ExecuteReaderAsync();
        var names = new List<string>();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        return [.. names];
    }

    private static async Task<long> ScalarLongAsync(string path, string sql)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task<string?> ScalarTextAsync(string path, string sql)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (string?)await command.ExecuteScalarAsync();
    }
}
