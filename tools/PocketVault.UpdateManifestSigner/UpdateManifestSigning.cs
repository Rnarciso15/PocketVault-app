// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Infrastructure.Updates;

namespace PocketVault.UpdateManifestSigner;

public static class UpdateManifestSigning
{
    private static readonly PbeParameters KeyEncryption = new(PbeEncryptionAlgorithm.Aes256Cbc,
        HashAlgorithmName.SHA256, 600_000);

    public static (byte[] EncryptedPrivateKey, byte[] PublicKey, string KeyId) CreateKeyPair(ReadOnlySpan<char> passphrase)
    {
        if (passphrase.Length < 16) throw new ArgumentException("A frase secreta deve ter pelo menos 16 caracteres.", nameof(passphrase));
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = key.ExportSubjectPublicKeyInfo();
        var privateKey = key.ExportEncryptedPkcs8PrivateKey(passphrase, KeyEncryption);
        return (privateKey, publicKey, ComputeKeyId(publicKey));
    }

    public static byte[] Sign(ReadOnlySpan<byte> manifest, ReadOnlySpan<byte> encryptedPrivateKey, ReadOnlySpan<char> passphrase)
    {
        if (manifest.Length is < 1 or > SignedUpdateManifestReader.MaximumManifestBytes)
            throw new InvalidDataException("O manifesto excede o limite permitido.");
        using var key = ECDsa.Create();
        key.ImportEncryptedPkcs8PrivateKey(passphrase, encryptedPrivateKey, out var consumed);
        if (consumed != encryptedPrivateKey.Length || key.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7")
            throw new CryptographicException("A chave de assinatura não é P-256.");
        var signature = key.SignData(manifest, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        var publicKey = key.ExportSubjectPublicKeyInfo();
        var keyId = ComputeKeyId(publicKey);
        _ = new SignedUpdateManifestReader(new UpdateSigningKeyRing([
            new UpdateSigningPublicKey(keyId, publicKey)
        ])).Read(manifest.ToArray(), signature);
        return signature;
    }

    public static void Verify(ReadOnlySpan<byte> manifest, ReadOnlySpan<byte> signature,
        ReadOnlySpan<byte> publicKey, string expectedVersion, string installerPath, string expectedPackageUrl)
    {
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(publicKey, out var consumed);
        if (consumed != publicKey.Length || key.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7")
            throw new InvalidDataException("A chave pública não é P-256.");
        var keyId = ComputeKeyId(publicKey);
        var reader = new SignedUpdateManifestReader(new UpdateSigningKeyRing([
            new UpdateSigningPublicKey(keyId, publicKey.ToArray())
        ]));
        var release = reader.Read(manifest.ToArray(), signature.ToArray());
        if (!string.Equals(release.Version, expectedVersion, StringComparison.Ordinal))
            throw new InvalidDataException("A versão assinada não corresponde à versão pedida.");
        if (!string.Equals(release.PackageUri.AbsoluteUri, expectedPackageUrl, StringComparison.Ordinal))
            throw new InvalidDataException("O URL assinado não corresponde ao asset desta release.");
        var info = new FileInfo(installerPath);
        if (!info.Exists || info.Length != release.PackageLength || info.Length > SignedUpdateManifestReader.MaximumPackageBytes)
            throw new InvalidDataException("O tamanho do instalador não corresponde ao manifesto.");
        using var stream = File.OpenRead(installerPath);
        var actualHash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(actualHash), Convert.FromHexString(release.Sha256)))
            throw new InvalidDataException("O hash do instalador não corresponde ao manifesto.");
    }

    public static string ComputeKeyId(ReadOnlySpan<byte> publicKey) =>
        Convert.ToHexString(SHA256.HashData(publicKey)[..16]).ToLowerInvariant();

    public static void VerifyPinnedClientKey(ReadOnlySpan<byte> publicKey)
    {
        if (!UpdateSigningKeyConfiguration.MatchesPinnedKey(publicKey))
            throw new InvalidDataException("A chave pública não coincide com a chave fixada no cliente.");
    }
}
