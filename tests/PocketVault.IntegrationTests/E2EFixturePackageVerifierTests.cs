// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Pkcs;
using System.Text;
using System.Buffers.Binary;
using System.Diagnostics;
using Microsoft.Data.Sqlite;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.E2EFixtures.Verification;
using PocketVault.Infrastructure.Backups;
using PocketVault.Infrastructure.Persistence;
using PocketVault.E2EFixtures.Manifest;
using PocketVault.E2EFixtures.Signing;

namespace PocketVault.IntegrationTests;

public sealed class E2EFixturePackageVerifierTests
{
    private static readonly Guid FixtureId = Guid.Parse("92ab2e9f-2cdb-43e1-a5cd-b29f80a56d8d");
    private static readonly Guid VaultId = Guid.Parse("fb1b3dcf-a7cf-4c36-83f9-ef6427a24a68");

    [Fact]
    public void V1ManifestSerializesInTheCanonicalFieldOrderAndRoundTrips()
    {
        var manifest = CreateManifest();

        var bytes = E2EFixtureManifestCodec.SerializeCanonical(manifest);
        var parsed = E2EFixtureManifestCodec.ParseStrict(bytes);

        Assert.Equal(manifest, parsed);
        Assert.Equal("""{"manifestVersion":1,"fixtureId":"92ab2e9f-2cdb-43e1-a5cd-b29f80a56d8d","source":"PocketVaultE2ESyntheticGenerator","synthetic":true,"generatedAtUtc":"2026-10-08T10:00:00.0000000Z","backupKind":"pvbak-sqlite-snapshot","backupFile":"fixture.pvbak","backupSha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","vaultId":"fb1b3dcf-a7cf-4c36-83f9-ef6427a24a68","vaultFormatVersion":2,"vaultSchemaVersion":1,"wrappedVaultKeySha256":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","encryptedRecordsSha256":"cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc"}""", Encoding.UTF8.GetString(bytes));
    }

    [Theory]
    [InlineData("\"manifestVersion\":1,\"manifestVersion\":1")]
    [InlineData("\"manifestVersion\":1,\"unexpected\":true")]
    [InlineData("\"manifestVersion\":9")]
    [InlineData("\"manifestVersion\":\"1\"")]
    [InlineData("\"manifestVersion\":1")]
    public void StrictParserRejectsDuplicateUnknownUnsupportedWrongTypeAndMissingFields(string replacement)
    {
        var bytes = Encoding.UTF8.GetBytes("{" + replacement + "}");

        Assert.Throws<E2EFixtureFormatException>(() => E2EFixtureManifestCodec.ParseStrict(bytes));
    }

    [Theory]
    [InlineData("bad-hash")]
    [InlineData("../fixture.pvbak")]
    [InlineData("C:\\fixture.pvbak")]
    [InlineData("")]
    public void StrictParserRejectsInvalidBackupNameOrHash(string value)
    {
        var manifest = CreateManifest() with { BackupFile = value, BackupSha256 = value };

        Assert.Throws<E2EFixtureFormatException>(() => E2EFixtureManifestCodec.ParseStrict(E2EFixtureManifestCodec.SerializeCanonical(manifest)));
    }

