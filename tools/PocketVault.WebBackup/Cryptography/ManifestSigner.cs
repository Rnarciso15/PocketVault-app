// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PocketVault.WebBackup.Bundles;

namespace PocketVault.WebBackup.Cryptography;

public static class ManifestSigner
{
    public static byte[] Sign(ReadOnlySpan<byte> canonicalManifest, X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        using var key = certificate.GetECDsaPrivateKey()
            ?? throw new CryptographicException("The configured signing certificate has no ECDSA private key.");
        if (key.KeySize != 256) throw new CryptographicException("The configured signing key must use ECDSA P-256.");
        return key.SignData(canonicalManifest, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    public static bool Verify(ReadOnlySpan<byte> canonicalManifest, ReadOnlySpan<byte> signature, X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        using var key = certificate.GetECDsaPublicKey();
        return key is { KeySize: 256 } && key.VerifyData(canonicalManifest, signature, HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    public static X509Certificate2 FindCertificate(string thumbprint, bool requirePrivateKey)
    {
        var normalized = NormalizeThumbprint(thumbprint);
        foreach (var location in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
        {
            using var store = new X509Store(StoreName.My, location);
            try { store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly); }
            catch (CryptographicException) { continue; }

            var found = store.Certificates
                .OfType<X509Certificate2>()
                .FirstOrDefault(certificate => string.Equals(NormalizeThumbprint(certificate.Thumbprint), normalized, StringComparison.OrdinalIgnoreCase)
                    && HasEcdsaP256PublicKey(certificate)
                    && (!requirePrivateKey || HasEcdsaPrivateKey(certificate)));
            if (found is not null) return new X509Certificate2(found);
        }

        throw new CryptographicException("A required backup signing certificate was not found.");
    }

    public static string NormalizeThumbprint(string value) => value.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();

    private static bool HasEcdsaPrivateKey(X509Certificate2 certificate)
    {
        using var key = certificate.GetECDsaPrivateKey();
        return key is { KeySize: 256 };
    }

    private static bool HasEcdsaP256PublicKey(X509Certificate2 certificate)
    {
        using var key = certificate.GetECDsaPublicKey();
        return key is { KeySize: 256 };
    }
}
