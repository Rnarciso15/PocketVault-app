// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

public sealed class SyncSnapshotRecoveryEntitlementTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultTests", Guid.NewGuid().ToString("N"));
    private readonly byte[] _password = "synthetic recovery entitlement password"u8.ToArray();

    public static IEnumerable<object[]> DeniedRecoveries()
    {
        foreach (var type in new[] { VaultRecordType.Note, VaultRecordType.Document })
            foreach (var inTail in new[] { false, true })
                foreach (var deleted in inTail ? new[] { false, true } : [false])
                    foreach (var withPreflight in new[] { false, true })
                        yield return [type, deleted, inTail, withPreflight];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntryOnlyRecoveryNeedsNoPremiumAuthorizer(bool withPreflight)
    {
        var (repository, vaults) = await OpenAsync();
        var snapshot = new SyncRemoteMutation(VaultRecordType.Entry, Guid.NewGuid(), 8, [1], false);
        var tail = new SyncRemoteMutation(VaultRecordType.Entry, Guid.NewGuid(), 9, [2], false);
        var download = Download([snapshot], [new SyncRemoteApplyBatch(5, [tail])]);
        var recovery = withPreflight
            ? new SyncSnapshotRecoveryService(repository, download, Preflight(repository,
                new DocumentContentStore(Path.Combine(_root, "local"), new AesGcmCryptoService()), new ContentGateway()))
            : new SyncSnapshotRecoveryService(repository, download);
        await using var sessions = new VaultSessionManager(vaults);
        var session = await sessions.UnlockAsync(_password);

        await recovery.RecoverAsync(session, (await repository.ReadHeaderAsync()).VaultId);

        Assert.Equal([1], (await repository.ReadEntryAsync(snapshot.RecordId))!.Envelope);
        Assert.Equal([2], (await repository.ReadEntryAsync(tail.RecordId))!.Envelope);
        Assert.Equal(5, (await repository.ReadSyncCursorAsync()).StoreVersion);
    }

    private static DocumentSyncRemoteContentPreflightService Preflight(SqliteVaultRepository repository,
        DocumentContentStore contents, ContentGateway gateway) => new(
            new VaultDocumentService(repository, contents, new AesGcmCryptoService(), new FileDocumentExportWriter()),
            new DocumentContentSyncDownloadService(contents, gateway), contents);

    [Fact]
    public async Task RecoveryFailureWhileDownloadingContentPreservesProjectionAndLeavesNoNewContent()
    {
        var (repository, vaults) = await OpenAsync();
        var crypto = new AesGcmCryptoService();
        var sourceContents = new DocumentContentStore(Path.Combine(_root, "source"), crypto);
        var documents = new VaultDocumentService(repository, sourceContents, crypto, new FileDocumentExportWriter());
        DocumentMetadata document;
        using (var access = await vaults.OpenAsync(_password))
            document = await documents.ImportAsync(access, new DocumentImportRequest("sintetico.bin", "application/octet-stream"),
                new MemoryStream([1, 2, 3]), 3);
        var operation = Assert.Single(await repository.ReadSyncOutboxAsync());
        await repository.MarkSyncIntentAsync(operation.OperationId, SyncOutboxState.Applied);
        var encrypted = (await repository.ReadDocumentAsync(document.DocumentId))!;
        var preservedId = Guid.NewGuid();
        await repository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(3,
            [new(VaultRecordType.Entry, preservedId, 1, [7], false)]));
        var localContents = new DocumentContentStore(Path.Combine(_root, "local"), crypto);
        var gateway = new ContentGateway();
        await using var sessions = new VaultSessionManager(vaults);
        var session = await sessions.UnlockAsync(_password);
        await new DocumentContentSyncUploadService(sourceContents, gateway).UploadAsync(session, document);
        gateway.FailChunkDownloads = true;
        var recovery = new SyncSnapshotRecoveryService(repository,
            Download([new(VaultRecordType.Document, document.DocumentId, document.Revision, encrypted.Envelope, false)], []),
            Preflight(repository, localContents, gateway));
        var vaultId = (await repository.ReadHeaderAsync()).VaultId;

        await Assert.ThrowsAnyAsync<Exception>(() => recovery.RecoverAsync(session, vaultId));

        Assert.Equal([7], (await repository.ReadEntryAsync(preservedId))!.Envelope);
        Assert.Equal(encrypted.Envelope, (await repository.ReadDocumentAsync(document.DocumentId))!.Envelope);
        Assert.Equal(3, (await repository.ReadSyncCursorAsync()).StoreVersion);
        Assert.False(localContents.Exists(document.ContentId));
        gateway.FailChunkDownloads = false;
        await recovery.RecoverAsync(session, vaultId);
        Assert.Equal(4, (await repository.ReadSyncCursorAsync()).StoreVersion);
        Assert.True(localContents.Exists(document.ContentId));
    }

    private sealed class ContentGateway : IDocumentContentSyncGateway
    {
        private byte[]? _header;
        private readonly List<byte[]> _chunks = [];
        private long _size;
        public int Reads;
        public bool FailChunkDownloads;
        public Task<DocumentContentSyncMetadata> ReadMetadataAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken = default)
        {
            Reads++;
            return _header is null ? throw new DocumentContentRemoteMissingException()
                : Task.FromResult(new DocumentContentSyncMetadata(_chunks.Count, _size, _header.ToArray()));
        }
        public Task<byte[]> DownloadChunkAsync(Guid vaultId, Guid contentId, int index, CancellationToken cancellationToken = default)
        {
            Reads++;
            if (FailChunkDownloads) throw new IOException("Falha sintética de rede.");
            return Task.FromResult(_chunks[index].ToArray());
        }
        public Task BeginAsync(Guid vaultId, Guid contentId, int totalChunks, long totalContentBytes, Guid idempotencyKey, CancellationToken cancellationToken = default)
        { _size = totalContentBytes; return Task.CompletedTask; }
        public Task UploadChunkAsync(Guid vaultId, Guid contentId, int index, ReadOnlyMemory<byte> ciphertext, CancellationToken cancellationToken = default)
        { _chunks.Add(ciphertext.ToArray()); return Task.CompletedTask; }
        public Task CommitAsync(Guid vaultId, Guid contentId, ReadOnlyMemory<byte> encryptedHeader, Guid idempotencyKey, CancellationToken cancellationToken = default)
        { _header = encryptedHeader.ToArray(); return Task.CompletedTask; }
    }

    private static SyncSnapshotRecoveryDownloadService Download(IReadOnlyList<SyncRemoteMutation> snapshot,
        IReadOnlyList<SyncRemoteApplyBatch> tail) =>
        new(new SnapshotSource(snapshot), new BatchSource(tail));

    private sealed class SnapshotSource(IReadOnlyList<SyncRemoteMutation> mutations) : ISyncSnapshotSource
    {
        private readonly Guid _snapshotId = Guid.NewGuid();
        public Task<SyncSnapshot> CreateAsync(Guid vaultId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SyncSnapshot(_snapshotId, 4, DateTimeOffset.UtcNow.AddMinutes(1)));
        public Task<SyncSnapshotPage> ReadPageAsync(Guid vaultId, SyncSnapshot snapshot, int offset,
            CancellationToken cancellationToken = default) => Task.FromResult(new SyncSnapshotPage(4, _snapshotId, mutations, false));
    }

    private sealed class BatchSource(IReadOnlyList<SyncRemoteApplyBatch> batches) : ISyncRemoteBatchSource
    {
        private int _index;
        public Task<SyncRemoteApplyBatch> ReadAsync(Guid vaultId, long cursor, CancellationToken cancellationToken = default) =>
            Task.FromResult(_index < batches.Count ? batches[_index++] : new SyncRemoteApplyBatch(cursor, []));
    }

    private async Task<(SqliteVaultRepository Repository, VaultService Vaults)> OpenAsync()
    {
        Directory.CreateDirectory(_root);
        var repository = new SqliteVaultRepository(Path.Combine(_root, "vault.db"));
        var crypto = new AesGcmCryptoService();
        var vaults = new VaultService(repository, new CheapDerivation(), crypto);
        await vaults.CreateAsync(_password);
        using (var access = await vaults.OpenAsync(_password))
            await DocumentActivationFactory.Create(repository, new CheapDerivation(), crypto,
                Path.Combine(_root, "documents")).ActivateAsync(access, _password);
        await repository.MigrateToSyncSchemaAsync();
        return (repository, vaults);
    }

    private sealed class CheapDerivation : IKeyDerivationService
    {
        public byte[] DeriveKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, KdfParameters parameters, int outputLength)
        {
            var material = new byte[password.Length + salt.Length];
            password.CopyTo(material);
            salt.CopyTo(material.AsSpan(password.Length));
            try { return HKDF.DeriveKey(HashAlgorithmName.SHA256, material, outputLength, salt.ToArray(), "testes"u8.ToArray()); }
            finally { CryptographicOperations.ZeroMemory(material); }
        }
    }

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(_password);
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(_root)) TestDirectory.Delete(_root); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
