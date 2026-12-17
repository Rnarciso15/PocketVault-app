// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Infrastructure.Cryptography;

namespace PocketVault.UnitTests;

/// <summary>Fronteiras exatas do envelope, escritas para matar os mutantes sobreviventes do Stryker (Fase I, 2026-12-16).</summary>
public sealed class CryptoEnvelopeBoundaryTests
{
    private const int Maximum = 1024 * 1024;
    private static readonly Guid VaultId = Guid.NewGuid();
    private static EnvelopeContext Context(Guid? key = null, Guid? vault = null) => new(EnvelopePurpose.VaultEntry, key ?? Guid.NewGuid(), 1, Guid.NewGuid(), vault ?? VaultId);
    private static CryptoEnvelope Envelope(int ciphertext, EnvelopeContext context, int nonce = CryptoSizes.NonceSize, int tag = CryptoSizes.TagSize) =>
        new(CryptoEnvelope.CurrentVersion, EncryptionAlgorithm.Aes256Gcm, context, new byte[nonce], new byte[ciphertext], new byte[tag]);

    [Fact]
    public void Ciphertext_of_exactly_the_maximum_size_is_accepted_and_one_more_byte_is_refused()
    {
        var atLimit = CryptoEnvelopeCodec.Serialize(Envelope(Maximum, Context()));
        Assert.Equal(Maximum, CryptoEnvelopeCodec.Deserialize(atLimit, VaultId).Ciphertext.Length);
        Assert.Throws<VaultFormatException>(() => CryptoEnvelopeCodec.Serialize(Envelope(Maximum + 1, Context())));
        Assert.Throws<ArgumentOutOfRangeException>(() => CryptoEnvelopeCodec.CreateAssociatedData(CryptoEnvelope.CurrentVersion, EncryptionAlgorithm.Aes256Gcm, Context(), Maximum + 1));
        Assert.Equal(66, CryptoEnvelopeCodec.CreateAssociatedData(CryptoEnvelope.CurrentVersion, EncryptionAlgorithm.Aes256Gcm, Context(), Maximum).Length);
    }

    [Fact]
    public void Deserialize_refuses_an_encoded_length_above_the_maximum_even_when_the_buffer_matches()
    {
        var encoded = CryptoEnvelopeCodec.Serialize(Envelope(16, Context()));
        var oversized = new byte[encoded.Length - 16 + Maximum + 1];
        encoded.AsSpan(0, encoded.Length - 16 - 16).CopyTo(oversized);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(oversized.AsSpan(46, 4), Maximum + 1);
        Assert.Throws<VaultFormatException>(() => CryptoEnvelopeCodec.Deserialize(oversized, VaultId));
    }

    [Fact]
    public void An_empty_vault_id_or_an_empty_key_id_is_refused_each_on_its_own()
    {
        Assert.Throws<VaultFormatException>(() => CryptoEnvelopeCodec.Validate(Envelope(1, Context(vault: Guid.Empty))));
        Assert.Throws<VaultFormatException>(() => CryptoEnvelopeCodec.Validate(Envelope(1, Context(key: Guid.Empty))));
        CryptoEnvelopeCodec.Validate(Envelope(1, Context()));
    }

    [Theory]
    [InlineData(11, 16)]
    [InlineData(13, 16)]
    [InlineData(12, 15)]
    [InlineData(12, 17)]
    [InlineData(0, 16)]
    [InlineData(12, 0)]
    public void A_wrong_nonce_or_tag_length_is_refused_even_when_the_other_is_correct(int nonce, int tag) =>
        Assert.Throws<VaultFormatException>(() => CryptoEnvelopeCodec.Validate(Envelope(1, Context(), nonce, tag)));

    [Fact]
    public void Serialized_layout_places_every_field_at_its_documented_offset()
    {
        var context = Context();
        var envelope = Envelope(5, context);
        var encoded = CryptoEnvelopeCodec.Serialize(envelope);
        Assert.Equal(66 + CryptoSizes.NonceSize + 5 + CryptoSizes.TagSize, encoded.Length);
        Assert.Equal("PVLT"u8.ToArray(), encoded[..4]);
        Assert.Equal(context.KeyId, new Guid(encoded.AsSpan(8, 16), bigEndian: true));
        Assert.Equal(context.RecordId, new Guid(encoded.AsSpan(28, 16), bigEndian: true));
        Assert.Equal(context.VaultId, new Guid(encoded.AsSpan(50, 16), bigEndian: true));
        Assert.Equal(CryptoSizes.NonceSize, encoded[44]);
        Assert.Equal(CryptoSizes.TagSize, encoded[45]);
        Assert.Equal(5u, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(encoded.AsSpan(46, 4)));
    }

    [Fact]
    public void Unsupported_version_algorithm_or_purpose_is_refused_by_validate()
    {
        var good = Envelope(1, Context());
        CryptoEnvelopeCodec.Validate(good);
        Assert.Throws<VaultFormatException>(() => CryptoEnvelopeCodec.Validate(new CryptoEnvelope((byte)(CryptoEnvelope.CurrentVersion + 1), good.Algorithm, good.Context, good.Nonce.ToArray(), good.Ciphertext.ToArray(), good.AuthenticationTag.ToArray())));
        Assert.Throws<VaultFormatException>(() => CryptoEnvelopeCodec.Validate(new CryptoEnvelope(CryptoEnvelope.CurrentVersion, (EncryptionAlgorithm)200, good.Context, good.Nonce.ToArray(), good.Ciphertext.ToArray(), good.AuthenticationTag.ToArray())));
        Assert.Throws<VaultFormatException>(() => CryptoEnvelopeCodec.Validate(new CryptoEnvelope(CryptoEnvelope.CurrentVersion, good.Algorithm, good.Context with { Purpose = (EnvelopePurpose)250 }, good.Nonce.ToArray(), good.Ciphertext.ToArray(), good.AuthenticationTag.ToArray())));
    }
}
