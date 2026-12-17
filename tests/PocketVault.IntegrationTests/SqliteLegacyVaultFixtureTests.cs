// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

// legacy-vault-4cd6d365.pvfixture foi criado com o SqliteVaultRepository anterior ao EF (commit 4cd6d365),
// só com dados sintéticos: cabeçalho de esquema 2, 2 entradas, 1 nota, 1 documento e as tabelas de sync.
public sealed class SqliteLegacyVaultFixtureTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PocketVault-legacy-fixture-{Guid.NewGuid():N}");
    private string DatabasePath => Path.Combine(_root, "vault.db");

    public SqliteLegacyVaultFixtureTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) TestDirectory.Delete(_root);
    }

    private static Guid G(byte value) => new(Enumerable.Repeat(value, 16).ToArray());
    private static byte[] Envelope(byte value) => Enumerable.Repeat(value, 40).ToArray();

    private void CopyFixture() => File.Copy(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "legacy-vault-4cd6d365.pvfixture"), DatabasePath);

    [Fact]
    public async Task Vault_created_by_the_pre_ef_code_opens_reads_and_writes_without_touching_its_ddl()
    {
        CopyFixture();
        var before = Snapshot(DatabasePath);
        Assert.DoesNotContain("AUTOINCREMENT", string.Concat(before.Values), StringComparison.OrdinalIgnoreCase);
        var repository = new SqliteVaultRepository(DatabasePath);

        var header = await repository.ReadHeaderAsync();
        Assert.Equal(2u, header.SchemaVersion);
        Assert.Equal(G(0xA1), header.VaultId);
        var entries = await repository.ReadEntriesAsync();
        Assert.Equal([G(0x11), G(0x12)], entries.Select(entry => entry.EntryId));
        Assert.Equal(2, entries[1].Revision);
        Assert.Equal(Envelope(0x23), entries[1].Envelope);
        Assert.Equal(G(0x31), Assert.Single(await repository.ReadNotesAsync()).NoteId);
        Assert.Equal(G(0x51), Assert.Single(await repository.ReadDocumentsAsync()).DocumentId);
        Assert.True(await repository.HasSyncSchemaAsync());
        Assert.Equal(G(0x71), Assert.Single(await repository.ReadSyncOutboxAsync()).OperationId);
        Assert.Equal(7, (await repository.ReadSyncCursorAsync()).StoreVersion);
        Assert.Equal(G(0x32), Assert.Single(await repository.ReadSyncTombstonesAsync()).RecordId);

        await repository.CreateEntryAsync(new EncryptedEntry(G(0x13), 1, Envelope(0x24)));
        Assert.True(await repository.UpdateEntryAsync(new EncryptedEntry(G(0x13), 2, Envelope(0x25)), 1));
        Assert.False(await repository.UpdateEntryAsync(new EncryptedEntry(G(0x13), 3, Envelope(0x26)), 1));
        await repository.CreateNoteAsync(new EncryptedNote(G(0x33), 1, Envelope(0x42)));
        await repository.CreateDocumentAsync(new EncryptedDocument(G(0x52), 1, Envelope(0x62)));
        await repository.EnqueueSyncIntentAsync(new SyncOutboxItem(G(0x73), VaultRecordType.Note, SyncOperationKind.Create,
            G(0x33), null, 1, Envelope(0x42), G(0x74), new DateTimeOffset(2026, 11, 2, 0, 0, 0, TimeSpan.Zero)));
        await repository.SaveSyncCursorAsync(new SyncCursor(8));
        await repository.SaveSyncTombstoneAsync(new SyncTombstone(VaultRecordType.Entry, G(0x14), 4));
        Assert.True(await repository.DeleteEntryAsync(G(0x13), 2));

        Assert.Equal(2, (await repository.ReadEntriesAsync()).Count);
        Assert.Equal(2, (await repository.ReadNotesAsync()).Count);
        Assert.Equal(2, (await repository.ReadDocumentsAsync()).Count);
        Assert.Equal(2, (await repository.ReadSyncOutboxAsync()).Count);
        Assert.Equal(8, (await repository.ReadSyncCursorAsync()).StoreVersion);
        Assert.Equal(before, Snapshot(DatabasePath));
    }

    [Fact]
    public async Task Lazy_tables_created_by_ef_over_a_legacy_core_vault_match_the_legacy_structure()
    {
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath }.ToString()))
        {
            await connection.OpenAsync();
            SqliteLegacySchemaCompatibilityTests.Execute(connection, LegacySqliteVaultDdl.Core);
            SqliteLegacySchemaCompatibilityTests.Execute(connection,
                "INSERT INTO vault_header VALUES (1, 1, 1, zeroblob(16), 1, 65536, 3, 1, zeroblob(16), zeroblob(16), zeroblob(3));");
        }
        var repository = new SqliteVaultRepository(DatabasePath);

        await repository.ReadNotesAsync();
        Assert.True(await repository.MigrateToSyncSchemaAsync());

        await using var actual = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath }.ToString());
        await actual.OpenAsync();
        await using var expected = new SqliteConnection("Data Source=:memory:");
        await expected.OpenAsync();
        SqliteLegacySchemaCompatibilityTests.Execute(expected, LegacySqliteVaultDdl.Core + LegacySqliteVaultDdl.Notes + LegacySqliteVaultDdl.Sync);
        Assert.Equal(SqliteLegacySchemaCompatibilityTests.DescribeStructure(expected), SqliteLegacySchemaCompatibilityTests.DescribeStructure(actual));
    }

    [Fact]
    public async Task Vault_created_by_the_new_code_accepts_the_statements_the_legacy_code_executed()
    {
        var repository = new SqliteVaultRepository(DatabasePath);
        await repository.CreateAsync(SqliteLegacySchemaCompatibilityTests.SyntheticHeader());
        await repository.ReadNotesAsync();
        await repository.MigrateToSyncSchemaAsync();

        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath }.ToString());
        await connection.OpenAsync();
        // Instruções literais do SqliteVaultRepository legado (Entries, Notes, Sync).
        Run(connection, "INSERT INTO entries (entry_id, revision, envelope) VALUES (zeroblob(16), 1, zeroblob(8));");
        Assert.Equal(1, Run(connection, "UPDATE entries SET revision = 2, envelope = zeroblob(9) WHERE entry_id = zeroblob(16) AND revision = 1;"));
        Assert.Equal(0, Run(connection, "UPDATE entries SET revision = 3, envelope = zeroblob(9) WHERE entry_id = zeroblob(16) AND revision = 1;"));
        Run(connection, "INSERT INTO notes (note_id, revision, envelope) VALUES (zeroblob(16), 1, zeroblob(8));");
        Run(connection, "INSERT OR IGNORE INTO migrations (schema_version, applied_utc) VALUES (3, 'synthetic');");
        Run(connection, "INSERT OR IGNORE INTO sync_cursor (singleton, store_version) VALUES (1, 0);");
        Assert.Equal(1, Run(connection, "DELETE FROM entries WHERE entry_id = zeroblob(16) AND revision = 2;"));
        Assert.Equal(0, SqliteLegacySchemaCompatibilityTests.ScalarLong(connection, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'sqlite_sequence';"));
    }

    private static int Run(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteNonQuery();
    }

    private static SortedDictionary<string, string> Snapshot(string path)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString());
        connection.Open();
        return SqliteLegacySchemaCompatibilityTests.ReadTableSql(connection);
    }
}
