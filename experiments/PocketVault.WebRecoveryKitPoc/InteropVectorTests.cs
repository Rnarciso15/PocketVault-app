// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;
using PocketVault.Core.Vaults;

namespace PocketVault.WebRecoveryKitPoc;

/// <summary>
/// Vetores comuns C#↔JS (segredos sintéticos, resultados determinísticos). O C# é a referência: gera/verifica
/// <c>interop/web-kit-interop-v1.json</c> (PV_WRITE_VECTORS=1 reescreve) e verifica a saída do JS em <c>interop/web-kit-interop-js-v1.json</c>.
/// </summary>
public sealed class InteropVectorTests
{
    private static string Dir([CallerFilePath] string file = "") => Path.Combine(Path.GetDirectoryName(file)!, "interop");
    private static byte[] Sha(string label) => SHA256.HashData(Encoding.ASCII.GetBytes(label));
    private static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();

    private static readonly Guid VaultId = Guid.Parse("11111111-2222-4333-8444-555555555555");
    private static readonly Guid VaultKeyId = Guid.Parse("66666666-7777-4888-8999-aaaaaaaaaaaa");
    private static readonly Guid RecoveryId = Guid.Parse("bbbbbbbb-cccc-4ddd-8eee-ffffffffffff");

    private static Dictionary<string, object> Build(out byte[] kitKey, out byte[] scalar, out byte[] publicKey, out byte[] message, out byte[] signature)
    {
        kitKey = Sha("pocketvault synthetic kit key 1");
        var vek = Sha("pocketvault synthetic vault key 1");
        var masterKey = Sha("pocketvault synthetic master key 1");
        var salt = Sha("pocketvault synthetic salt 1")[..16];
        var kitNonce = Sha("pocketvault synthetic nonce kit")[..12];
        var headerNonce = Sha("pocketvault synthetic nonce header")[..12];
        var challengeNonce = Sha("pocketvault synthetic challenge nonce");

        // Descriptor PVKR v1 determinístico (nonce fixo; em produção é aleatório).
        var placeholder = new byte[RecoveryKitCodec.WrappedVaultKeySize];
        var ctx = new RecoveryKitRecord(1, VaultId, VaultKeyId, RecoveryId, 1, placeholder);
        var aad61 = RecoveryKitCodec.CreateAssociatedData(ctx);
        var kitContext = new EnvelopeContext(EnvelopePurpose.VaultRecoveryKitWrappedKey, VaultKeyId, VaultEnvelopeBinding.Version, RecoveryId, VaultId);
        var kitEnvelope = Seal(kitKey, kitNonce, vek, kitContext, aad61);
        var descriptor = RecoveryKitCodec.Serialize(ctx with { WrappedVaultKey = CryptoEnvelopeCodec.Serialize(kitEnvelope) });

        // Cabeçalho Web (formato 2, schema 1) com a VEK embrulhada pela chave-mestra (a derivação Argon2id tem vetores próprios no BrowserCore).
        var header = new VaultHeader(2, 1, VaultId, KdfAlgorithm.Argon2id, new KdfParameters(256 * 1024, 3, 4), salt, VaultKeyId, [0]);
        var pvhc = VaultHeaderContextCodec.Create(header);
        var headerContext = new EnvelopeContext(EnvelopePurpose.WrappedVaultKey, VaultKeyId, VaultEnvelopeBinding.Version, VaultId, VaultId);
        var wrapped = CryptoEnvelopeCodec.Serialize(Seal(masterKey, headerNonce, vek, headerContext, pvhc));
        var dto = new HeaderDto(1, 2, 1, VaultId, 1, 256 * 1024, 3, 4, salt, VaultKeyId, wrapped);

        scalar = KitProof.DeriveScalar(kitKey, VaultId, RecoveryId);
        publicKey = KitProof.PublicKey(kitKey, VaultId, RecoveryId);
        var newKit = new KitMaterial(2, Guid.Parse("cccccccc-dddd-4eee-8fff-000000000000"), descriptor, publicKey);
        var headerHash = KitProof.HeaderHash(dto);
        var kitHash = KitProof.KitHash(newKit);
        message = KitProof.Message(ProofAction.RecoverHeader, challengeNonce, VaultId, 0, RecoveryId, 1, headerHash, kitHash);
        using var key = KitProof.SigningKey(kitKey, VaultId, RecoveryId);
        signature = KitProof.Sign(key, message);

        return new Dictionary<string, object>
        {
            ["description"] = "Vetores sintéticos ADR-0103 (proposta). C# é a referência; ver InteropVectorTests.cs",
            ["vaultId"] = VaultId.ToString(), ["vaultKeyId"] = VaultKeyId.ToString(), ["recoveryId"] = RecoveryId.ToString(),
            ["kitKey"] = Hex(kitKey), ["code"] = RecoveryKitKeyCodec.Format(kitKey), ["vek"] = Hex(vek),
            ["masterKey"] = Hex(masterKey), ["salt"] = Hex(salt), ["kitNonce"] = Hex(kitNonce), ["headerNonce"] = Hex(headerNonce),
            ["pvkrAad"] = Hex(aad61), ["descriptor"] = Hex(descriptor),
            ["pvhc"] = Hex(pvhc), ["wrappedVaultKey"] = Hex(wrapped),
            ["proofScalar"] = Hex(scalar), ["proofPublicKey"] = Hex(publicKey),
            ["challengeNonce"] = Hex(challengeNonce), ["headerHash"] = Hex(headerHash), ["kitHash"] = Hex(kitHash),
            ["proofMessage"] = Hex(message), ["csharpSignature"] = Hex(signature),
            ["hkdfRfc5869Case1"] = "3cb25f25faacd57a90434f64d0362f2a2d2d0a90cf1a5a4c5db02d56ecc4c5bf34007208d5b887185865",
        };
    }

