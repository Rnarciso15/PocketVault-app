// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

public sealed class RecoveryKitPersistenceTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "PocketVault-recovery-tests", Guid.NewGuid().ToString("N"));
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
    public async Task CommitMigratesSchemaAndStoresOnlyTheWrappedDescriptorAtomically()
    {
        var store = new SqliteVaultRepository(DatabasePath);
        var expected = await store.ReadAsync();
        var record = new RecoveryKitRecord(1, _header.VaultId, _header.VaultKeyId, Guid.NewGuid(), 1, new byte[126]);
        var replacement = new RecoveryKitReplacement(_header with { SchemaVersion = 4 }, record, null);

        Assert.True(await store.TryCommitAsync(expected, replacement));

        var actual = await store.ReadAsync();
        Assert.Equal(4u, actual.Header.SchemaVersion);
        Assert.Equal(RecoveryKitCodec.Serialize(record), RecoveryKitCodec.Serialize(actual.Kit!));
        Assert.True(await TableExistsAsync("documents"));
        Assert.True(await TableExistsAsync("vault_recovery_kit"));
        Assert.Equal(1L, await ScalarAsync("SELECT COUNT(*) FROM migrations WHERE schema_version = 4;"));
        await Assert.ThrowsAsync<VaultFormatException>(() => store.MigrateToSyncSchemaAsync());

        var rotationState = await store.ReadAsync();
        var rotated = record with { RecoveryId = Guid.NewGuid(), Generation = 2, WrappedVaultKey = Enumerable.Repeat((byte)9, 126).ToArray() };
        Assert.True(await store.TryCommitAsync(rotationState,
            new RecoveryKitReplacement(rotationState.Header with { WrappedVaultKey = [4, 5, 6] }, rotated, null)));
        Assert.Equal(2UL, (await store.ReadAsync()).Kit!.Generation);
    }

    [Fact]
    public async Task StaleSnapshotDoesNotChangeAnything()
    {
        var store = new SqliteVaultRepository(DatabasePath);
        var expected = await store.ReadAsync();
        var other = new RecoveryKitRecord(1, _header.VaultId, _header.VaultKeyId, Guid.NewGuid(), 1, new byte[126]);
        await store.TryCommitAsync(expected, new RecoveryKitReplacement(_header with { SchemaVersion = 4 }, other, null));

        var candidate = new RecoveryKitRecord(1, _header.VaultId, _header.VaultKeyId, Guid.NewGuid(), 1, new byte[126]);
        Assert.False(await store.TryCommitAsync(expected, new RecoveryKitReplacement(_header with { SchemaVersion = 4 }, candidate, null)));
        Assert.Equal(RecoveryKitCodec.Serialize(other), RecoveryKitCodec.Serialize((await store.ReadAsync()).Kit!));
    }

    [Fact]
    public async Task SchemaTwoMigrationPreservesDocumentCiphertextByteForByte()
    {
        var repository = new SqliteVaultRepository(DatabasePath);
        var document = new EncryptedDocument(Guid.NewGuid(), 1, [9, 8, 7, 6]);
        var documentsHeader = _header with { SchemaVersion = 2 };
        Assert.True(await repository.MigrateToDocumentsSchemaAsync(documentsHeader));
        await repository.CreateDocumentAsync(document);
        var expected = await repository.ReadAsync();
        var kit = new RecoveryKitRecord(1, _header.VaultId, _header.VaultKeyId, Guid.NewGuid(), 1, new byte[126]);

        Assert.True(await repository.TryCommitAsync(expected,
            new RecoveryKitReplacement(documentsHeader with { SchemaVersion = 4 }, kit, null)));

        Assert.Equal(document.Envelope, (await repository.ReadDocumentAsync(document.DocumentId))!.Envelope);
    }

    [Fact]
    public async Task SyncStateBlocksRecoveryKitMigrationButAnEmptySyncSchemaDoesNot()
    {
        var repository = new SqliteVaultRepository(DatabasePath);
        await repository.MigrateToSyncSchemaAsync();
        // Estrutura vazia (o que a aplicação cria em todos os cofres no desbloqueio) não é estado de sincronização.
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM sync_outbox;"));
        // Um cursor que já avançou prova que o cofre foi sincronizado: recusa-se.
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath }.ToString()))
        {
            await connection.OpenAsync();
            var update = connection.CreateCommand();
            update.CommandText = "UPDATE sync_cursor SET store_version = 1 WHERE singleton = 1;";
            await update.ExecuteNonQueryAsync();
        }
        var expected = await repository.ReadAsync();
        var kit = new RecoveryKitRecord(1, _header.VaultId, _header.VaultKeyId, Guid.NewGuid(), 1, new byte[126]);

        await Assert.ThrowsAsync<VaultFormatException>(() => repository.TryCommitAsync(expected,
            new RecoveryKitReplacement(_header with { SchemaVersion = 4 }, kit, null)));

        Assert.Equal(1u, (await repository.ReadHeaderAsync()).SchemaVersion);
        Assert.False(await TableExistsAsync("vault_recovery_kit"));
    }

    [Fact]
    public async Task ChangedSecurityMetadataMakesTheSnapshotStaleWithoutPartialWrites()
    {
        var repository = new SqliteVaultRepository(DatabasePath);
        var initial = new VaultSecurityMetadata(_header.VaultId, 1, [], null, null, [], new byte[16], [1]);
        await repository.ReplaceSecurityMetadataAsync(initial);
        var expected = await repository.ReadAsync();
        await repository.ReplaceSecurityMetadataAsync(initial with { Generation = 2, RecoveryKeyCheck = [2] });
        var record = new RecoveryKitRecord(1, _header.VaultId, _header.VaultKeyId, Guid.NewGuid(), 1, new byte[126]);

        Assert.False(await repository.TryCommitAsync(expected,
            new RecoveryKitReplacement(_header with { SchemaVersion = 4 }, record, expected.Security)));

        Assert.Equal(1u, (await repository.ReadHeaderAsync()).SchemaVersion);
        Assert.False(await TableExistsAsync("vault_recovery_kit"));
    }

    private async Task<bool> TableExistsAsync(string name)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath }.ToString());
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$name;";
        command.Parameters.AddWithValue("$name", name);
        return await command.ExecuteScalarAsync() is not null;
    }

    private async Task<long> ScalarAsync(string sql)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath }.ToString());
        await connection.OpenAsync();
        var command = connection.CreateCommand(); command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
