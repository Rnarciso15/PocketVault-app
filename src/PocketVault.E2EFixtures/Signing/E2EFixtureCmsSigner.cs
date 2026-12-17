// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using PocketVault.E2EFixtures.Manifest;

namespace PocketVault.E2EFixtures.Signing;

public static class E2EFixtureCmsSigner
{
    public const string DedicatedCngKeyNamePrefix = "PocketVault-E2E-Fixture-";
    public const int MaximumSignatureBytes = 64 * 1024;
    public const int MaximumCertificateBytes = 32 * 1024;

    internal static byte[] SignManifest(E2EFixtureManifest manifest, X509Certificate2 certificate)
    {
        var canonicalBytes = E2EFixtureManifestCodec.SerializeCanonical(manifest);
        return SignCanonicalBytes(canonicalBytes, certificate);
    }

    private static byte[] SignCanonicalBytes(ReadOnlySpan<byte> content, X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        using var privateKey = certificate.GetRSAPrivateKey();
        if (!certificate.HasPrivateKey || privateKey is not { KeySize: >= 3072 }
            || certificate.Extensions.OfType<X509KeyUsageExtension>().SingleOrDefault() is not { KeyUsages: var usages }
            || !usages.HasFlag(X509KeyUsageFlags.DigitalSignature))
            throw new E2EFixtureVerificationException();

        try
        {
            var cms = new SignedCms(new ContentInfo(content.ToArray()), detached: true);
            var signer = new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, certificate)
            {
                DigestAlgorithm = new Oid("2.16.840.1.101.3.4.2.1"),
                IncludeOption = X509IncludeOption.EndCertOnly
            };
            cms.ComputeSignature(signer, silent: true);
            var encoded = cms.Encode();
            if (encoded.Length > MaximumSignatureBytes) throw new E2EFixtureVerificationException();
            return encoded;
        }
        catch (E2EFixtureVerificationException) { throw; }
        catch (CryptographicException) { throw new E2EFixtureVerificationException(); }
    }

    public static void VerifyDetached(ReadOnlySpan<byte> content, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> approvedCertificateDer, string approvedCertificateSha256)
    {
        if (content.Length is 0 or > E2EFixtureManifestCodec.MaximumManifestBytes
            || signature.Length is 0 or > MaximumSignatureBytes || approvedCertificateDer.Length is 0 or > MaximumCertificateBytes
            || !IsSha256Pin(approvedCertificateSha256))
            throw new E2EFixtureVerificationException();

        try
        {
            using var approvedCertificate = X509CertificateLoader.LoadCertificate(approvedCertificateDer);
            var now = DateTimeOffset.UtcNow;
            if (approvedCertificate.NotBefore.ToUniversalTime() > now || approvedCertificate.NotAfter.ToUniversalTime() <= now)
                throw new E2EFixtureVerificationException();
            var approvedHash = SHA256.HashData(approvedCertificate.RawData);
            var requestedHash = Convert.FromHexString(approvedCertificateSha256);
            if (!CryptographicOperations.FixedTimeEquals(approvedHash, requestedHash)) throw new E2EFixtureVerificationException();

            var cms = new SignedCms(new ContentInfo(content.ToArray()), detached: true);
            cms.Decode(signature.ToArray());
            if (!cms.Detached || cms.SignerInfos.Count != 1 || cms.Certificates.Count != 1) throw new E2EFixtureVerificationException();
            if (!string.Equals(cms.SignerInfos[0].DigestAlgorithm.Value, "2.16.840.1.101.3.4.2.1", StringComparison.Ordinal)
                || !string.Equals(cms.SignerInfos[0].SignatureAlgorithm.Value, "1.2.840.113549.1.1.1", StringComparison.Ordinal))
                throw new E2EFixtureVerificationException();
            cms.CheckSignature(verifySignatureOnly: true);
            var signerCertificate = cms.SignerInfos[0].Certificate ?? throw new E2EFixtureVerificationException();
            var signerHash = SHA256.HashData(signerCertificate.RawData);
            if (!CryptographicOperations.FixedTimeEquals(approvedHash, signerHash)) throw new E2EFixtureVerificationException();
            using var signerKey = signerCertificate.GetRSAPublicKey();
            if (signerKey is not { KeySize: >= 3072 }
                || signerCertificate.Extensions.OfType<X509KeyUsageExtension>().SingleOrDefault() is not { KeyUsages: var signerUsages }
                || !signerUsages.HasFlag(X509KeyUsageFlags.DigitalSignature))
                throw new E2EFixtureVerificationException();
        }
        catch (E2EFixtureVerificationException) { throw; }
        catch (Exception exception) when (exception is CryptographicException or ArgumentException or FormatException)
        {
            throw new E2EFixtureVerificationException();
        }
    }

    public static string GetCertificateSha256(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return Convert.ToHexString(SHA256.HashData(certificate.RawData)).ToLowerInvariant();
    }

    public static bool IsDedicatedNonExportableSigner(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        if (!OperatingSystem.IsWindows() || !certificate.HasPrivateKey) return false;
        try
        {
            using var privateKey = certificate.GetRSAPrivateKey();
            if (privateKey is not RSACng rsa || rsa.KeySize < 3072) return false;
            var key = rsa.Key;
            return !key.IsEphemeral
                && key.KeyName is { } name && name.StartsWith(DedicatedCngKeyNamePrefix, StringComparison.Ordinal)
                && key.ExportPolicy == CngExportPolicies.None
                && key.Provider is { } provider
                && string.Equals(provider.Provider, CngProvider.MicrosoftSoftwareKeyStorageProvider.Provider, StringComparison.Ordinal);
        }
        catch (CryptographicException) { return false; }
        catch (PlatformNotSupportedException) { return false; }
    }

    private static bool IsSha256Pin(string value) => value is { Length: 64 }
        && value.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F');
}
