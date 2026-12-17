// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Application.Vaults;

namespace PocketVault.UnitTests;

public sealed class VaultHeaderContextTests
{
    [Fact]
    public void WrappedKeyRejectsEveryChangedCanonicalHeaderField()
    {
        var crypto = new AesGcmCryptoService();
        var key = RandomNumberGenerator.GetBytes(32);
        var vek = RandomNumberGenerator.GetBytes(32);
        var header = Header();
        try
        {
            var context = new EnvelopeContext(EnvelopePurpose.WrappedVaultKey, header.VaultKeyId, header.SchemaVersion, header.VaultId, header.VaultId);
            var envelope = crypto.Encrypt(vek, key, context, VaultHeaderContextCodec.Create(header));
            var alternatives = new[]
            {
                header with { KdfParameters = new KdfParameters(128 * 1024, 3, 4) },
                header with { KdfParameters = new KdfParameters(64 * 1024, 4, 4) },
                header with { KdfParameters = new KdfParameters(64 * 1024, 3, 1) },
                header with { Salt = RandomNumberGenerator.GetBytes(16) },
                header with { VaultId = Guid.NewGuid() }
            };
            foreach (var altered in alternatives)
                Assert.Throws<VaultAuthenticationException>(() => crypto.Decrypt(envelope, key, VaultHeaderContextCodec.Create(altered)));

            var wrongPurpose = new CryptoEnvelope(envelope.Version, envelope.Algorithm, context with { Purpose = EnvelopePurpose.VaultEntry }, envelope.Nonce.ToArray(), envelope.Ciphertext.ToArray(), envelope.AuthenticationTag.ToArray());
            Assert.Throws<VaultAuthenticationException>(() => crypto.Decrypt(wrongPurpose, key, VaultHeaderContextCodec.Create(header)));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(vek);
            CryptographicOperations.ZeroMemory(header.Salt);
        }
    }

    private static VaultHeader Header() => new(CryptoEnvelope.CurrentVersion, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id,
        new KdfParameters(64 * 1024, 3, 4), RandomNumberGenerator.GetBytes(16), Guid.NewGuid(), [1]);
}