    [Fact]
    public async Task DetachedCmsRequiresExactBytesAndIndependentlyPinnedCertificate()
    {
        using var key = RSA.Create(3072);
        using var certificate = CreateCertificate(key);
        var manifest = CreateManifest();
        var bytes = E2EFixtureManifestCodec.SerializeCanonical(manifest);
        var signature = E2EFixtureCmsSigner.SignManifest(manifest, certificate);
        var certificateDer = certificate.Export(X509ContentType.Cert);
        var pin = Convert.ToHexString(SHA256.HashData(certificate.RawData));
        var cms = new SignedCms(new ContentInfo(bytes), detached: true);
        cms.Decode(signature);
        Assert.Equal("2.16.840.1.101.3.4.2.1", cms.SignerInfos[0].DigestAlgorithm.Value);
        Assert.Equal("1.2.840.113549.1.1.1", cms.SignerInfos[0].SignatureAlgorithm.Value);

        E2EFixtureCmsSigner.VerifyDetached(bytes, signature, certificateDer, pin);
        Assert.Throws<E2EFixtureVerificationException>(() => E2EFixtureCmsSigner.VerifyDetached(bytes, signature, certificateDer, new string('0', 64)));
        Assert.Throws<E2EFixtureVerificationException>(() => E2EFixtureCmsSigner.VerifyDetached(bytes.Concat(new byte[] { 0x20 }).ToArray(), signature, certificateDer, pin));
        Assert.Throws<E2EFixtureVerificationException>(() => E2EFixtureCmsSigner.VerifyDetached(bytes, [], certificateDer, pin));
        var alteredSignature = signature.ToArray();
        alteredSignature[^1] ^= 0x01;
        Assert.Throws<E2EFixtureVerificationException>(() => E2EFixtureCmsSigner.VerifyDetached(bytes, alteredSignature, certificateDer, pin));
        Assert.Throws<E2EFixtureFormatException>(() => E2EFixtureCmsSigner.SignManifest(manifest with { Synthetic = false }, certificate));
    }

    [Fact]
    public void DetachedCmsRejectsAValidSignatureFromAKeyThatIsNotTheApprovedPin()
    {
        using var signerKey = RSA.Create(3072);
        using var signer = CreateCertificate(signerKey);
        using var otherKey = RSA.Create(3072);
        using var otherCertificate = CreateCertificate(otherKey);
        var bytes = E2EFixtureManifestCodec.SerializeCanonical(CreateManifest());
        var signature = E2EFixtureCmsSigner.SignManifest(CreateManifest(), signer);
        var otherPin = Convert.ToHexString(SHA256.HashData(otherCertificate.RawData));

        Assert.Throws<E2EFixtureVerificationException>(() => E2EFixtureCmsSigner.VerifyDetached(bytes, signature, signer.Export(X509ContentType.Cert), otherPin));
    }

    [Fact]
    public async Task PackageVerifierChecksBackupHeaderAndCanonicalRecordHashes()
    {
        await using var package = await CreatePackageAsync();

        await using var verified = await E2EFixturePackageVerifier.VerifyAsync(package.Request);

        Assert.Equal(FixtureId, verified.FixtureId);
        Assert.Equal(VaultId, verified.VaultId);
        Assert.Equal(1, verified.EntryCount);
        Assert.Equal(1, verified.NoteCount);
        Assert.Equal(package.BackupSha256, verified.BackupSha256);
        Assert.True(File.Exists(verified.BackupSnapshotPath));
    }

    [Fact]
    public async Task PackageVerifierRejectsBackupTamperingBeforeReturningAnImportableSnapshot()
    {
        await using var package = await CreatePackageAsync();
        await File.AppendAllTextAsync(package.BackupPath, "tampered");

        await Assert.ThrowsAsync<E2EFixtureVerificationException>(() => E2EFixturePackageVerifier.VerifyAsync(package.Request));
    }

    [Fact]
    public async Task PackageVerifierRejectsWrappedKeyAndEncryptedRecordHashMismatches()
    {
        await using var package = await CreatePackageAsync();
        await package.ResignManifestAsync(manifest => manifest with { WrappedVaultKeySha256 = new string('d', 64) });
        await Assert.ThrowsAsync<E2EFixtureVerificationException>(() => E2EFixturePackageVerifier.VerifyAsync(package.Request));

        await package.ResignManifestAsync(manifest => manifest with { EncryptedRecordsSha256 = new string('e', 64) });
        await Assert.ThrowsAsync<E2EFixtureVerificationException>(() => E2EFixturePackageVerifier.VerifyAsync(package.Request));
    }

    [Fact]
    public async Task PackageVerifierRejectsTruncatedAndMalformedSqliteSnapshots()
    {
        await using var package = await CreatePackageAsync();
        await File.WriteAllBytesAsync(package.BackupPath, new byte[] { 0x53, 0x51, 0x4c, 0x69 });
        await package.ResignBackupAsync();

        await Assert.ThrowsAsync<E2EFixtureVerificationException>(() => E2EFixturePackageVerifier.VerifyAsync(package.Request));
    }

