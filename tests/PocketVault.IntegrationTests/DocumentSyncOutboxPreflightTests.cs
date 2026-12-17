// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

/// <summary>O envelope de documento não sai da outbox antes de o conteúdo opaco estar confirmado.</summary>
public sealed class DocumentSyncOutboxPreflightTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultTests", Guid.NewGuid().ToString("N"));

    private sealed class RecordingGateway(List<string> order) : IDocumentContentSyncGateway
    {
        public Guid ContentId { get; private set; }
        private byte[]? _header;
        private int _chunks;
        private long _bytes;
        private readonly List<byte[]> _ciphertext = [];

        public Task<DocumentContentSyncMetadata> ReadMetadataAsync(Guid vaultId, Guid contentId,
            CancellationToken cancellationToken = default) => _header is null
                ? throw new DocumentContentRemoteMissingException()
                : Task.FromResult(new DocumentContentSyncMetadata(_chunks, _bytes, _header.ToArray()));

        public Task BeginAsync(Guid vaultId, Guid contentId, int totalChunks, long totalContentBytes, Guid idempotencyKey,
            CancellationToken cancellationToken = default)
        {
            Assert.NotEqual(Guid.Empty, vaultId);
            Assert.Equal(2, totalChunks);
            Assert.True(totalContentBytes > 0);
            ContentId = contentId;
            _chunks = totalChunks;
            _bytes = totalContentBytes;
            order.Add("begin");
            return Task.CompletedTask;
        }

        public Task UploadChunkAsync(Guid vaultId, Guid contentId, int index, ReadOnlyMemory<byte> ciphertext,
            CancellationToken cancellationToken = default)
        {
            Assert.Equal(ContentId, contentId);
            Assert.NotEmpty(ciphertext.ToArray());
            _ciphertext.Add(ciphertext.ToArray());
            order.Add($"chunk-{index}");
            return Task.CompletedTask;
        }

        public Task<byte[]> DownloadChunkAsync(Guid vaultId, Guid contentId, int index,
            CancellationToken cancellationToken = default) => Task.FromResult(_ciphertext[index].ToArray());

        public Task CommitAsync(Guid vaultId, Guid contentId, ReadOnlyMemory<byte> encryptedHeader, Guid idempotencyKey,
            CancellationToken cancellationToken = default)
        {
            Assert.Equal(ContentId, contentId);
            Assert.NotEmpty(encryptedHeader.ToArray());
            _header = encryptedHeader.ToArray();
            order.Add("commit");
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingDispatcher(List<string> order) : ISyncOutboxDispatcher
    {
        public IReadOnlyDictionary<Guid, Guid> DocumentContentIds { get; private set; } = new Dictionary<Guid, Guid>();

        public Task<SyncOutboxDispatchResult> DispatchAsync(Guid vaultId, CancellationToken cancellationToken = default)
        {
            order.Add("dispatch");
            return Task.FromResult(new SyncOutboxDispatchResult(1, 0));
        }

        public Task<SyncOutboxDispatchResult> DispatchAsync(Guid vaultId,
            IReadOnlyDictionary<Guid, Guid> documentContentIds, CancellationToken cancellationToken = default)
        {
            DocumentContentIds = new Dictionary<Guid, Guid>(documentContentIds);
            return DispatchAsync(vaultId, cancellationToken);
        }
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
        try { if (Directory.Exists(_root)) TestDirectory.Delete(_root); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
