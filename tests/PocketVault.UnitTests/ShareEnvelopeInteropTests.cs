// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using PocketVault.Core.Sharing;
using Xunit;

namespace PocketVault.UnitTests;

/// <summary>Interoperabilidade JS&lt;-&gt;C# da partilha (ADR-0100). O vetor fica em <c>tests/client/fixtures</c>, com chaves e dados
/// exclusivamente sintéticos: a metade <c>jsToCs</c> é produzida pelo JavaScript e aberta aqui; a metade <c>csToJs</c> é produzida
/// aqui (com <c>POCKETVAULT_REGENERATE_SHARING_INTEROP=1</c>) e aberta pelo teste JavaScript.</summary>
public sealed class ShareEnvelopeInteropTests
{
    private static string FixturePath => Path.Combine(NotesEditorTests.RepositoryRoot(), "tests", "client", "fixtures", "sharing-interop-v1.json");

    private static JsonObject Load() => JsonNode.Parse(File.ReadAllText(FixturePath))!.AsObject();

    private static byte[] Hex(JsonNode? node) => Convert.FromHexString(node!.GetValue<string>());

    private static ECDsa SigningPublic(byte[] publicKey) =>
        ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = publicKey[1..33], Y = publicKey[33..65] } });

    private static ShareEnvelope Envelope(JsonObject fixture, string side, Guid share) => new(
        (byte)fixture[side]!["format"]!.GetValue<int>(), share, Guid.Parse(fixture["ids"]!["owner"]!.GetValue<string>()), Guid.Parse(fixture["ids"]!["recipient"]!.GetValue<string>()),
        (ShareItemType)fixture[side]!["itemType"]!.GetValue<int>(), fixture[side]!["itemVersion"]!.GetValue<int>(),
        Hex(fixture[side]!["enc"]), Hex(fixture[side]!["wrappedItemKey"]), Hex(fixture[side]!["nonce"]), Hex(fixture[side]!["payload"]), Hex(fixture[side]!["signature"]),
        fixture[side]!["ownerKeyVersion"]!.GetValue<int>(), fixture[side]!["recipientKeyVersion"]!.GetValue<int>(), fixture[side]!["expiresUnix"]!.GetValue<long>());

    [Fact]
    public void An_envelope_sealed_by_JavaScript_is_opened_by_CSharp_with_the_exact_binary_layout()
    {
        var f = Load();
        var envelope = Envelope(f, "jsToCs", Guid.Parse(f["ids"]!["shareJs"]!.GetValue<string>()));
        Assert.Equal(2, envelope.Format);
        Assert.Equal(65, envelope.Enc.Length);
        Assert.Equal(0x04, envelope.Enc[0]);
        Assert.Equal(32 + 16, envelope.WrappedItemKey.Length);
        Assert.Equal(12, envelope.Nonce.Length);
        Assert.Equal(64, envelope.Signature.Length);
        var plaintext = Encoding.UTF8.GetBytes(f["plaintext"]!.GetValue<string>());
        Assert.Equal(plaintext.Length + 16, envelope.Payload.Length);

        var recipient = (Private: Hex(f["recipient"]!["encapsulationPrivate"]), Public: Hex(f["recipient"]!["encapsulationPublic"]));
        using var ownerKey = SigningPublic(Hex(f["owner"]!["signingPublic"]));
        Assert.True(ShareEnvelopeCodec.VerifySignature(envelope, Hex(f["owner"]!["signingPublic"])));
        Assert.Equal(plaintext, ShareEnvelopeCodec.Open(envelope, envelope.RecipientAccountId, recipient.Private, recipient.Public, ownerKey));

        // Rejeições: conteúdo adulterado, destinatário errado, versão de protocolo incompatível, metadados trocados.
        using var impostor = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        foreach (var bad in new[]
        {
            envelope with { Payload = Flip(envelope.Payload) }, envelope with { WrappedItemKey = Flip(envelope.WrappedItemKey) }, envelope with { Enc = Flip(envelope.Enc, 5) },
            envelope with { Nonce = Flip(envelope.Nonce) }, envelope with { Signature = Flip(envelope.Signature) }, envelope with { Format = 3 }, envelope with { Format = 1 }, envelope with { Format = 0 },
            envelope with { ItemVersion = envelope.ItemVersion + 1 }, envelope with { OwnerKeyVersion = envelope.OwnerKeyVersion + 1 }, envelope with { RecipientKeyVersion = envelope.RecipientKeyVersion + 1 },
            envelope with { ExpiresUnixSeconds = envelope.ExpiresUnixSeconds + 86_400 }, envelope with { ExpiresUnixSeconds = 0 }, envelope with { ItemType = ShareItemType.Note }, envelope with { ShareId = Guid.NewGuid() },
            envelope with { OwnerAccountId = Guid.NewGuid() }
        })
            Assert.ThrowsAny<CryptographicException>(() => ShareEnvelopeCodec.Open(bad, envelope.RecipientAccountId, recipient.Private, recipient.Public, ownerKey));
        Assert.ThrowsAny<CryptographicException>(() => ShareEnvelopeCodec.Open(envelope, Guid.NewGuid(), recipient.Private, recipient.Public, ownerKey));
        Assert.ThrowsAny<CryptographicException>(() => ShareEnvelopeCodec.Open(envelope, envelope.RecipientAccountId, recipient.Private, recipient.Public, impostor));
        var stranger = PocketVault.Core.Cryptography.HpkeP256.GenerateKeyPair();
        Assert.ThrowsAny<CryptographicException>(() => ShareEnvelopeCodec.Open(envelope, envelope.RecipientAccountId, stranger.PrivateKey, stranger.PublicKey, ownerKey));
    }

    [Fact]
    public void An_envelope_sealed_by_CSharp_is_published_for_the_JavaScript_side_to_open()
    {
        var f = Load();
        var owner = Guid.Parse(f["ids"]!["owner"]!.GetValue<string>());
        var recipient = Guid.Parse(f["ids"]!["recipient"]!.GetValue<string>());
        var share = Guid.Parse(f["ids"]!["shareCs"]!.GetValue<string>());
        var plaintext = Encoding.UTF8.GetBytes(f["plaintext"]!.GetValue<string>());
        var privateKey = Hex(f["owner"]!["signingPrivate"]);
        var publicKey = Hex(f["owner"]!["signingPublic"]);
        using var signing = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = privateKey, Q = new ECPoint { X = publicKey[1..33], Y = publicKey[33..65] } });
        var recipientPublic = Hex(f["recipient"]!["encapsulationPublic"]);

        if (Environment.GetEnvironmentVariable("POCKETVAULT_REGENERATE_SHARING_INTEROP") == "1")
        {
            var sealed_ = ShareEnvelopeCodec.Seal(share, owner, recipient, ShareItemType.Credential, 9, plaintext, recipientPublic, signing, 5, 6, DateTimeOffset.FromUnixTimeSeconds(4102444800));
            f["csToJs"] = new JsonObject
            {
                ["format"] = (int)sealed_.Format, ["shareId"] = share.ToString(), ["itemType"] = (int)sealed_.ItemType, ["itemVersion"] = sealed_.ItemVersion, ["ownerKeyVersion"] = sealed_.OwnerKeyVersion, ["recipientKeyVersion"] = sealed_.RecipientKeyVersion, ["expiresUnix"] = sealed_.ExpiresUnixSeconds,
                ["enc"] = Convert.ToHexStringLower(sealed_.Enc), ["wrappedItemKey"] = Convert.ToHexStringLower(sealed_.WrappedItemKey),
                ["nonce"] = Convert.ToHexStringLower(sealed_.Nonce), ["payload"] = Convert.ToHexStringLower(sealed_.Payload), ["signature"] = Convert.ToHexStringLower(sealed_.Signature)
            };
            File.WriteAllText(FixturePath, f.ToJsonString(new() { WriteIndented = true }) + "\n");
        }

        Assert.NotNull(f["csToJs"]);
        var envelope = Envelope(f, "csToJs", share);
        var recipientKeys = (Private: Hex(f["recipient"]!["encapsulationPrivate"]), Public: recipientPublic);
        Assert.Equal(plaintext, ShareEnvelopeCodec.Open(envelope, recipient, recipientKeys.Private, recipientKeys.Public, signing));
    }

    private static byte[] Flip(byte[] value, int index = 0) { var copy = (byte[])value.Clone(); copy[index] ^= 1; return copy; }
}
