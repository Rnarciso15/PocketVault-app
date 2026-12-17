// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.Json;

namespace PocketVault.UnitTests.Updates;

internal static class UpdateTestFixture
{
    public const string KeyId = "synthetic-update-key";
    public const string ManifestUrl = "https://github.com/Rnarciso15/PocketVault-Downloads/releases/latest/download/PocketVaultUpdate.json";
    public const string SignatureUrl = ManifestUrl + ".sig";
    public const string PackageUrl = "https://github.com/Rnarciso15/PocketVault-Downloads/releases/download/v1.2.3/PocketVaultSetup.exe";

    public static (byte[] Manifest, byte[] Signature) CreateSignedManifest(ECDsa key, string version = "1.2.3",
        string channel = "stable", string architecture = "win-x64", string packageUrl = PackageUrl,
        long packageLength = 1024, string? sha256 = null)
    {
        var manifest = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            keyId = KeyId,
            version,
            channel,
            architecture,
            packageUrl,
            packageLength,
            sha256 = sha256 ?? new string('0', 64),
            releaseNotes = "Notas de teste sintéticas."
        });
        var signature = key.SignData(manifest, HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return (manifest, signature);
    }
}