    private static CryptoEnvelope Seal(byte[] key, byte[] nonce, byte[] plaintext, EnvelopeContext context, byte[] extraAad)
    {
        var aad = CryptoEnvelopeCodec.CreateAssociatedData(CryptoEnvelope.CurrentVersion, EncryptionAlgorithm.Aes256Gcm, context, plaintext.Length, extraAad);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, aad);
        return new CryptoEnvelope(CryptoEnvelope.CurrentVersion, EncryptionAlgorithm.Aes256Gcm, context, nonce, ciphertext, tag);
    }

    [Fact]
    public void TheCommittedVectorsMatchWhatTheCSharpReferenceProduces()
    {
        var vectors = Build(out _, out _, out _, out _, out _);
        var path = Path.Combine(Dir(), "web-kit-interop-v1.json");
        // A assinatura ECDSA é aleatória: só os campos determinísticos são comparados; a assinatura guardada tem de verificar.
        var current = vectors.Where(kv => kv.Key != "csharpSignature").ToDictionary(kv => kv.Key, kv => kv.Value);
        if (Environment.GetEnvironmentVariable("PV_WRITE_VECTORS") == "1")
        {
            Directory.CreateDirectory(Dir());
            File.WriteAllText(path, JsonSerializer.Serialize(vectors, new JsonSerializerOptions { WriteIndented = true }) + "\n");
        }
        var stored = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
        foreach (var (k, v) in current) Assert.Equal((string)v, stored[k]);
        Assert.True(KitProof.Verify(Convert.FromHexString(stored["proofPublicKey"]), Convert.FromHexString(stored["proofMessage"]), Convert.FromHexString(stored["csharpSignature"])));
    }

    [Fact]
    public void TheVectorsRoundTripInCSharpTooSoTheyAreSelfConsistent()
    {
        Build(out var kitKey, out var scalar, out var publicKey, out _, out _);
        var v = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Dir(), "web-kit-interop-v1.json")))!;
        var header = new VaultHeader(2, 1, VaultId, KdfAlgorithm.Argon2id, new KdfParameters(256 * 1024, 3, 4), Convert.FromHexString(v["salt"]), VaultKeyId, [0]);
        var crypto = new PocketVault.Infrastructure.Cryptography.AesGcmCryptoService();
        // O descriptor determinístico abre com o código do kit (parse do texto) e devolve a VEK.
        var parsed = new byte[32];
        Assert.True(RecoveryKitKeyCodec.TryParse(v["code"], parsed));
        var kit = RecoveryKitCodec.Deserialize(Convert.FromHexString(v["descriptor"]));
        using var vek = new PocketVault.Infrastructure.Cryptography.RecoveryKitCryptography(crypto).Unwrap(header, kit, parsed);
        Assert.Equal(v["vek"], Hex(vek.Span.ToArray()));
        // E o embrulho do cabeçalho (JS usa o AAD PVHC do BrowserCore) abre com a chave-mestra.
        var env = CryptoEnvelopeCodec.Deserialize(Convert.FromHexString(v["wrappedVaultKey"]), VaultId);
        Assert.Equal(v["vek"], Hex(crypto.Decrypt(env, Convert.FromHexString(v["masterKey"]), VaultHeaderContextCodec.Create(header))));
        Assert.Equal(v["proofPublicKey"], Hex(publicKey));
        Assert.NotEqual(Hex(kitKey), Hex(scalar));
    }

    [Fact]
    public void WhatTheJavaScriptSideProducedVerifiesInCSharp()
    {
        var path = Path.Combine(Dir(), "web-kit-interop-js-v1.json");
        Assert.True(File.Exists(path), "Executar primeiro: node --test experiments/PocketVault.WebRecoveryKitPoc/js/interop.test.mjs");
        var js = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
        var v = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Dir(), "web-kit-interop-v1.json")))!;
        // A assinatura feita pelo WebCrypto (P1363) verifica no .NET sobre a mesma mensagem canónica.
        Assert.True(KitProof.Verify(Convert.FromHexString(v["proofPublicKey"]), Convert.FromHexString(v["proofMessage"]), Convert.FromHexString(js["jsSignature"])));
        // E o descriptor/cabeçalho construídos em JS são byte a byte iguais aos do C#.
        Assert.Equal(v["descriptor"], js["jsDescriptor"]);
        Assert.Equal(v["wrappedVaultKey"], js["jsWrappedVaultKey"]);
        Assert.Equal(v["proofPublicKey"], js["jsProofPublicKey"]);
    }
}
