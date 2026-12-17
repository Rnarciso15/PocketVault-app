// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using PocketVault.Application.Updates;
using PocketVault.Infrastructure.Updates;

namespace PocketVault.UnitTests.Updates;

public sealed class SignedUpdateManifestReaderTests : IDisposable
{
    private const string KeyId = "test-key";
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly SignedUpdateManifestReader _reader;

    public SignedUpdateManifestReaderTests()
    {
        _reader = new SignedUpdateManifestReader(new UpdateSigningKeyRing(
            [new UpdateSigningPublicKey(KeyId, _key.ExportSubjectPublicKeyInfo())]));
    }

    [Fact]
    public void Read_AcceptsTrustedSignatureAndStrictManifest()
    {
        var result = ReadSigned(Manifest());

        Assert.Equal("1.2.3", result.Version);
        Assert.Equal("stable", result.Channel);
        Assert.Equal("win-x64", result.Architecture);
        Assert.Equal(1024, result.PackageLength);
        Assert.Equal(new string('0', 64), result.Sha256);
    }

    [Fact]
    public void Read_RejectsModifiedManifestBytes()
    {
        var bytes = Manifest();
        var signature = Sign(bytes);
        bytes[^2] ^= 1;

        Assert.Throws<InvalidDataException>(() => _reader.Read(bytes, signature));
    }

    [Fact]
    public void Read_RejectsInvalidSignature()
    {
        var bytes = Manifest();
        var wrongKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        Assert.Throws<InvalidDataException>(() => _reader.Read(bytes, wrongKey.SignData(bytes, HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation)));
    }

    [Fact]
    public void Read_RejectsDuplicateAndUnknownProperties()
    {
        Assert.Throws<InvalidDataException>(() => ReadSigned(Manifest("\"version\":\"1.2.3\",")));
        Assert.Throws<InvalidDataException>(() => ReadSigned(Manifest("\"surprise\":true,")));
    }

    [Fact]
    public void Read_RejectsUnknownKeyIdAndUnapprovedHost()
    {
        Assert.Throws<InvalidDataException>(() => ReadSigned(ManifestText().Replace(KeyId, "unknown-key", StringComparison.Ordinal)));
        Assert.Throws<InvalidDataException>(() => ReadSigned(ManifestText().Replace("github.com", "evil.example", StringComparison.Ordinal)));
    }

    [Fact]
    public void Read_RejectsWrongArchitectureAndOversizedPackage()
    {
        Assert.Throws<InvalidDataException>(() => ReadSigned(ManifestText().Replace("win-x64", "win-arm64", StringComparison.Ordinal)));
        Assert.Throws<InvalidDataException>(() => ReadSigned(ManifestText().Replace("1024", "268435457", StringComparison.Ordinal)));
    }

    [Fact]
    public void Read_RejectsPrereleaseAndMalformedSignatures()
    {
        Assert.Throws<InvalidDataException>(() => ReadSigned(ManifestText().Replace("1.2.3", "1.2.3-rc.1", StringComparison.Ordinal)));
        Assert.Throws<InvalidDataException>(() => _reader.Read(Manifest(), new byte[63]));
    }

    private UpdateRelease ReadSigned(byte[] bytes) => _reader.Read(bytes, Sign(bytes));
    private UpdateRelease ReadSigned(string json) => ReadSigned(Encoding.UTF8.GetBytes(json));

    private byte[] Sign(byte[] bytes) => _key.SignData(bytes, HashAlgorithmName.SHA256,
        DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    private static byte[] Manifest(string extraProperty = "")
    {
        return Encoding.UTF8.GetBytes(ManifestText(extraProperty));
    }

    private static string ManifestText(string extraProperty = "") => "{" + extraProperty +
            "\"schemaVersion\":1,\"keyId\":\"test-key\",\"version\":\"1.2.3\",\"channel\":\"stable\",\"architecture\":\"win-x64\",\"packageUrl\":\"https://github.com/Rnarciso15/PocketVault-Downloads/releases/download/v1.2.3/PocketVaultSetup.exe\",\"packageLength\":1024,\"sha256\":\"" + new string('0', 64) + "\",\"releaseNotes\":\"Correções de segurança.\"}";

    public void Dispose() => _key.Dispose();
}