    [Fact]
    public async Task PackageVerifierRejectsExpectedIdentityMismatchAndOversizedManifest()
    {
        await using var package = await CreatePackageAsync();
        var wrongIds = package.Request with { ExpectedFixtureId = Guid.NewGuid() };
        await Assert.ThrowsAsync<E2EFixtureVerificationException>(() => E2EFixturePackageVerifier.VerifyAsync(wrongIds));

        await File.WriteAllBytesAsync(package.ManifestPath, new byte[E2EFixtureManifestCodec.MaximumManifestBytes + 1]);
        await Assert.ThrowsAsync<E2EFixtureVerificationException>(() => E2EFixturePackageVerifier.VerifyAsync(package.Request));
    }

    [Fact]
    public async Task VerifiedSnapshotIsDetachedFromLaterSourcePackageChanges()
    {
        await using var package = await CreatePackageAsync();
        await using var verified = await E2EFixturePackageVerifier.VerifyAsync(package.Request);
        var verifiedBytes = await File.ReadAllBytesAsync(verified.BackupSnapshotPath);

        await File.WriteAllBytesAsync(package.BackupPath, "changed-after-verification"u8.ToArray());

        Assert.Equal(verifiedBytes, await File.ReadAllBytesAsync(verified.BackupSnapshotPath));
        Assert.Throws<IOException>(() => File.WriteAllBytes(verified.BackupSnapshotPath, "replacement"u8.ToArray()));
    }

