// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using PocketVault.Core.Sharing;
using Xunit;

namespace PocketVault.UnitTests;

/// <summary>Interoperabilidade JS&lt;-&gt;C# da identidade de partilha (ADR-0100): impressão digital, código de contacto, número de segurança,
/// auto-certificação e o blob das privadas cifrado com a chave derivada do cofre. Chaves exclusivamente sintéticas.</summary>
public sealed class SharingIdentityInteropTests
{
    private static string FixturePath => Path.Combine(NotesEditorTests.RepositoryRoot(), "tests", "client", "fixtures", "sharing-identity-interop-v1.json");
    private static JsonObject Load() => JsonNode.Parse(File.ReadAllText(FixturePath))!.AsObject();
    private static byte[] Hex(JsonNode? node) => Convert.FromHexString(node!.GetValue<string>());

    private static SharingPublicIdentity Public(JsonNode node) => new(Guid.Parse(node["accountId"]!.GetValue<string>()), node["keyVersion"]!.GetValue<int>(),
        Hex(node["signingPublic"]), Hex(node["encapsulationPublic"]), Hex(node["selfSignature"]));

    [Fact]
    public void Fingerprint_contact_code_safety_number_and_self_certification_match_the_JavaScript_values()
    {
        var f = Load();
        var a = Public(f["a"]!); var b = Public(f["b"]!);
        Assert.True(SharingIdentityCodec.VerifySelfCertification(a));
        Assert.True(SharingIdentityCodec.VerifySelfCertification(b));
        Assert.Equal(Hex(f["expected"]!["fingerprintA"]), SharingIdentityCodec.Fingerprint(a));
        Assert.Equal(f["expected"]!["contactCodeA"]!.GetValue<string>(), SharingIdentityCodec.ContactCode(a));
        Assert.Equal(f["expected"]!["safetyNumberAB"]!.GetValue<string>(), SharingIdentityCodec.SafetyNumber(a, b));
        Assert.Equal(f["expected"]!["safetyNumberBA"]!.GetValue<string>(), SharingIdentityCodec.SafetyNumber(b, a));
        Assert.True(SharingIdentityCodec.ContactCodeMatches(f["expected"]!["contactCodeA"]!.GetValue<string>(), a));
        Assert.False(SharingIdentityCodec.ContactCodeMatches(f["expected"]!["contactCodeA"]!.GetValue<string>(), b));
        // Qualquer alteração à identidade pública invalida a auto-certificação.
        var tampered = a with { KeyVersion = a.KeyVersion + 1 };
        Assert.False(SharingIdentityCodec.VerifySelfCertification(tampered));
        Assert.False(SharingIdentityCodec.VerifySelfCertification(a with { EncapsulationPublicKey = b.EncapsulationPublicKey }));
    }

    [Fact]
    public void A_blob_wrapped_by_JavaScript_is_recovered_by_CSharp_and_never_by_another_vault_or_account()
    {
        var f = Load();
        var published = Public(f["a"]!);
        var wrapKey = SharingIdentityCodec.DeriveWrapKey(Hex(f["vaultKey"]), published.AccountId);
        var blob = Hex(f["jsToCs"]!["wrappedA"]);
        Assert.Equal(92, blob.Length);
        using var recovered = SharingIdentityCodec.Unwrap(blob, wrapKey, published);
        Assert.Equal(Hex(f["a"]!["signingPrivate"]), recovered.SigningPrivateKey);
        Assert.Equal(Hex(f["a"]!["encapsulationPrivate"]), recovered.EncapsulationPrivateKey);

        Assert.Throws<SharingIdentityException>(() => SharingIdentityCodec.Unwrap(blob, SharingIdentityCodec.DeriveWrapKey(RandomNumberGenerator.GetBytes(32), published.AccountId), published));
        Assert.Throws<SharingIdentityException>(() => SharingIdentityCodec.Unwrap(blob, SharingIdentityCodec.DeriveWrapKey(Hex(f["vaultKey"]), Guid.NewGuid()), published));
        Assert.Throws<SharingIdentityException>(() => SharingIdentityCodec.Unwrap(blob, wrapKey, published with { KeyVersion = published.KeyVersion + 1 }));
        var flipped = blob.ToArray(); flipped[20] ^= 1;
        Assert.Throws<SharingIdentityException>(() => SharingIdentityCodec.Unwrap(flipped, wrapKey, published));
        Assert.Throws<SharingIdentityException>(() => SharingIdentityCodec.Unwrap(blob[..91], wrapKey, published));
        // Privadas que não correspondem às públicas publicadas são recusadas mesmo com uma chave de embrulho válida.
        using var other = SharingIdentityCodec.Generate(published.AccountId, published.KeyVersion);
        var forged = SharingIdentityCodec.Wrap(other, wrapKey);
        Assert.Throws<SharingIdentityException>(() => SharingIdentityCodec.Unwrap(forged, wrapKey, published));
    }

    [Fact]
    public void A_blob_wrapped_by_CSharp_is_published_for_the_JavaScript_side_to_recover()
    {
        var f = Load();
        var published = Public(f["a"]!);
        var wrapKey = SharingIdentityCodec.DeriveWrapKey(Hex(f["vaultKey"]), published.AccountId);
        using var identity = new SharingIdentityKeys(published.AccountId, published.KeyVersion, Hex(f["a"]!["signingPrivate"]), published.SigningPublicKey,
            Hex(f["a"]!["encapsulationPrivate"]), published.EncapsulationPublicKey, published.SelfSignature);
        if (Environment.GetEnvironmentVariable("POCKETVAULT_REGENERATE_SHARING_INTEROP") == "1")
        {
            f["csToJs"] = new JsonObject { ["wrappedA"] = Convert.ToHexStringLower(SharingIdentityCodec.Wrap(identity, wrapKey)) };
            File.WriteAllText(FixturePath, f.ToJsonString(new() { WriteIndented = true }) + "\n");
        }
        var csBlob = f["csToJs"] is JsonObject published2 ? Hex(published2["wrappedA"]) : null;
        Assert.NotNull(csBlob);
        using var again = SharingIdentityCodec.Unwrap(csBlob, wrapKey, published);
        Assert.Equal(identity.SigningPrivateKey, again.SigningPrivateKey);
    }

    [Fact]
    public void Generated_identities_certify_themselves_and_round_trip_through_the_wrapping()
    {
        var account = Guid.NewGuid();
        using var identity = SharingIdentityCodec.Generate(account, 2);
        var published = identity.ToPublic();
        Assert.True(SharingIdentityCodec.VerifySelfCertification(published));
        var vek = RandomNumberGenerator.GetBytes(32);
        var wrapKey = SharingIdentityCodec.DeriveWrapKey(vek, account);
        using var back = SharingIdentityCodec.Unwrap(SharingIdentityCodec.Wrap(identity, wrapKey), wrapKey, published);
        Assert.Equal(identity.EncapsulationPrivateKey, back.EncapsulationPrivateKey);
        Assert.True(SharingIdentityCodec.TryParseContactCode(SharingIdentityCodec.ContactCode(published), out var parsed, out _));
        Assert.Equal(account, parsed);
        Assert.False(SharingIdentityCodec.TryParseContactCode("pv1.nonsense", out _, out _));
        var copy = identity.EncapsulationPrivateKey.ToArray();
        identity.Dispose();
        Assert.All(identity.SigningPrivateKey, b => Assert.Equal(0, b));
        Assert.NotEqual(copy, identity.EncapsulationPrivateKey);
    }
}
