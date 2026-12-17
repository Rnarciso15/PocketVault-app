// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

/// <summary>Frozen synthetic browser PVLT read through the real Desktop note service.</summary>
public sealed class WebVaultNoteCryptoInteroperabilityTests
{
    [Fact]
    public async Task DesktopAcceptsFrozenBrowserVaultNoteReferenceVector()
    {
        var key = Convert.FromHexString("202122232425262728292A2B2C2D2E2F303132333435363738393A3B3C3D3E3F");
        var envelope = Convert.FromBase64String("UFZMVAIJAQAQITJDVGV2h5ipusvc7f4PAAAAAaGyw9Tl9gcYKTpLXG1+j5AMEAAAAgAAESIzRFVmd4iZqrvM3e7/YGFiY2RlZmdoaWprmbbEz9HqWTTIJlXfJi5HVBcy/TRsPW/4M4qLUbywngkCnh+1QPS1wzpFVXoeeAZuPaVai/Ystg/mf4AXW/l/b50kI2baOOfmWKgdCNkICtbOHWy8TepGwP5Ny6TTt5IwyjPQ7tvHBMYBFKk2hi8ooLiRw8hQPVg5iLo/qUVH0JZ49lUGyHR6BH4oxmKS09eqmEs0shKnvQ154z2i0PKHi8JO2WnxzoeztZgLP5p42woDQsODDUI01mTAbkrcP2PaO115xMyk+C8J8hc48sfiQFtVmxeT8GWX5xsWOZKQYY1BzKL8/6b4pZtbJEb9NT5uTGn59iI1SEr60+oBUXHWRsd10hD6A/dvg4lSx3FyWSVbyomMNa+UG59l/1P2TZnvRQZnA8KL6dfVptaHtGhUpwaqm3rbifyShkYAtwTYB0lJ427spcmV89/EvoDodEDH0vsSTIeH2rNcDI+gXxUwFp+dSII6rEjUYmGoHynx8IulANAINoZxdCmPSVGE1GM2t51DteVAHyG/KgU1kU5BNZT8dOhcgCmQI7qkFtJnmooEb4M4jqkn6WAlbocn8kDPb9i9StD0o7vWuOq8CwA108FrGYe3R82gJr587y6c71zuTQP1w1d6ClOU1AptMqji52dMuNMYnd/4yNfIviBKjVtQ9KG87/o/yaFODaBYEK476OBKkjBB1oOrUmr1ETW5");
        var vaultId = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
        var keyId = Guid.Parse("10213243-5465-7687-98a9-bacbdcedfe0f");
        var noteId = Guid.Parse("a1b2c3d4-e5f6-0718-293a-4b5c6d7e8f90");
        try
        {
            var header = new VaultHeader(2, 1, vaultId, KdfAlgorithm.Argon2id,
                new KdfParameters(256 * 1024, 3, 4), new byte[16], keyId, [1]);
            using var access = new VaultAccess(header, new SensitiveBuffer(key));
            var service = new VaultNoteService(new OneNote(new EncryptedNote(noteId, 1, envelope)), new AesGcmCryptoService());
            var note = await service.ReadNoteAsync(access, noteId);
            Assert.NotNull(note);
            Assert.Equal(noteId, note.Id);
            Assert.Equal("Olá € <>&'\"", note.Title);
            Assert.Contains("# Markdown", note.Content, StringComparison.Ordinal);
            Assert.Contains("東京", note.Content, StringComparison.Ordinal);
            Assert.Contains("synthetic", note.Content, StringComparison.Ordinal);
            Assert.Equal("Interop", note.Category);
            Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1700000000000), note.CreatedUtc);
            Assert.Equal(1, note.Revision);
        }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(envelope); }
    }

    private sealed class OneNote(EncryptedNote note) : IVaultRepository
    {
        public Task CreateAsync(VaultHeader header, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<VaultHeader> ReadHeaderAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateHeaderAsync(VaultHeader header, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<EncryptedEntry>> ReadEntriesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EncryptedEntry?> ReadEntryAsync(Guid entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntryAsync(EncryptedEntry entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntriesAsync(IReadOnlyList<EncryptedEntry> entries, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> UpdateEntryAsync(EncryptedEntry entry, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> DeleteEntryAsync(Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EncryptedNote?> ReadNoteAsync(Guid noteId, CancellationToken cancellationToken = default) => Task.FromResult<EncryptedNote?>(noteId == note.NoteId ? note : null);
    }
}
