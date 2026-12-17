// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

/// <summary>Frozen synthetic browser PVLT read through the real Desktop vault service.</summary>
public sealed class WebVaultEntryCryptoInteroperabilityTests
{
    private const string FrozenBrowserEnvelope =
        "UFZMVAICAQAQITJDVGV2h5ipusvc7f4PAAAAAbLD1OX2BxgpOEpbbH2OnwEMEAAAAgAAESIzRFVmd4iZqrvM3e7/YGFiY2RlZmdoaWprmbbEz9HqWTfLJ1TYIS9GVBQxqzVsPGD7MoqKULuwnggCnR+0QPu1wjpMVHoeeBxmJKwdk+5PjQ/beZBwcbo0QJh3cEK5RM6jWKttF/BNCtW4BEX5TehCqtcIy6bW3Lt1yjHQ/tXJU9YLCLMyhT4ooLjTl+lQPB0olKgjtU5jxM0/rQF0ySVMMR8kuE6v/Piz2hkL6HWlvQ154z2i0PKHhL5YyXul95Xu96BqJeRtlSITAJzBHR9j2mLAa2LMawacal1v147mpD0D4E98toehSlhYmQiF+mKC4i0HdNXSMdcBkPfiu/O74IQYfQ2xaDZkUTLm515gWFroxagcQ3PaRIk6hlWpAe1t/9xE0GZjJXBPr+jvSeHYUtEtvlOyAtC8OVIzQoCJ5dWW54LC8ycG/gSwmROV3bnAyRYCuwaMRg4a4XSXp4jZo5eFvIzqCBXRxewDMNKTv9I/DoOiDF1xRNrZSv82rgGHBCD+UHu4pM6nGoRaY8N9dnnODVOe1mM2t51DteVAHyG/KgU1kU5BNZT8dOhcgCmQI7qkFtJnmooEb4M4jqkn6WAlbocn8kDPb9i9StD0o7vWuOq8CwA108FrGYe3R82gJr587y6c71zuTQP1w1d6ClOU1AptMqji52dMuNMYnd/4yNfIviBKjVtQ9KG87/o/yaFODaBYEK7JiUShEUBBOsJaxrvJJtlT";

    [Fact]
    public async Task DesktopAcceptsFrozenBrowserVaultEntryReferenceVector()
    {
        var key = Convert.FromHexString("202122232425262728292A2B2C2D2E2F303132333435363738393A3B3C3D3E3F");
        var envelope = Convert.FromBase64String(FrozenBrowserEnvelope);
        var vaultId = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
        var keyId = Guid.Parse("10213243-5465-7687-98a9-bacbdcedfe0f");
        var entryId = Guid.Parse("b2c3d4e5-f607-1829-384a-5b6c7d8e9f01");
        try
        {
            var header = new VaultHeader(2, 1, vaultId, KdfAlgorithm.Argon2id,
                new KdfParameters(256 * 1024, 3, 4), new byte[16], keyId, [1]);
            using var access = new VaultAccess(header, new SensitiveBuffer(key));
            var repository = new OneEntry(new EncryptedEntry(entryId, 1, envelope));
            var service = new VaultService(repository, new UnusedKeyDerivation(), new AesGcmCryptoService());

            var entry = await service.ReadEntryAsync(access, entryId);

            Assert.NotNull(entry);
            Assert.Equal(entryId, entry.Id);
            Assert.Equal("Atlas Workspace <>&'\"", entry.Name);
            Assert.Equal("atlas.user@example.test", entry.Username);
            Assert.Equal("synthetic-P4ss € \\ \"quoted\"", entry.Password);
            Assert.Equal("https://workspace.example.test/sign-in?a=1&b=2", entry.Url);
            Assert.Equal("東京\nlinha dois\ttab", entry.Notes);
            Assert.Equal("Interop", entry.Category);
            Assert.Equal(["alpha", "東京", "shared"], entry.Tags);
            Assert.True(entry.IsFavorite);
            Assert.Equal(1, entry.Revision);

            // Re-encrypting the same decrypted entry with the Desktop codec must rebuild the
            // identical 66-byte authenticated context. That equality pins the browser's JSON
            // escaping and its padding bucket to the Desktop serializer byte for byte, so a
            // browser-written entry is indistinguishable in size from a Desktop-written one.
            await service.UpdateEntryAsync(access, entry);
            Assert.NotNull(repository.Written);
            Assert.Equal(envelope.Length, repository.Written.Length);
            Assert.Equal(envelope[..66], repository.Written[..66]);
        }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(envelope); }
    }

    private sealed class UnusedKeyDerivation : IKeyDerivationService
    {
        public byte[] DeriveKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, KdfParameters parameters, int outputLength) =>
            throw new NotSupportedException();
    }

    private sealed class OneEntry(EncryptedEntry entry) : IVaultRepository
    {
        public byte[]? Written { get; private set; }

        public Task CreateAsync(VaultHeader header, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<VaultHeader> ReadHeaderAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateHeaderAsync(VaultHeader header, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<EncryptedEntry>> ReadEntriesAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<EncryptedEntry>>([entry]);
        public Task<EncryptedEntry?> ReadEntryAsync(Guid entryId, CancellationToken cancellationToken = default) => Task.FromResult<EncryptedEntry?>(entryId == entry.EntryId ? entry : null);
        public Task CreateEntryAsync(EncryptedEntry created, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntriesAsync(IReadOnlyList<EncryptedEntry> entries, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<bool> UpdateEntryAsync(EncryptedEntry updated, long expectedRevision, CancellationToken cancellationToken = default)
        {
            // The service zeroes the envelope once this returns, so the comparison copy is taken here.
            Written = updated.Envelope.ToArray();
            return Task.FromResult(true);
        }

        public Task<bool> DeleteEntryAsync(Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EncryptedNote?> ReadNoteAsync(Guid noteId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
