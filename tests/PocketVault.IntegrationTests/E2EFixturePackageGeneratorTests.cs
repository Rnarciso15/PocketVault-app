// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using PocketVault.Application.Vaults;
using PocketVault.Core.Vaults;
using PocketVault.E2EFixtures.Generation;
using PocketVault.E2EFixtures.Manifest;
using PocketVault.E2EFixtures.Signing;
using PocketVault.E2EFixtures.Verification;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

public sealed class E2EFixturePackageGeneratorTests
{
    private const string MasterPassword = "synthetic-master-password-for-fixture-tests";
    private const string LoginPassword = "PocketVault-synthetic-login-password-only";
    private const string LoginUsername = "e2e-user@pocketvault.test";

    [Fact]
    public async Task GeneratorCreatesCanonicalEncryptedFixtureThatCanBeUnlockedAndVerified()
    {
        var root = Path.Combine(Path.GetTempPath(), "PocketVault-E2E-GeneratorTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var outputDirectory = Path.Combine(root, "synthetic-fixture");
        using var key = RSA.Create(3072);
        using var certificate = CreateCertificate(key);
        var password = Encoding.UTF8.GetBytes(MasterPassword);
        byte[]? providedPassword = null;

        try
        {
            var result = await E2EFixturePackageGenerator.GenerateForTestingAsync(outputDirectory, certificate,
                _ =>
                {
                    var supplied = password.ToArray();
                    providedPassword = supplied;
                    return ValueTask.FromResult(supplied);
                });

            Assert.NotEqual(Guid.Empty, result.FixtureId);
            Assert.NotEqual(Guid.Empty, result.VaultId);
            Assert.Equal(new[] { "fixture-public.cer", "fixture.pvbak", "manifest.json", "manifest.p7s" },
                Directory.GetFiles(outputDirectory).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray());
            Assert.All(providedPassword!, value => Assert.Equal(0, value));

            var request = new E2EFixtureVerificationRequest(result.ManifestPath, result.SignaturePath, result.PublicCertificatePath,
                result.BackupPath, result.FixtureId, result.VaultId, E2EFixtureCmsSigner.GetCertificateSha256(certificate));
            await using var verified = await E2EFixturePackageVerifier.VerifyAsync(request);
            Assert.Equal(1, verified.EntryCount);
            Assert.Equal(0, verified.NoteCount);
            Assert.Equal(2, result.Manifest.VaultFormatVersion);
            Assert.Equal(1u, result.Manifest.VaultSchemaVersion);

            var packageBytes = Directory.GetFiles(outputDirectory).SelectMany(File.ReadAllBytes).ToArray();
            Assert.False(Contains(packageBytes, Encoding.UTF8.GetBytes(MasterPassword)));
            Assert.False(Contains(packageBytes, Encoding.UTF8.GetBytes(LoginPassword)));
            Assert.False(Contains(packageBytes, Encoding.UTF8.GetBytes(LoginUsername)));
            Assert.False(Contains(packageBytes, "BEGIN PRIVATE KEY"u8.ToArray()));
            Assert.False(Contains(packageBytes, "TOTP"u8.ToArray()));

            var restoreDirectory = Path.Combine(AppContext.BaseDirectory, ".e2e-fixture-unlock-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(restoreDirectory);
            var restoredDatabasePath = Path.Combine(restoreDirectory, "vault.db");
            File.Copy(verified.BackupSnapshotPath, restoredDatabasePath);
            try
            {
                var repository = new SqliteVaultRepository(restoredDatabasePath);
                var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
                using var access = await service.OpenAsync(Encoding.UTF8.GetBytes(MasterPassword));
                var entry = Assert.Single(await service.ReadEntriesAsync(access));
                Assert.Equal(LoginUsername, entry.Username);
                Assert.Equal(LoginPassword, entry.Password);
                Assert.EndsWith(".test", new Uri(entry.Url).Host, StringComparison.Ordinal);
            }
            finally
            {
                TestDirectory.Delete(restoreDirectory);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
            if (providedPassword is not null) CryptographicOperations.ZeroMemory(providedPassword);
            if (Directory.Exists(root)) TestDirectory.Delete(root);
        }
    }

    [Fact]
    public async Task GeneratorRejectsExistingOutputBeforeRequestingMasterPassword()
    {
        var root = Path.Combine(Path.GetTempPath(), "PocketVault-E2E-GeneratorTests", Guid.NewGuid().ToString("N"));
        var outputDirectory = Path.Combine(root, "already-exists");
        Directory.CreateDirectory(outputDirectory);
        using var key = RSA.Create(3072);
        using var certificate = CreateCertificate(key);
        var requested = false;

        var exception = await Assert.ThrowsAsync<E2EFixtureGenerationException>(() => E2EFixturePackageGenerator.GenerateForTestingAsync(
            outputDirectory, certificate, _ => { requested = true; return ValueTask.FromResult("not-a-real-secret"u8.ToArray()); }));

        Assert.False(requested);
        Assert.False(exception.Message.Contains("not-a-real-secret", StringComparison.Ordinal));
        Assert.Empty(Directory.GetFiles(outputDirectory));
        TestDirectory.Delete(root);
    }

    [Fact]
    public async Task GeneratorRejectsOutputInsideTheRepositoryBeforeRequestingMasterPassword()
    {
        var repository = FindRepositoryRoot();
        var outputDirectory = Path.Combine(repository, ".e2e-fixture-should-not-be-created", Guid.NewGuid().ToString("N"));
        using var key = RSA.Create(3072);
        using var certificate = CreateCertificate(key);
        var requested = false;

        await Assert.ThrowsAsync<E2EFixtureGenerationException>(() => E2EFixturePackageGenerator.GenerateForTestingAsync(
            outputDirectory, certificate, _ => { requested = true; return ValueTask.FromResult("not-a-real-secret"u8.ToArray()); }));

        Assert.False(requested);
        Assert.False(Directory.Exists(outputDirectory));
    }

    [Fact]
    public async Task GeneratorRejectsSignerWithoutRequiredRsa3072KeyBeforeRequestingPassword()
    {
        using var key = RSA.Create(2048);
        using var certificate = CreateCertificate(key);
        var root = Path.Combine(Path.GetTempPath(), "PocketVault-E2E-GeneratorTests", Guid.NewGuid().ToString("N"));
        var requested = false;

        await Assert.ThrowsAsync<E2EFixtureGenerationException>(() => E2EFixturePackageGenerator.GenerateForTestingAsync(
            Path.Combine(root, "fixture"), certificate,
            _ => { requested = true; return ValueTask.FromResult("not-a-real-secret"u8.ToArray()); }));

        Assert.False(requested);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public async Task PublicGeneratorRejectsAUserStoreStyleCertificateUnlessItUsesTheDedicatedNonExportableE2EKey()
    {
        using var key = RSA.Create(3072);
        using var certificate = CreateCertificate(key);
        var root = Path.Combine(Path.GetTempPath(), "PocketVault-E2E-GeneratorTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var requested = false;

        await Assert.ThrowsAsync<E2EFixtureGenerationException>(() => E2EFixturePackageGenerator.GenerateAsync(
            Path.Combine(root, "fixture"), certificate,
            _ => { requested = true; return ValueTask.FromResult("not-a-real-secret"u8.ToArray()); }));

        Assert.False(requested);
        Assert.False(Directory.Exists(Path.Combine(root, "fixture")));
        TestDirectory.Delete(root);
    }

    private static bool Contains(byte[] haystack, byte[] needle)
    {
        if (needle.Length == 0 || needle.Length > haystack.Length) return false;
        for (var offset = 0; offset <= haystack.Length - needle.Length; offset++)
            if (haystack.AsSpan(offset, needle.Length).SequenceEqual(needle)) return true;
        return false;
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, ".git")) || Directory.Exists(Path.Combine(directory.FullName, ".git")))
                return directory.FullName;
        throw new InvalidOperationException("Repository root not found.");
    }

    private static X509Certificate2 CreateCertificate(RSA key)
    {
        var request = new CertificateRequest("CN=PocketVault E2E fixture test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
    }
}
