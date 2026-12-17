// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.Json;
using PocketVault.UpdateManifestSigner;

namespace PocketVault.UnitTests.Updates;

public sealed class UpdateManifestSigningTests
{
    [Fact]
    public void EncryptedKeySignsAndVerifiesManifestAndPackage()
    {
        var passphrase = "synthetic test passphrase".ToCharArray();
        var pair = UpdateManifestSigning.CreateKeyPair(passphrase);
        Assert.NotEmpty(pair.EncryptedPrivateKey);

        var setup = Path.Combine(Path.GetTempPath(), $"PocketVault-update-synthetic-{Guid.NewGuid():N}.exe");
        try
        {
            var package = RandomNumberGenerator.GetBytes(1234);
            File.WriteAllBytes(setup, package);
            var manifest = JsonSerializer.SerializeToUtf8Bytes(new
            {
                schemaVersion = 1,
                keyId = pair.KeyId,
                version = "1.2.3",
                channel = "stable",
                architecture = "win-x64",
                packageUrl = UpdateTestFixture.PackageUrl,
                packageLength = package.Length,
                sha256 = Convert.ToHexString(SHA256.HashData(package)).ToLowerInvariant(),
                releaseNotes = "Notas sintéticas."
            });
            var signature = UpdateManifestSigning.Sign(manifest, pair.EncryptedPrivateKey, passphrase);

            UpdateManifestSigning.Verify(manifest, signature, pair.PublicKey, "1.2.3", setup, UpdateTestFixture.PackageUrl);
            var changedManifest = manifest.ToArray();
            changedManifest[^2] ^= 1;
            Assert.Throws<InvalidDataException>(() => UpdateManifestSigning.Verify(changedManifest, signature, pair.PublicKey, "1.2.3", setup, UpdateTestFixture.PackageUrl));
            Assert.Throws<InvalidDataException>(() => UpdateManifestSigning.Verify(manifest, signature, pair.PublicKey, "1.2.4", setup, UpdateTestFixture.PackageUrl));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(passphrase.AsSpan()));
            if (File.Exists(setup)) File.Delete(setup);
        }
    }

    [Fact]
    public void RejectsShortPassphraseAndTamperedPackage()
    {
        Assert.Throws<ArgumentException>(() => UpdateManifestSigning.CreateKeyPair("short"));
        var passphrase = "synthetic test passphrase".ToCharArray();
        var pair = UpdateManifestSigning.CreateKeyPair(passphrase);
        var setup = Path.Combine(Path.GetTempPath(), $"PocketVault-update-synthetic-{Guid.NewGuid():N}.exe");
        try
        {
            File.WriteAllBytes(setup, new byte[] { 1, 2, 3 });
            var manifest = JsonSerializer.SerializeToUtf8Bytes(new
            {
                schemaVersion = 1,
                keyId = pair.KeyId,
                version = "1.2.3",
                channel = "stable",
                architecture = "win-x64",
                packageUrl = UpdateTestFixture.PackageUrl,
                packageLength = 3,
                sha256 = new string('0', 64),
                releaseNotes = "Notas sintéticas."
            });
            var signature = UpdateManifestSigning.Sign(manifest, pair.EncryptedPrivateKey, passphrase);
            Assert.Throws<InvalidDataException>(() => UpdateManifestSigning.Verify(manifest, signature, pair.PublicKey, "1.2.3", setup, UpdateTestFixture.PackageUrl));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(passphrase.AsSpan()));
            if (File.Exists(setup)) File.Delete(setup);
        }
    }
}
