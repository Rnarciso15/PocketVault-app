// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Infrastructure.Cryptography;

namespace PocketVault.UnitTests;

public sealed class CryptoEnvelopeTests
{
    private readonly AesGcmCryptoService _crypto = new();
    private static readonly EnvelopeContext Context = new(EnvelopePurpose.VaultEntry, Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid());

    [Fact]
    public void EncryptSerializeDeserializeDecryptRoundTrips()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var plaintext = "synthetic-secret"u8.ToArray();
        try
        {
            var encoded = CryptoEnvelopeCodec.Serialize(_crypto.Encrypt(plaintext, key, Context));
            var decrypted = _crypto.Decrypt(CryptoEnvelopeCodec.Deserialize(encoded, Context.VaultId), key);
            try { Assert.Equal(plaintext, decrypted); }
            finally { CryptographicOperations.ZeroMemory(decrypted); }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    [Fact]
    public void RepeatedEncryptionUsesDifferentNonces()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            var first = _crypto.Encrypt("same"u8, key, Context);
            var second = _crypto.Encrypt("same"u8, key, Context);
            Assert.NotEqual(first.Nonce.ToArray(), second.Nonce.ToArray());
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    [Fact]
    public void TamperedCiphertextIsRejectedWithoutPlaintext()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            var envelope = _crypto.Encrypt("synthetic"u8, key, Context);
            var tamperedCiphertext = envelope.Ciphertext.ToArray();
            tamperedCiphertext[0] ^= 0x01;
            var tampered = new CryptoEnvelope(envelope.Version, envelope.Algorithm, envelope.Context, envelope.Nonce.ToArray(), tamperedCiphertext, envelope.AuthenticationTag.ToArray());
            Assert.Throws<VaultAuthenticationException>(() => _crypto.Decrypt(tampered, key));
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    [Fact]
    public void ChangedAuthenticatedContextIsRejected()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            var original = _crypto.Encrypt("synthetic"u8, key, Context);
            var changed = new CryptoEnvelope(original.Version, original.Algorithm, original.Context with { RecordId = Guid.NewGuid() }, original.Nonce.ToArray(), original.Ciphertext.ToArray(), original.AuthenticationTag.ToArray());
            Assert.Throws<VaultAuthenticationException>(() => _crypto.Decrypt(changed, key));
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    [Fact]
    public void UnknownVersionFailsClosed()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            var original = _crypto.Encrypt("synthetic"u8, key, Context);
            var unknown = new CryptoEnvelope(99, original.Algorithm, original.Context, original.Nonce.ToArray(), original.Ciphertext.ToArray(), original.AuthenticationTag.ToArray());
            Assert.Throws<VaultFormatException>(() => _crypto.Decrypt(unknown, key));
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
}
