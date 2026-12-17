// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Application.Vaults;

namespace PocketVault.UnitTests;

[Collection("Argon2id resource budget")]
public sealed class VaultSecurityServiceTests
{
    [Fact]
    public async Task RecoveryEnvelopeRoundTripsAndRequiresBothFactors()
    {
        var repository = new MemoryRepository();
        var crypto = new AesGcmCryptoService();
        var service = new VaultSecurityService(repository, new Argon2idKeyDerivationService(), crypto, new MfaKeyDerivationService(), new RecoveryKeyService());
        var header = new VaultHeader(CryptoEnvelope.CurrentVersion, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id, KdfParameters.Recommended,
            RandomNumberGenerator.GetBytes(16), Guid.NewGuid(), [1]);
        var passwordKey = RandomNumberGenerator.GetBytes(32);
        var vaultKey = RandomNumberGenerator.GetBytes(32);

        var created = await service.CreateAsync(header, passwordKey, vaultKey);
        using var access = await service.OpenWithRecoveryAsync(header, passwordKey, created.RecoveryKey);

        Assert.True(access.VaultKey.SequenceEqual(vaultKey));
        await Assert.ThrowsAsync<VaultAuthenticationException>(() => service.OpenWithRecoveryAsync(header, RandomNumberGenerator.GetBytes(32), created.RecoveryKey));
    }

    [Fact]
    public async Task FidoEnvelopeRoundTripsForTheRegisteredCredential()
    {
        var repository = new MemoryRepository();
        var crypto = new AesGcmCryptoService();
        var service = new VaultSecurityService(repository, new Argon2idKeyDerivationService(), crypto, new MfaKeyDerivationService(), new RecoveryKeyService());
        var header = new VaultHeader(CryptoEnvelope.CurrentVersion, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id, KdfParameters.Recommended,
            RandomNumberGenerator.GetBytes(16), Guid.NewGuid(), [1]);
        var passwordKey = RandomNumberGenerator.GetBytes(32);
        var vaultKey = RandomNumberGenerator.GetBytes(32);
        await service.CreateAsync(header, passwordKey, vaultKey);
        var factor = new FidoFactorRecord([1, 2, 3, 4], "fake", "Test key", DateTimeOffset.UtcNow);
        var provider = new FakeFactorProvider("fake", RandomNumberGenerator.GetBytes(32));

        var metadata = await service.AddFidoFactorAsync(header, passwordKey, vaultKey, provider, factor);
        using var access = await service.OpenWithFidoAsync(header, passwordKey, provider, factor);

        Assert.Single(metadata.FidoEnvelopes);
        Assert.Equal(factor.CredentialId, metadata.FidoEnvelopes[0].CredentialId);
        Assert.True(access.VaultKey.SequenceEqual(vaultKey));
    }

    [Fact]
    public async Task OpenWithFidoZerosInvalidDecryptedVaultKey()
    {
        var repository = new MemoryRepository();
        var realCrypto = new AesGcmCryptoService();
        var header = new VaultHeader(CryptoEnvelope.CurrentVersion, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id, KdfParameters.Recommended,
            RandomNumberGenerator.GetBytes(16), Guid.NewGuid(), [1]);
        var passwordKey = RandomNumberGenerator.GetBytes(32);
        var vaultKey = RandomNumberGenerator.GetBytes(32);
        var creator = new VaultSecurityService(repository, new Argon2idKeyDerivationService(), realCrypto, new MfaKeyDerivationService(), new RecoveryKeyService());
        await creator.CreateAsync(header, passwordKey, vaultKey);
        var factor = new FidoFactorRecord([1, 2, 3, 4], "fake", "Test key", DateTimeOffset.UtcNow);
        var provider = new FakeFactorProvider("fake", RandomNumberGenerator.GetBytes(32));
        await creator.AddFidoFactorAsync(header, passwordKey, vaultKey, provider, factor);
        var invalidKey = RandomNumberGenerator.GetBytes(31);
        var service = new VaultSecurityService(repository, new Argon2idKeyDerivationService(), new InvalidPlaintextCryptoService(realCrypto, invalidKey), new MfaKeyDerivationService(), new RecoveryKeyService());

        await Assert.ThrowsAsync<VaultFormatException>(() => service.OpenWithFidoAsync(header, passwordKey, provider, factor));

        Assert.True(invalidKey.All(value => value == 0), "The invalid decrypted key must be cleared.");
    }

