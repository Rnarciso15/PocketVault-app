// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

// Fronteiras exatas dos limites de blob nas leituras em lista e por id: o limite é aceite, limite + 1 e
// o vazio são recusados com a mensagem de formato, antes de materializar o valor.
public sealed class SqliteBlobBoundaryExactnessTests : IDisposable
{
    private const string OversizedValueMessage = "The vault contains an oversized value.";
    private const int EntryLimit = 1024 * 1024 + 128;
    private const int NoteLimit = 512 * 1024 + 128;
    private const int DocumentLimit = 64 * 1024 + 128;
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PocketVault-sqlite-bounds-{Guid.NewGuid():N}");
    private string DatabasePath => Path.Combine(_root, "vault.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) TestDirectory.Delete(_root);
    }

    [Theory]
    [InlineData("entries", "entry_id", EntryLimit)]
    [InlineData("notes", "note_id", NoteLimit)]
    [InlineData("documents", "document_id", DocumentLimit)]
    public async Task Record_envelope_is_accepted_at_the_limit_and_refused_above_it_or_when_empty(string table, string idColumn, int limit)
    {
        var repository = await CreateAsync(table);
        var id = new byte[16];
        id[15] = 1;
        await InsertAsync(table, idColumn, id, limit);
        Assert.Equal(1, await ReadListAsync(repository, table));
        Assert.True(await ReadOneAsync(repository, table, new Guid(id, bigEndian: true)));

        await SetEnvelopeAsync(table, idColumn, id, limit + 1);
        await AssertOversizedAsync(() => ReadListAsync(repository, table));
        await AssertOversizedAsync(() => ReadOneAsync(repository, table, new Guid(id, bigEndian: true)));

        await SetEnvelopeAsync(table, idColumn, id, 0);
        await AssertOversizedAsync(() => ReadListAsync(repository, table));
        await AssertOversizedAsync(() => ReadOneAsync(repository, table, new Guid(id, bigEndian: true)));
    }

    [Fact]
    public async Task Header_writes_refuse_an_oversized_wrapped_key_before_touching_the_database()
    {
        var repository = new SqliteVaultRepository(DatabasePath);
        var oversized = SqliteLegacySchemaCompatibilityTests.SyntheticHeader() with { WrappedVaultKey = new byte[EntryLimit + 1] };

        await Assert.ThrowsAsync<VaultFormatException>(() => repository.CreateAsync(oversized));
        Assert.False(File.Exists(DatabasePath));

        var valid = oversized with { WrappedVaultKey = new byte[EntryLimit] };
        await repository.CreateAsync(valid);
        Assert.Equal(EntryLimit, (await repository.ReadHeaderAsync()).WrappedVaultKey.Length);
        await Assert.ThrowsAsync<VaultFormatException>(() => repository.UpdateHeaderAsync(oversized));
        Assert.Equal(EntryLimit, (await repository.ReadHeaderAsync()).WrappedVaultKey.Length);
    }

    private static async Task AssertOversizedAsync(Func<Task> read)
        => Assert.Equal(OversizedValueMessage, (await Assert.ThrowsAsync<VaultFormatException>(read)).Message);

    private static async Task<int> ReadListAsync(SqliteVaultRepository repository, string table) => table switch
    {
        "entries" => (await repository.ReadEntriesAsync()).Count,
        "notes" => (await repository.ReadNotesAsync()).Count,
        _ => (await repository.ReadDocumentsAsync()).Count
    };

    private static async Task<bool> ReadOneAsync(SqliteVaultRepository repository, string table, Guid id) => table switch
    {
        "entries" => await repository.ReadEntryAsync(id) is not null,
        "notes" => await repository.ReadNoteAsync(id) is not null,
        _ => await repository.ReadDocumentAsync(id) is not null
    };

    private async Task<SqliteVaultRepository> CreateAsync(string table)
    {
        var repository = new SqliteVaultRepository(DatabasePath);
        await repository.CreateAsync(SqliteLegacySchemaCompatibilityTests.SyntheticHeader());
        if (table == "notes") await repository.ReadNotesAsync();
        if (table == "documents") await ExecuteAsync(LegacySqliteVaultDdl.Documents);
        return repository;
    }

    private Task InsertAsync(string table, string idColumn, byte[] id, int size)
        => ExecuteAsync($"INSERT INTO {table} ({idColumn}, revision, envelope) VALUES (X'{Convert.ToHexString(id)}', 1, zeroblob({size}));");

    private Task SetEnvelopeAsync(string table, string idColumn, byte[] id, int size)
        => ExecuteAsync($"UPDATE {table} SET envelope = zeroblob({size}) WHERE {idColumn} = X'{Convert.ToHexString(id)}';");

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
