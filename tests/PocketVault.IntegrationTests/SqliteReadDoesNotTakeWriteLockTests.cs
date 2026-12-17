// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

// As leituras não podem esperar por uma transação de escrita de outra ligação só para confirmar que a
// tabela existe: a criação preguiçosa só abre transação de escrita quando a tabela falta.
public sealed class SqliteReadDoesNotTakeWriteLockTests : IDisposable
{
    private static readonly TimeSpan HeldFor = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(500);
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PocketVault-sqlite-readlock-{Guid.NewGuid():N}");
    private string DatabasePath => Path.Combine(_root, "vault.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) TestDirectory.Delete(_root);
    }

    [Fact]
    public async Task Reads_of_existing_tables_are_not_blocked_by_an_open_write_transaction()
    {
        var repository = new SqliteVaultRepository(DatabasePath);
        await repository.CreateAsync(SqliteLegacySchemaCompatibilityTests.SyntheticHeader());
        var noteId = Guid.NewGuid();
        await repository.CreateNoteAsync(new EncryptedNote(noteId, 1, [1, 2, 3]));
        await repository.ReadSecurityMetadataAsync(Guid.NewGuid());

        await using var writer = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath }.ToString());
        await writer.OpenAsync();
        await using var transaction = writer.BeginTransaction();
        try
        {
            var held = Stopwatch.StartNew();
            var notes = await Timed(() => repository.ReadNotesAsync());
            var note = await Timed(() => repository.ReadNoteAsync(noteId));
            var security = await Timed(() => repository.ReadSecurityMetadataAsync(Guid.NewGuid()));

            Assert.True(held.Elapsed < HeldFor, "A transação de escrita ainda tinha de estar aberta durante as leituras.");
            Assert.Single(notes.Result);
            Assert.NotNull(note.Result);
            Assert.Null(security.Result);
            Assert.All(new[] { notes.Elapsed, note.Elapsed, security.Elapsed }, elapsed => Assert.True(elapsed < Limit,
                $"A leitura esperou {elapsed.TotalMilliseconds:F0} ms por uma transação de escrita alheia."));
        }
        finally
        {
            await transaction.RollbackAsync();
        }
    }

    [Fact]
    public async Task Concurrent_lazy_creation_still_creates_the_table_exactly_once()
    {
        var repository = new SqliteVaultRepository(DatabasePath);
        await repository.CreateAsync(SqliteLegacySchemaCompatibilityTests.SyntheticHeader());

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => new SqliteVaultRepository(DatabasePath).ReadNotesAsync()));

        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath }.ToString());
        await connection.OpenAsync();
        Assert.Equal(1, SqliteLegacySchemaCompatibilityTests.ScalarLong(connection,
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'notes';"));
    }

    [Fact]
    public void Static_table_names_match_the_ef_mapping_of_every_schema_entity()
    {
        AssertMatches<SqliteVaultHeaderRow>();
        AssertMatches<SqliteVaultEntryRow>();
        AssertMatches<SqliteVaultNoteRow>();
        AssertMatches<SqliteVaultDocumentRow>();
        AssertMatches<SqliteVaultSecurityRow>();
        AssertMatches<SqliteVaultRecoveryKitRow>();
        AssertMatches<SqliteVaultMigrationRow>();
        AssertMatches<SqliteSyncCursorRow>();
        AssertMatches<SqliteSyncTombstoneRow>();
        AssertMatches<SqliteSyncOutboxRow>();
    }

    private static void AssertMatches<TEntity>() where TEntity : class
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        var options = new DbContextOptionsBuilder<SqliteVaultSchemaDbContext<TEntity>>()
            .UseSqlite(connection).Options;
        using var context = new SqliteVaultSchemaDbContext<TEntity>(options);
        Assert.Equal(context.Model.FindEntityType(typeof(TEntity))!.GetTableName(), SqliteVaultSchemaModel.TableName<TEntity>());
    }

    private static async Task<(T Result, TimeSpan Elapsed)> Timed<T>(Func<Task<T>> read)
    {
        var watch = Stopwatch.StartNew();
        var result = await read();
        return (result, watch.Elapsed);
    }
}
