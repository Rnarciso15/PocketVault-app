// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Application.Vaults;
using PocketVault.Web.Application.Replica;
using PocketVault.Web.Infrastructure.Replica;
using PocketVault.WebDevelopmentReplica;

namespace PocketVault.Web.IntegrationTests;

public sealed class DevelopmentReplicaGeneratorTests
{
    [Fact]
    public async Task Generated_Development_Replica_Is_Encrypted_And_Decrypts_Through_Desktop_Contracts()
    {
        var json = await DevelopmentReplicaGenerator.GenerateJsonAsync();
        var directory = Path.Combine(Path.GetTempPath(), $"PocketVault-Web-Development-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "development-vault.json");
        Directory.CreateDirectory(directory);

        try
        {
            var jsonText = Encoding.UTF8.GetString(json);
            Assert.Equal(DevelopmentReplicaGenerator.ExpectedEntryCount, CountEntries(jsonText));
            Assert.Equal(DevelopmentReplicaGenerator.ExpectedNoteCount, CountNotes(jsonText));
            foreach (var plaintext in DevelopmentReplicaGenerator.KnownPlaintextFragments)
            {
                Assert.DoesNotContain(plaintext, jsonText, StringComparison.Ordinal);
            }
            foreach (var plaintext in DevelopmentReplicaGenerator.KnownNotePlaintextFragments)
            {
                Assert.DoesNotContain(plaintext, jsonText, StringComparison.Ordinal);
            }

            await File.WriteAllBytesAsync(path, json);
            var snapshot = await new FileEncryptedVaultSnapshotReader(path).ReadConfiguredSnapshotAsync();
            Assert.Equal(DevelopmentReplicaGenerator.ExpectedEntryCount, snapshot.Entries.Count);
            Assert.Equal(2, snapshot.Version);
            Assert.Equal(DevelopmentReplicaGenerator.ExpectedNoteCount, snapshot.Notes.Count);
            Assert.Equal(256 * 1024, snapshot.Header.KdfMemoryKiB);
            Assert.Equal(3, snapshot.Header.KdfIterations);
            Assert.Equal(4, snapshot.Header.KdfParallelism);

            using var repository = new SnapshotRepository(snapshot);
            var service = new VaultService(
                repository,
                new Argon2idKeyDerivationService(),
                new AesGcmCryptoService());
            var password = Encoding.UTF8.GetBytes(DevelopmentReplicaGenerator.SyntheticPassword);
            try
            {
                using var access = await service.OpenAsync(password);
                var entries = await service.ReadEntriesAsync(access);
                var notes = await new VaultNoteService(repository, new AesGcmCryptoService())
                    .ReadNotesAsync(access);
                Assert.Equal(DevelopmentReplicaGenerator.ExpectedEntryCount, entries.Count);
                Assert.Equal(DevelopmentReplicaGenerator.ExpectedNoteCount, notes.Count);
                Assert.Contains(entries, entry => entry.Name == "Atlas Workspace");
                Assert.Contains(entries, entry => entry.Name == "Very Long Synthetic Service Name For Layout Testing");
                Assert.Contains(entries, entry => entry.Username == string.Empty);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(password);
            }

            await using var factory = CreateFactory(path);
            using var client = factory.CreateClient();
            using var snapshotResponse = await client.GetAsync($"/api/vaults/{snapshot.Header.VaultId:D}/replica");
            Assert.Equal(HttpStatusCode.Unauthorized, snapshotResponse.StatusCode);
            Assert.Equal("no-store", Assert.Single(snapshotResponse.Headers.GetValues("Cache-Control")));
            var responseJson = await snapshotResponse.Content.ReadAsStringAsync();
            Assert.DoesNotContain(jsonText, responseJson, StringComparison.Ordinal);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Development_InitialVaultId_Is_The_Canonical_V2_Replica_Header_Identity()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, $"identity-test-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "development-vault.json");
        var relativePath = Path.GetRelativePath(AppContext.BaseDirectory, path);
        var json = await DevelopmentReplicaGenerator.GenerateJsonAsync();
        Directory.CreateDirectory(directory);

        try
        {
            await File.WriteAllBytesAsync(path, json);
            var snapshot = await new FileEncryptedVaultSnapshotReader(path).ReadConfiguredSnapshotAsync();
            Assert.Equal(snapshot.Header.VaultId, DevelopmentVaultIdentity.RequireConfiguredReplicaVaultId(relativePath));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
            Directory.Delete(directory, recursive: true);
        }
    }

    private static WebApplicationFactory<Program> CreateFactory(string replicaPath) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            var vaultId = new FileEncryptedVaultSnapshotReader(replicaPath).ReadConfiguredSnapshotAsync().GetAwaiter().GetResult().Header.VaultId;
            builder.UseSetting("PocketVault:WebAuthn:InitialVaultId", vaultId.ToString("D"));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IEncryptedVaultSnapshotReader>();
                services.AddSingleton<IEncryptedVaultSnapshotReader>(
                    new FileEncryptedVaultSnapshotReader(replicaPath));
            });
        });

    private static int CountEntries(string json)
    {
        using var document = System.Text.Json.JsonDocument.Parse(json);
        return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array
            ? document.RootElement.GetArrayLength()
            : document.RootElement.GetProperty("entries").GetArrayLength();
    }

    private static int CountNotes(string json)
    {
        using var document = System.Text.Json.JsonDocument.Parse(json);
        return document.RootElement.GetProperty("notes").GetArrayLength();
    }

    private sealed class SnapshotRepository : IVaultRepository, IDisposable
    {
        private readonly VaultHeader _header;
        private readonly IReadOnlyList<EncryptedEntry> _entries;
        private readonly IReadOnlyList<EncryptedNote> _notes;

        public SnapshotRepository(EncryptedVaultReplicaSnapshot snapshot)
        {
            _header = new VaultHeader(
                snapshot.Header.FormatVersion,
                snapshot.Header.SchemaVersion,
                snapshot.Header.VaultId,
                KdfAlgorithm.Argon2id,
                new KdfParameters(
                    snapshot.Header.KdfMemoryKiB,
                    snapshot.Header.KdfIterations,
                    snapshot.Header.KdfParallelism),
                snapshot.Header.Salt.ToArray(),
                snapshot.Header.VaultKeyId,
                snapshot.Header.WrappedVaultKey.ToArray());
            _entries = snapshot.Entries
                .Select(entry => new EncryptedEntry(entry.EntryId, 1, entry.Envelope.ToArray()))
                .ToArray();
            _notes = snapshot.Notes
                .Select(note => new EncryptedNote(note.NoteId, 1, note.Envelope.ToArray()))
                .ToArray();
        }

        public Task<VaultHeader> ReadHeaderAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_header);

        public Task<IReadOnlyList<EncryptedEntry>> ReadEntriesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_entries);

        public Task<IReadOnlyList<EncryptedNote>> ReadNotesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_notes);

        public void Dispose()
        {
            CryptographicOperations.ZeroMemory(_header.Salt);
            CryptographicOperations.ZeroMemory(_header.WrappedVaultKey);
            foreach (var entry in _entries)
            {
                CryptographicOperations.ZeroMemory(entry.Envelope);
            }
            foreach (var note in _notes)
            {
                CryptographicOperations.ZeroMemory(note.Envelope);
            }
        }

        public Task CreateAsync(VaultHeader header, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateHeaderAsync(VaultHeader header, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EncryptedEntry?> ReadEntryAsync(Guid entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntryAsync(EncryptedEntry entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntriesAsync(IReadOnlyList<EncryptedEntry> entries, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> UpdateEntryAsync(EncryptedEntry entry, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> DeleteEntryAsync(Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EncryptedNote?> ReadNoteAsync(Guid noteId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateNoteAsync(EncryptedNote note, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> UpdateNoteAsync(EncryptedNote note, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> DeleteNoteAsync(Guid noteId, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