    [Fact]
    public async Task OpenWithRecoveryZerosInvalidDecryptedVaultKey()
    {
        var repository = new MemoryRepository();
        var realCrypto = new AesGcmCryptoService();
        var header = new VaultHeader(CryptoEnvelope.CurrentVersion, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id, KdfParameters.Recommended,
            RandomNumberGenerator.GetBytes(16), Guid.NewGuid(), [1]);
        var passwordKey = RandomNumberGenerator.GetBytes(32);
        var vaultKey = RandomNumberGenerator.GetBytes(32);
        var creator = new VaultSecurityService(repository, new Argon2idKeyDerivationService(), realCrypto, new MfaKeyDerivationService(), new RecoveryKeyService());
        var created = await creator.CreateAsync(header, passwordKey, vaultKey);
        var invalidKey = RandomNumberGenerator.GetBytes(31);
        var service = new VaultSecurityService(repository, new Argon2idKeyDerivationService(), new InvalidPlaintextCryptoService(realCrypto, invalidKey), new MfaKeyDerivationService(), new RecoveryKeyService());

        await Assert.ThrowsAsync<VaultFormatException>(() => service.OpenWithRecoveryAsync(header, passwordKey, created.RecoveryKey));

        Assert.True(invalidKey.All(value => value == 0), "The invalid decrypted key must be cleared.");
    }

    private sealed class MemoryRepository : IVaultRepository
    {
        private VaultSecurityMetadata? _metadata;
        public Task CreateAsync(VaultHeader header, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<VaultHeader> ReadHeaderAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateHeaderAsync(VaultHeader header, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<VaultSecurityMetadata?> ReadSecurityMetadataAsync(Guid vaultId, CancellationToken cancellationToken = default) => Task.FromResult(_metadata);
        public Task ReplaceSecurityMetadataAsync(VaultSecurityMetadata metadata, CancellationToken cancellationToken = default) { _metadata = metadata; return Task.CompletedTask; }
        public Task<IReadOnlyList<EncryptedEntry>> ReadEntriesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EncryptedEntry?> ReadEntryAsync(Guid entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntryAsync(EncryptedEntry entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntriesAsync(IReadOnlyList<EncryptedEntry> entries, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> UpdateEntryAsync(EncryptedEntry entry, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> DeleteEntryAsync(Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FakeFactorProvider(string providerId, byte[] secret) : IExternalKeyFactorProvider
    {
        public string ProviderId { get; } = providerId;
        public Task<IReadOnlyList<FidoFactorRecord>> ListFactorsAsync(Guid vaultId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<FidoFactorRecord>>([]);
        public Task<byte[]> GetSecretAsync(Guid vaultId, FidoFactorRecord factor, ReadOnlyMemory<byte> salt, CancellationToken cancellationToken = default) => Task.FromResult(secret.ToArray());
    }

    private sealed class InvalidPlaintextCryptoService(ICryptoService inner, byte[] invalidKey) : ICryptoService
    {
        public CryptoEnvelope Encrypt(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> key, EnvelopeContext context, ReadOnlySpan<byte> additionalAuthenticatedData = default)
            => inner.Encrypt(plaintext, key, context, additionalAuthenticatedData);

        public byte[] Decrypt(CryptoEnvelope envelope, ReadOnlySpan<byte> key, ReadOnlySpan<byte> additionalAuthenticatedData = default)
            => invalidKey;
    }
}
