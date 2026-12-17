// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

public sealed class SqliteBlobBoundsCharacterizationTests : IDisposable
{
    private const string OversizedValueMessage = "The vault contains an oversized value.";
    private const int MaximumEnvelopeBytes = 1024 * 1024 + 128;
    private const int MaximumNoteEnvelopeBytes = 512 * 1024 + 128;
    private readonly string _directory = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultBlobBoundsTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task OversizedWrappedVaultKeyIsRejectedBeforeBlobMaterialization()
    {
        var (repository, vault) = CreateVault("header.db");
        var password = "synthetic blob-bound password"u8.ToArray();
        try
        {
            await vault.CreateAsync(password);
            await SetBlobToZeroesAsync(repository.DatabasePath, "UPDATE vault_header SET wrapped_vault_key = zeroblob($size) WHERE singleton = 1;", MaximumEnvelopeBytes + 1);

            var exception = await Assert.ThrowsAsync<VaultFormatException>(() => repository.ReadHeaderAsync());

            Assert.Equal(OversizedValueMessage, exception.Message);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task OversizedEntryEnvelopeIsRejectedBeforeBlobMaterialization()
    {
        var (repository, vault) = CreateVault("entry.db");
        var password = "synthetic blob-bound password"u8.ToArray();
        var entryId = Guid.NewGuid();
        try
        {
            await vault.CreateAsync(password);
            await repository.CreateEntryAsync(new EncryptedEntry(entryId, 1, [0x01]));
            await SetBlobToZeroesAsync(repository.DatabasePath, "UPDATE entries SET envelope = zeroblob($size) WHERE entry_id = $id;", MaximumEnvelopeBytes + 1, entryId);

            var exception = await Assert.ThrowsAsync<VaultFormatException>(() => repository.ReadEntryAsync(entryId));

            Assert.Equal(OversizedValueMessage, exception.Message);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task OversizedNoteEnvelopeIsRejectedBeforeBlobMaterialization()
    {
        var (repository, vault, notes) = CreateVaultWithNotes("note.db");
        var password = "synthetic blob-bound password"u8.ToArray();
        var noteId = Guid.NewGuid();
        try
        {
            await vault.CreateAsync(password);
            await repository.CreateNoteAsync(new EncryptedNote(noteId, 1, [0x01]));
            await SetBlobToZeroesAsync(repository.DatabasePath, "UPDATE notes SET envelope = zeroblob($size) WHERE note_id = $id;", MaximumNoteEnvelopeBytes + 1, noteId);

            var exception = await Assert.ThrowsAsync<VaultFormatException>(() => repository.ReadNoteAsync(noteId));

            Assert.Equal(OversizedValueMessage, exception.Message);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    private (SqliteVaultRepository Repository, VaultService Vault) CreateVault(string name)
    {
        Directory.CreateDirectory(_directory);
        var repository = new SqliteVaultRepository(Path.Combine(_directory, name));
        return (repository, new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService()));
    }

    private (SqliteVaultRepository Repository, VaultService Vault, VaultNoteService Notes) CreateVaultWithNotes(string name)
    {
        var (repository, vault) = CreateVault(name);
        var crypto = new AesGcmCryptoService();
        return (repository, vault, new VaultNoteService(repository, crypto));
    }

    private static async Task SetBlobToZeroesAsync(string databasePath, string sql, int size, Guid? id = null)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString());
        await connection.OpenAsync();
        await using (connection)
        {
            var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddWithValue("$size", size);
            if (id is not null) command.Parameters.AddWithValue("$id", id.Value.ToByteArray(bigEndian: true));
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) TestDirectory.Delete(_directory);
    }
}
