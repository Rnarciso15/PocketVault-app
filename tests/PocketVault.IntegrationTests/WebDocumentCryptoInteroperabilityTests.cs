// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;

namespace PocketVault.IntegrationTests;

/// <summary>
/// The same frozen document header and chunk envelopes <c>document-encryption-test.mjs</c> decrypts
/// with the browser's own document-encryption.js, decrypted here through the real Desktop primitives
/// (<see cref="PvDocFormat"/>'s own building blocks and <see cref="AesGcmCryptoService"/>) instead —
/// the same "frozen vector, both sides" pattern as <see cref="WebVaultNoteCryptoInteroperabilityTests"/>.
/// Neither side calls the other; what ties them together is this one hard-coded set of bytes.
/// </summary>
public sealed class WebDocumentCryptoInteroperabilityTests
{
    private static readonly byte[] VaultKey = Convert.FromHexString("202122232425262728292A2B2C2D2E2F303132333435363738393A3B3C3D3E3F");
    private static readonly Guid VaultId = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
    private static readonly Guid DocumentId = Guid.Parse("b1c2d3e4-f506-1728-394a-5b6c7d8e9f01");
    private static readonly Guid ContentId = Guid.Parse("c1d2e3f4-0516-2738-495a-6b7c8d9ea1b2");
    private static readonly byte[] ContentKeySalt = Convert.FromHexString("101112131415161718191a1b1c1d1e1f202122232425262728292a2b2c2d2eff");

    private static readonly byte[] HeaderEnvelope = Convert.FromBase64String(
        "UFZMVAIKAQDB0uP0BRYnOElaa3yNnqGyAAAAAcHS4/QFFic4SVprfI2eobIMEAAAAHAAESIzRFVmd4iZqrvM3e7/qrvM3e7/ABEiM0RVphNiSaJjhfpkHidyvm6unMLuFbKaQxpuQmotvCQt5DNv2ZMufFUcsrzyBl5wxGdXMB41VgucwbxZX13YrGWwLtGKe4+AZWAdE1WiNjmKwd2Azv/UbyYoHKyRAJhdXPAjkWLTjKgv5kcE53L14VPoplV9n07G0TQiT5rktvDiOlk=");
    private static readonly byte[] ChunkEnvelope = Convert.FromBase64String(
        "UFZMVAILAQDB0uP0BRYnOElaa3yNnqGyAAAAAcHS4/QFFic4SVprfI2eobIMEAAAADQAESIzRFVmd4iZqrvM3e7/ECAwQFBgcICQoLDAJ8vdQ93/tgUARmrcr0XBD+dcVQDXQctOhF9bSak3VNiluGCcGncSPGmKk+80PGvpnhoyheJquHirSwFhUb3PbFTJwZM=");
    private static readonly byte[] ChunkPlaintext = System.Text.Encoding.UTF8.GetBytes("PocketVault synthetic document chunk 0 — café €");

    private readonly ICryptoService _crypto = new AesGcmCryptoService();

    [Fact]
    public void DesktopDecryptsTheFrozenHeaderEnvelope()
    {
        var envelope = CryptoEnvelopeCodec.Deserialize(HeaderEnvelope, VaultId);
        var aad = PvDocFormat.HeaderAssociatedData(VaultId, DocumentId, ContentId);
        var plaintext = _crypto.Decrypt(envelope, VaultKey, aad);
        try
        {
            Assert.Equal(112, plaintext.Length);
            Assert.Equal(DocumentId, new Guid(plaintext.AsSpan(0, 16), bigEndian: true));
            Assert.Equal(ContentId, new Guid(plaintext.AsSpan(16, 16), bigEndian: true));
            Assert.Equal(1, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(plaintext.AsSpan(32, 4)));
            Assert.Equal(1024 * 1024, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(plaintext.AsSpan(36, 4)));
            Assert.Equal(ChunkPlaintext.Length, System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian(plaintext.AsSpan(40, 8)));
            Assert.Equal(SHA256.HashData(ChunkPlaintext), plaintext.AsSpan(48, 32).ToArray());
            Assert.Equal(ContentKeySalt, plaintext.AsSpan(80, 32).ToArray());
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    [Fact]
    public void DesktopDecryptsTheFrozenChunkEnvelopeWithTheDerivedContentKey()
    {
        var contentKey = PvDocFormat.DeriveContentKey(VaultKey, VaultId, DocumentId, ContentId, ContentKeySalt);
        try
        {
            var envelope = CryptoEnvelopeCodec.Deserialize(ChunkEnvelope, VaultId);
            var aad = PvDocFormat.ChunkAssociatedData(VaultId, DocumentId, ContentId, 0, 1, ChunkPlaintext.Length);
            var plaintext = _crypto.Decrypt(envelope, contentKey, aad);
            try { Assert.Equal(ChunkPlaintext, plaintext); }
            finally { CryptographicOperations.ZeroMemory(plaintext); }
        }
        finally { CryptographicOperations.ZeroMemory(contentKey); }
    }

    [Fact]
    public void TheWrongChunkAssociatedDataIsRejected()
    {
        var contentKey = PvDocFormat.DeriveContentKey(VaultKey, VaultId, DocumentId, ContentId, ContentKeySalt);
        try
        {
            var envelope = CryptoEnvelopeCodec.Deserialize(ChunkEnvelope, VaultId);
            // The index the browser test also proves matters: a different one is a different AAD.
            var wrongAad = PvDocFormat.ChunkAssociatedData(VaultId, DocumentId, ContentId, 1, 1, ChunkPlaintext.Length);
            Assert.Throws<VaultAuthenticationException>(() => _crypto.Decrypt(envelope, contentKey, wrongAad));
        }
        finally { CryptographicOperations.ZeroMemory(contentKey); }
    }
}