    [Fact]
    public async Task PackageVerifierRejectsReparsePointDirectories()
    {
        await using var package = await CreatePackageAsync();
        var linkDirectory = Path.Combine(package.DirectoryPath, "manifest-alias");
        try { Directory.CreateSymbolicLink(linkDirectory, Path.GetDirectoryName(package.ManifestPath)!); }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo("cmd.exe")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            process.StartInfo.ArgumentList.Add("/c");
            process.StartInfo.ArgumentList.Add("mklink");
            process.StartInfo.ArgumentList.Add("/J");
            process.StartInfo.ArgumentList.Add(linkDirectory);
            process.StartInfo.ArgumentList.Add(Path.GetDirectoryName(package.ManifestPath)!);
            Assert.True(process.Start(), "Não foi possível iniciar a criação do junction temporário.");
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }
        try
        {
            var linkedRequest = package.Request with
            {
                ManifestPath = Path.Combine(linkDirectory, "manifest.json"),
                SignaturePath = Path.Combine(linkDirectory, "manifest.p7s"),
                BackupPath = Path.Combine(linkDirectory, Path.GetFileName(package.BackupPath))
            };

            await Assert.ThrowsAsync<E2EFixtureVerificationException>(() => E2EFixturePackageVerifier.VerifyAsync(linkedRequest));
        }
        finally
        {
            if (Directory.Exists(linkDirectory)) Directory.Delete(linkDirectory, recursive: false);
        }
    }

    [Fact]
    public async Task PackageVerifierRejectsBackupAboveTheConfiguredResourceLimit()
    {
        await using var package = await CreatePackageAsync();
        await using (var stream = new FileStream(package.BackupPath, FileMode.Open, FileAccess.Write, FileShare.None))
            stream.SetLength(E2EFixturePackageVerifier.MaximumBackupBytes + 1);

        await Assert.ThrowsAsync<E2EFixtureVerificationException>(() => E2EFixturePackageVerifier.VerifyAsync(package.Request));
    }

    [Fact]
    public async Task PackageVerifierRejectsUnexpectedSqliteTablesEvenWhenTheManifestIsResigned()
    {
        await using var package = await CreatePackageAsync();
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = package.BackupPath, Pooling = false }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE unrelated_data (value TEXT NOT NULL);";
            await command.ExecuteNonQueryAsync();
        }
        await package.ResignBackupAsync();

        await Assert.ThrowsAsync<E2EFixtureVerificationException>(() => E2EFixturePackageVerifier.VerifyAsync(package.Request));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PackageVerifierRejectsUnexpectedTopLevelPackageMembers(bool directory)
    {
        await using var package = await CreatePackageAsync();
        var extra = Path.Combine(package.DirectoryPath, "unexpected-member");
        if (directory) Directory.CreateDirectory(extra);
        else await File.WriteAllTextAsync(extra, "synthetic-only");

        await Assert.ThrowsAsync<E2EFixtureVerificationException>(() => E2EFixturePackageVerifier.VerifyAsync(package.Request));
    }

    private static async Task<TestPackage> CreatePackageAsync()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, ".e2e-fixture-package-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var key = RSA.Create(3072);
        var certificate = CreateCertificate(key);
        var databasePath = Path.Combine(directory, "vault.db");
        var backupDirectory = Path.Combine(directory, "backups");
        Directory.CreateDirectory(backupDirectory);
        var header = CreateHeader();
        var entryId = Guid.Parse("7ba85d44-06a3-4fa6-b70c-455d9c2dcbb9");
        var noteId = Guid.Parse("b4c11b36-9354-4f2c-9d9e-c85f7415bb99");

        var repository = new SqliteVaultRepository(databasePath);
        await repository.CreateAsync(header);
        await repository.CreateEntryAsync(new EncryptedEntry(entryId, 1, CreateEnvelope(EnvelopePurpose.VaultEntry, header, entryId)));
        await repository.CreateNoteAsync(new EncryptedNote(noteId, 1, CreateEnvelope(EnvelopePurpose.VaultNote, header, noteId)));

        var backup = await new SqliteBackupService(databasePath, backupDirectory).CreateAsync();
        var generatedBackupPath = Path.Combine(backupDirectory, backup.FileName);
        var backupPath = Path.Combine(directory, "fixture.pvbak");
        File.Copy(generatedBackupPath, backupPath);
        TestDirectory.Delete(backupDirectory);
        foreach (var databaseArtifact in new[] { databasePath, databasePath + "-wal", databasePath + "-shm", databasePath + "-journal" })
            if (File.Exists(databaseArtifact)) File.Delete(databaseArtifact);
        var backupBytes = await File.ReadAllBytesAsync(backupPath);
        var manifest = CreateManifest() with
        {
            BackupFile = Path.GetFileName(backupPath),
            BackupSha256 = Convert.ToHexString(SHA256.HashData(backupBytes)).ToLowerInvariant(),
            WrappedVaultKeySha256 = Convert.ToHexString(SHA256.HashData(header.WrappedVaultKey)).ToLowerInvariant(),
            EncryptedRecordsSha256 = CalculateRecordsSha256(header, entryId, noteId)
        };
        var manifestPath = Path.Combine(directory, "manifest.json");
        var signaturePath = Path.Combine(directory, "manifest.p7s");
        var certificatePath = Path.Combine(directory, "fixture-public.cer");
        var manifestBytes = E2EFixtureManifestCodec.SerializeCanonical(manifest);
        await File.WriteAllBytesAsync(manifestPath, manifestBytes);
        await File.WriteAllBytesAsync(signaturePath, E2EFixtureCmsSigner.SignManifest(manifest, certificate));
        await File.WriteAllBytesAsync(certificatePath, certificate.Export(X509ContentType.Cert));
        var request = new E2EFixtureVerificationRequest(manifestPath, signaturePath, certificatePath, backupPath, FixtureId, VaultId,
            E2EFixtureCmsSigner.GetCertificateSha256(certificate));
        return new TestPackage(directory, backupPath, manifestPath, signaturePath, request, backupBytes, certificate);
    }

    private static VaultHeader CreateHeader()
    {
        var header = new VaultHeader(CryptoEnvelope.CurrentVersion, VaultHeaderContextCodec.NewVaultSchemaVersion, VaultId,
            KdfAlgorithm.Argon2id, KdfParameters.Recommended, RandomNumberGenerator.GetBytes(16), Guid.NewGuid(), [1]);
        return header with { WrappedVaultKey = CreateEnvelope(EnvelopePurpose.WrappedVaultKey, header, VaultId) };
    }

    private static byte[] CreateEnvelope(EnvelopePurpose purpose, VaultHeader header, Guid recordId)
    {
        var envelope = new CryptoEnvelope(CryptoEnvelope.CurrentVersion, EncryptionAlgorithm.Aes256Gcm,
            new EnvelopeContext(purpose, header.VaultKeyId, VaultEnvelopeBinding.Version, recordId, header.VaultId),
            new byte[12], new byte[16], new byte[16]);
        return CryptoEnvelopeCodec.Serialize(envelope);
    }

    private static string CalculateRecordsSha256(VaultHeader header, Guid entryId, Guid noteId)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var envelope = CreateEnvelope(EnvelopePurpose.VaultEntry, header, entryId);
        AppendRecord(hash, 1, entryId, envelope);
        var noteEnvelope = CreateEnvelope(EnvelopePurpose.VaultNote, header, noteId);
        AppendRecord(hash, 2, noteId, noteEnvelope);
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static void AppendRecord(IncrementalHash hash, byte type, Guid id, byte[] envelope)
    {
        hash.AppendData([type]);
        hash.AppendData(id.ToByteArray(bigEndian: true));
        Span<byte> revision = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(revision, 1);
        hash.AppendData(revision);
        Span<byte> length = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(length, checked((uint)envelope.Length));
        hash.AppendData(length);
        hash.AppendData(envelope);
    }

    private static E2EFixtureManifest CreateManifest() => new(
        1, FixtureId, "PocketVaultE2ESyntheticGenerator", true,
        DateTimeOffset.Parse("2026-10-08T10:00:00.0000000Z"), "pvbak-sqlite-snapshot", "fixture.pvbak",
        new string('a', 64), VaultId, 2, 1, new string('b', 64), new string('c', 64));

    private static X509Certificate2 CreateCertificate(RSA key)
    {
        var request = new CertificateRequest("CN=PocketVault E2E fixture test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
    }

    private sealed class TestPackage : IAsyncDisposable
    {
        private readonly string _directory;
        private readonly string _signaturePath;
        private readonly byte[] _backupBytes;
        private readonly X509Certificate2 _certificate;

        public TestPackage(string directory, string backupPath, string manifestPath, string signaturePath,
            E2EFixtureVerificationRequest request, byte[] backupBytes, X509Certificate2 certificate)
        {
            _directory = directory;
            BackupPath = backupPath;
            ManifestPath = manifestPath;
            _signaturePath = signaturePath;
            Request = request;
            _backupBytes = backupBytes;
            _certificate = certificate;
        }

        public string DirectoryPath => _directory;
        public string BackupPath { get; }
        public string ManifestPath { get; }
        public string BackupSha256 => Convert.ToHexString(SHA256.HashData(_backupBytes)).ToLowerInvariant();
        public E2EFixtureVerificationRequest Request { get; }

        public async Task ResignBackupAsync()
        {
            var newBytes = await File.ReadAllBytesAsync(BackupPath);
            await ResignManifestAsync(manifest => manifest with { BackupSha256 = Convert.ToHexString(SHA256.HashData(newBytes)).ToLowerInvariant() });
        }

        public async Task ResignManifestAsync(Func<E2EFixtureManifest, E2EFixtureManifest> update)
        {
            var oldManifest = E2EFixtureManifestCodec.ParseStrict(await File.ReadAllBytesAsync(ManifestPath));
            var updated = update(oldManifest);
            var manifestBytes = E2EFixtureManifestCodec.SerializeCanonical(updated);
            await File.WriteAllBytesAsync(ManifestPath, manifestBytes);
            await File.WriteAllBytesAsync(_signaturePath, E2EFixtureCmsSigner.SignManifest(updated, _certificate));
        }

        public ValueTask DisposeAsync()
        {
            _certificate.Dispose();
            if (Directory.Exists(_directory)) TestDirectory.Delete(_directory);
            return ValueTask.CompletedTask;
        }
    }
}
