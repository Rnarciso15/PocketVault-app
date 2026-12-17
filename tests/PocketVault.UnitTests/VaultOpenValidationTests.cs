// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Application.Vaults;

namespace PocketVault.UnitTests;

public sealed class VaultOpenValidationTests
{
    [Theory]
    [InlineData(65535, 3, 4)]
    [InlineData(1048577, 3, 4)]
    [InlineData(65536, 0, 4)]
    [InlineData(65536, 11, 4)]
    [InlineData(65536, 3, 0)]
    [InlineData(65536, 3, 17)]
    public async Task HostileKdfHeaderIsRejectedBeforeDerivation(int memory, int iterations, int parallelism)
    {
        var header = Header() with { KdfParameters = new KdfParameters(memory, iterations, parallelism) };
        var derivation = new CountingDerivation();
        var service = new VaultService(new HeaderOnlyRepository(header), derivation, new AesGcmCryptoService());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.OpenAsync("synthetic"u8.ToArray()));
        Assert.Equal(0, derivation.Calls);
    }

    private static VaultHeader Header() => new(CryptoEnvelope.CurrentVersion, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id,
        KdfParameters.Recommended, new byte[16], Guid.NewGuid(), [1]);

    private sealed class CountingDerivation : IKeyDerivationService
    {
        public int Calls { get; private set; }
        public byte[] DeriveKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, KdfParameters parameters, int outputLength)
        {
            Calls++;
            throw new InvalidOperationException();
        }
    }

    private sealed class HeaderOnlyRepository(VaultHeader header) : IVaultRepository
    {
        public Task<VaultHeader> ReadHeaderAsync(CancellationToken cancellationToken = default) => Task.FromResult(header);
        public Task CreateAsync(VaultHeader value, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateHeaderAsync(VaultHeader value, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<EncryptedEntry>> ReadEntriesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EncryptedEntry?> ReadEntryAsync(Guid entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntryAsync(EncryptedEntry entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntriesAsync(IReadOnlyList<EncryptedEntry> entries, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> UpdateEntryAsync(EncryptedEntry entry, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> DeleteEntryAsync(Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
