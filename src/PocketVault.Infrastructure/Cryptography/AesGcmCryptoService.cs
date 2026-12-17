// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;

namespace PocketVault.Infrastructure.Cryptography;

public sealed class AesGcmCryptoService : ICryptoService
{
    public const int KeySize = CryptoSizes.KeySize;
    public const int NonceSize = CryptoSizes.NonceSize;
    public const int TagSize = CryptoSizes.TagSize;

    public CryptoEnvelope Encrypt(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> key, EnvelopeContext context, ReadOnlySpan<byte> additionalAuthenticatedData = default)
    {
        ValidateKey(key);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSize];
        var aad = CryptoEnvelopeCodec.CreateAssociatedData(CryptoEnvelope.CurrentVersion, EncryptionAlgorithm.Aes256Gcm, context, plaintext.Length, additionalAuthenticatedData);

        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, aad);
        return new CryptoEnvelope(CryptoEnvelope.CurrentVersion, EncryptionAlgorithm.Aes256Gcm, context, nonce, ciphertext, tag);
    }

    public byte[] Decrypt(CryptoEnvelope envelope, ReadOnlySpan<byte> key, ReadOnlySpan<byte> additionalAuthenticatedData = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ValidateKey(key);
        CryptoEnvelopeCodec.Validate(envelope);
        var plaintext = new byte[envelope.Ciphertext.Length];
        var aad = CryptoEnvelopeCodec.CreateAssociatedData(envelope.Version, envelope.Algorithm, envelope.Context, envelope.Ciphertext.Length, additionalAuthenticatedData);
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(envelope.Nonce.Span, envelope.Ciphertext.Span, envelope.AuthenticationTag.Span, plaintext, aad);
            return plaintext;
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw new VaultAuthenticationException();
        }
    }

    private static void ValidateKey(ReadOnlySpan<byte> key)
    {
        if (key.Length != KeySize)
            throw new ArgumentException("AES-256-GCM requires a 32-byte key.", nameof(key));
    }
}
