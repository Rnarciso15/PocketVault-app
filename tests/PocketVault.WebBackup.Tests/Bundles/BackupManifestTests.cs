// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PocketVault.WebBackup.Bundles;
using PocketVault.WebBackup.Cryptography;

namespace PocketVault.WebBackup.Tests.Bundles;

public sealed class BackupManifestTests
{
    [Fact]
    public void Signature_detects_manifest_tampering()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=synthetic-backup-test", key, HashAlgorithmName.SHA256);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        var manifest = new BackupManifest(
            1, DateTimeOffset.UtcNow, certificate.Thumbprint!, false,
            [new BackupManifestEntry("database/pv.bak", 3, Convert.ToHexString(SHA256.HashData("bak"u8)), DateTimeOffset.UtcNow)]);

        var payload = BackupManifestSerializer.SerializeCanonical(manifest);
        var signature = ManifestSigner.Sign(payload, certificate);

        Assert.True(ManifestSigner.Verify(payload, signature, certificate));
        Assert.False(ManifestSigner.Verify(payload.Concat(" "u8.ToArray()).ToArray(), signature, certificate));
    }
}
