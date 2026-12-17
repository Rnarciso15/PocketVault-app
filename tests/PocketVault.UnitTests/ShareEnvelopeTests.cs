// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Sharing;
using Xunit;

namespace PocketVault.UnitTests;

public sealed class ShareEnvelopeTests
{
    private readonly Guid _share = Guid.NewGuid(), _owner = Guid.NewGuid(), _recipient = Guid.NewGuid();
    private readonly ECDsa _signing = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly (byte[] Private, byte[] Public) _recipientKeys = HpkeP256.GenerateKeyPair();
    private static readonly byte[] Content = "synthetic credential payload"u8.ToArray();

    private ShareEnvelope Seal() => ShareEnvelopeCodec.Seal(_share, _owner, _recipient, ShareItemType.Credential, 1, Content, _recipientKeys.Public, _signing);

    [Fact]
    public void The_recipient_opens_what_the_owner_sealed_and_the_server_sees_no_plaintext()
    {
        var envelope = Seal();
        Assert.Equal(Content, ShareEnvelopeCodec.Open(envelope, _recipient, _recipientKeys.Private, _recipientKeys.Public, _signing));
        Assert.False(envelope.Payload.AsSpan().IndexOf(Content) >= 0);
    }

    [Fact]
    public void A_different_recipient_account_or_key_cannot_open()
    {
        var envelope = Seal();
        Assert.ThrowsAny<CryptographicException>(() => ShareEnvelopeCodec.Open(envelope, Guid.NewGuid(), _recipientKeys.Private, _recipientKeys.Public, _signing));
        var other = HpkeP256.GenerateKeyPair();
        Assert.ThrowsAny<CryptographicException>(() => ShareEnvelopeCodec.Open(envelope, _recipient, other.PrivateKey, other.PublicKey, _signing));
    }

    [Fact]
    public void A_forged_or_replaced_sender_key_is_rejected()
    {
        var envelope = Seal();
        using var impostor = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.ThrowsAny<CryptographicException>(() => ShareEnvelopeCodec.Open(envelope, _recipient, _recipientKeys.Private, _recipientKeys.Public, impostor));
    }

    [Fact]
    public void Tampering_with_any_bound_field_invalidates_the_envelope()
    {
        var e = Seal();
        foreach (var tampered in new[]
        {
            e with { ShareId = Guid.NewGuid() }, e with { OwnerAccountId = Guid.NewGuid() }, e with { ItemVersion = 2 },
            e with { ItemType = ShareItemType.Note }, e with { Payload = Flip(e.Payload) }, e with { WrappedItemKey = Flip(e.WrappedItemKey) },
            e with { Nonce = Flip(e.Nonce) }, e with { Enc = Flip(e.Enc) }, e with { OwnerKeyVersion = 2 }, e with { RecipientKeyVersion = 2 },
            e with { ExpiresUnixSeconds = e.ExpiresUnixSeconds + 3600 }, e with { Format = 1 }
        })
            Assert.ThrowsAny<Exception>(() => ShareEnvelopeCodec.Open(tampered, _recipient, _recipientKeys.Private, _recipientKeys.Public, _signing));
    }

    [Fact]
    public void Every_share_uses_a_new_item_key_and_nonce()
    {
        var first = Seal(); var second = Seal();
        Assert.NotEqual(first.Nonce, second.Nonce);
        Assert.NotEqual(first.Payload, second.Payload);
    }

    [Fact]
    public void Self_sharing_and_empty_identifiers_are_refused()
    {
        Assert.Throws<ArgumentException>(() => ShareEnvelopeCodec.Seal(_share, _owner, _owner, ShareItemType.Note, 1, Content, _recipientKeys.Public, _signing));
        Assert.Throws<ArgumentException>(() => ShareEnvelopeCodec.Seal(Guid.Empty, _owner, _recipient, ShareItemType.Note, 1, Content, _recipientKeys.Public, _signing));
    }

    private static byte[] Flip(byte[] value) { var copy = (byte[])value.Clone(); copy[^1] ^= 1; return copy; }

    [Fact]
    public void The_signed_expiry_is_enforced_and_cannot_be_extended_by_the_server()
    {
        var now = DateTimeOffset.UtcNow;
        var e = ShareEnvelopeCodec.Seal(_share, _owner, _recipient, ShareItemType.Credential, 1, Content, _recipientKeys.Public, _signing, 3, 4, now.AddHours(1));
        Assert.Equal(3, e.OwnerKeyVersion);
        Assert.Equal(4, e.RecipientKeyVersion);
        Assert.Equal(Content, ShareEnvelopeCodec.Open(e, _recipient, _recipientKeys.Private, _recipientKeys.Public, _signing, now));
        Assert.ThrowsAny<CryptographicException>(() => ShareEnvelopeCodec.Open(e, _recipient, _recipientKeys.Private, _recipientKeys.Public, _signing, now.AddHours(2)));
        // Um servidor que prolongue a expiração invalida a assinatura (e o AAD), mesmo com o relógio ainda dentro do prazo.
        var extended = e with { ExpiresUnixSeconds = e.ExpiresUnixSeconds + 86_400 };
        Assert.ThrowsAny<CryptographicException>(() => ShareEnvelopeCodec.Open(extended, _recipient, _recipientKeys.Private, _recipientKeys.Public, _signing, now.AddHours(2)));
        Assert.False(ShareEnvelopeCodec.VerifySignature(extended, _signing.ExportParameters(false) is var p ? [0x04, .. p.Q.X!, .. p.Q.Y!] : []));
    }

    [Fact]
    public void The_envelope_signature_is_domain_separated_from_the_identity_self_certification()
    {
        var e = Seal();
        // Uma assinatura da envolvente nunca valida como auto-certificação da identidade (etiquetas diferentes) e vice-versa.
        var selfSigned = PocketVault.Web.Application.Sharing.SharingService.SelfSignedBytes(_owner, [], [], 1);
        Assert.False(_signing.VerifyData(selfSigned, e.Signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    }
}
