// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;

namespace PocketVault.UnitTests;

public sealed class RecoveryKitCryptographyTests
{
    private readonly RecoveryKitCryptography _service = new(new AesGcmCryptoService());

    [Fact]
    public void WrapAndUnwrapPreserveVaultKeyAndAuthenticateGeneration()
    {
        var (header, recoveryKey, vaultKey) = NewInput();
        try
        {
            var record = _service.Wrap(header, Guid.NewGuid(), 1, recoveryKey, vaultKey);
            var envelope = CryptoEnvelopeCodec.Deserialize(record.WrappedVaultKey, header.VaultId);
            Assert.Equal(EnvelopePurpose.VaultRecoveryKitWrappedKey, envelope.Context.Purpose);
            Assert.Equal(record.RecoveryId, envelope.Context.RecordId);
            using var recovered = _service.Unwrap(header, record, recoveryKey);

            Assert.Equal(vaultKey, recovered.Span.ToArray());
            Assert.Equal(126, record.WrappedVaultKey.Length);
            var wrongGeneration = record with { Generation = 2 };
            Assert.Throws<VaultAuthenticationException>(() => _service.Unwrap(header, wrongGeneration, recoveryKey));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(recoveryKey);
            CryptographicOperations.ZeroMemory(vaultKey);
        }
    }

    [Fact]
    public void WrongKeyCiphertextAndInconsistentContextAreRejected()
    {
        var (header, recoveryKey, vaultKey) = NewInput();
        var wrongKey = RandomNumberGenerator.GetBytes(32);
        try
        {
            var record = _service.Wrap(header, Guid.NewGuid(), 1, recoveryKey, vaultKey);
            Assert.Throws<VaultAuthenticationException>(() => _service.Unwrap(header, record, wrongKey));

            var altered = record.WrappedVaultKey.ToArray();
            altered[78] ^= 1;
            Assert.Throws<VaultAuthenticationException>(() => _service.Unwrap(header, record with { WrappedVaultKey = altered }, recoveryKey));
            Assert.Throws<VaultFormatException>(() => _service.Unwrap(header, record with { RecoveryId = Guid.NewGuid() }, recoveryKey));
            Assert.Throws<VaultFormatException>(() => _service.Unwrap(header with { VaultId = Guid.NewGuid() }, record, recoveryKey));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(recoveryKey);
            CryptographicOperations.ZeroMemory(wrongKey);
            CryptographicOperations.ZeroMemory(vaultKey);
        }
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(9223372036854775808UL)]
    public void RejectsGenerationOutsideSignedStorageRange(ulong generation)
    {
        var (header, recoveryKey, vaultKey) = NewInput();
        try
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _service.Wrap(header, Guid.NewGuid(), generation, recoveryKey, vaultKey));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(recoveryKey);
            CryptographicOperations.ZeroMemory(vaultKey);
        }
    }

    private static (VaultHeader Header, byte[] RecoveryKey, byte[] VaultKey) NewInput()
    {
        var header = new VaultHeader(CryptoEnvelope.CurrentVersion, 2, Guid.NewGuid(), KdfAlgorithm.Argon2id,
            KdfParameters.Recommended, RandomNumberGenerator.GetBytes(16), Guid.NewGuid(), [1]);
        return (header, RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(32));
    }
}
