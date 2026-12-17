// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using PocketVault.WebBackup.Administration;
using PocketVault.WebBackup.Bundles;
using PocketVault.WebBackup.Configuration;
using PocketVault.WebBackup.Cryptography;
using Xunit.Sdk;

namespace PocketVault.WebBackup.Tests.Bundles;

public sealed class AgeBundleIntegrationTests
{
    [AgeFact]
    public async Task Bundle_round_trip_verifies_signature_and_content()
    {
        using var fixture = new AgeFixture();
        using var certificate = fixture.CreateCertificate();
        var source = fixture.WriteFile("synthetic SQL backup"u8.ToArray());
        var bundle = Path.Combine(fixture.BackupRoot, "backup.pvb.age");
        var output = Path.Combine(fixture.StagingRoot, "restored");
        var options = fixture.Options(certificate, fixture.Recipient);
        var service = fixture.CreateService(certificate);

        var created = await service.CreateAsync(
            [new BackupBundleInput(source, "database/pocketvault.bak", File.GetLastWriteTimeUtc(source))],
            bundle, options, CancellationToken.None);
        var verified = await service.VerifyAsync(bundle, output, options, CancellationToken.None);

        Assert.Equal(BackupBundlePhase.PackageCreated, created.Phase);
        Assert.False(created.RecoveryValidated);
        Assert.Equal(BackupBundlePhase.PackageVerified, verified.Phase);
        Assert.False(verified.RecoveryValidated);
        Assert.Equal("synthetic SQL backup", await File.ReadAllTextAsync(Path.Combine(output, "database", "pocketvault.bak")));
        Assert.Empty(Directory.GetDirectories(fixture.StagingRoot, ".pv-work-*", SearchOption.TopDirectoryOnly));
    }

    [AgeFact]
    public async Task Audit_archive_round_trip_validates_signed_index_and_records()
    {
        using var fixture = new AgeFixture();
        using var certificate = fixture.CreateCertificate();
        var service = fixture.CreateService(certificate);
        var options = fixture.Options(certificate, fixture.Recipient);
        var exportedUtc = DateTimeOffset.UtcNow;
        var record = JsonSerializer.SerializeToUtf8Bytes(new
        {
            auditId = Guid.Parse("00000000-0000-0000-0000-000000000001"),
            administratorId = (Guid?)null,
            eventType = "synthetic-audit-event",
            atUtc = exportedUtc,
            correlationId = Guid.Parse("10000000-0000-0000-0000-000000000001"),
            operatorHash = (byte[]?)null,
            reasonHash = (byte[]?)null
        });
        var records = fixture.WriteFile([.. record, (byte)'\n']);
        var index = fixture.WriteFile(JsonSerializer.SerializeToUtf8Bytes(new
        {
            formatVersion = 1,
            exportedUtc,
            rowCount = 1,
            firstAtUtc = exportedUtc,
            lastAtUtc = exportedUtc,
            firstAuditId = Guid.Parse("00000000-0000-0000-0000-000000000001"),
            lastAuditId = Guid.Parse("00000000-0000-0000-0000-000000000001")
        }));
        var bundle = Path.Combine(fixture.BackupRoot, "admin-auth-audit.pvb.age");
        var output = Path.Combine(fixture.StagingRoot, "verified-audit");

        await service.CreateAsync(
            [
                new BackupBundleInput(records, AdminAuthAuditArchiveReader.RecordsRelativePath, exportedUtc),
                new BackupBundleInput(index, AdminAuthAuditArchiveReader.IndexRelativePath, exportedUtc)
            ], bundle, options, CancellationToken.None);
        var verified = await service.VerifyAsync(bundle, output, options, CancellationToken.None);
        var validated = await AdminAuthAuditArchiveReader.ValidateAsync(output, verified.Manifest!, CancellationToken.None);

        Assert.Equal(1, validated.RowCount);

        var corruptBytes = await File.ReadAllBytesAsync(bundle);
        corruptBytes[^1] ^= 0x40;
        var corruptBundle = Path.Combine(fixture.BackupRoot, "corrupt-admin-auth-audit.pvb.age");
        await File.WriteAllBytesAsync(corruptBundle, corruptBytes);
        var corruptOutput = Path.Combine(fixture.StagingRoot, "corrupt-audit");
        await Assert.ThrowsAsync<CryptographicException>(() => service.VerifyAsync(corruptBundle, corruptOutput,
            options, CancellationToken.None));
        Assert.False(Directory.Exists(corruptOutput));
        Assert.Empty(Directory.GetDirectories(fixture.StagingRoot, ".pv-work-*", SearchOption.TopDirectoryOnly));
    }

    [AgeFact]
    public async Task Wrong_identity_and_corrupt_ciphertext_fail_without_extracting()
    {
        using var fixture = new AgeFixture();
        using var certificate = fixture.CreateCertificate();
        var source = fixture.WriteFile("synthetic"u8.ToArray());
        var bundle = Path.Combine(fixture.BackupRoot, "backup.pvb.age");
        var service = fixture.CreateService(certificate);
        var options = fixture.Options(certificate, fixture.Recipient);
        await service.CreateAsync([new BackupBundleInput(source, "database/pv.bak", DateTimeOffset.UtcNow)],
            bundle, options, CancellationToken.None);

        var wrongIdentity = fixture.GenerateIdentity("wrong-identity.txt");
        var wrongOutput = Path.Combine(fixture.StagingRoot, "wrong-output");
        await Assert.ThrowsAsync<CryptographicException>(() => service.VerifyAsync(bundle, wrongOutput,
            options with { AgeIdentityFile = wrongIdentity }, CancellationToken.None));
        Assert.False(Directory.Exists(wrongOutput));

        var bytes = await File.ReadAllBytesAsync(bundle);
        bytes[^1] ^= 0x40;
        var corrupt = Path.Combine(fixture.BackupRoot, "corrupt.pvb.age");
        await File.WriteAllBytesAsync(corrupt, bytes);
        var corruptOutput = Path.Combine(fixture.StagingRoot, "corrupt-output");
        await Assert.ThrowsAsync<CryptographicException>(() => service.VerifyAsync(corrupt, corruptOutput,
            options, CancellationToken.None));
        Assert.False(Directory.Exists(corruptOutput));
    }

    [AgeFact]
    public async Task Duplicate_manifest_paths_are_rejected_before_packaging()
    {
        using var fixture = new AgeFixture();
        using var certificate = fixture.CreateCertificate();
        var source = fixture.WriteFile("synthetic"u8.ToArray());
        var output = Path.Combine(fixture.BackupRoot, "duplicate.pvb.age");
        var service = fixture.CreateService(certificate);
        var input = new BackupBundleInput(source, "database/pv.bak", DateTimeOffset.UtcNow);

        await Assert.ThrowsAsync<InvalidDataException>(() => service.CreateAsync([input, input], output,
            fixture.Options(certificate, fixture.Recipient), CancellationToken.None));
        Assert.False(File.Exists(output));
    }

    [AgeFact]
    public async Task Cancellation_before_packaging_leaves_no_bundle()
    {
        using var fixture = new AgeFixture();
        using var certificate = fixture.CreateCertificate();
        var source = fixture.WriteFile("synthetic"u8.ToArray());
        var output = Path.Combine(fixture.BackupRoot, "cancelled.pvb.age");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.CreateService(certificate).CreateAsync(
            [new BackupBundleInput(source, "database/pv.bak", DateTimeOffset.UtcNow)], output,
            fixture.Options(certificate, fixture.Recipient), cancellation.Token));
        Assert.False(File.Exists(output));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(output)!, "cancelled.pvb.age.part"));
    }

    [Fact]
    public async Task Excessive_input_count_fails_before_creating_files()
    {
        var root = Path.Combine(Path.GetTempPath(), "pv-count-test-" + Guid.NewGuid().ToString("N"));
        var options = new BackupToolOptions(Path.Combine(root, "stage"), Path.Combine(root, "archive"),
            "unavailable-age.exe", ["age1synthetic"], null, new string('A', 40), new HashSet<string>(),
            null, null, null, RetentionPolicy.Default);
        var service = new BackupBundleService(new AgeCli(options.AgeExecutable));
        var inputs = Enumerable.Repeat(new BackupBundleInput("unused", "unused.dat", DateTimeOffset.UtcNow),
            BackupBundleService.MaximumEntryCount + 1).ToArray();

        await Assert.ThrowsAsync<InvalidDataException>(() => service.CreateAsync(inputs,
            Path.Combine(options.BackupRoot, "too-many.pvb.age"), options, CancellationToken.None));
        Assert.False(Directory.Exists(root));
    }

    private sealed class AgeFixture : IDisposable
    {
        private readonly string _ageExecutable;
        private readonly string _keygenExecutable;
        private readonly string _identityFile;
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "pv-age-test-" + Guid.NewGuid().ToString("N"));
        public string StagingRoot => Path.Combine(Root, "stage");
        public string BackupRoot => Path.Combine(Root, "archive");
        public string Recipient { get; }

        public AgeFixture()
        {
            _ageExecutable = Environment.GetEnvironmentVariable("POCKETVAULT_TEST_AGE_EXECUTABLE")
                ?? throw new XunitException("The age integration test requires POCKETVAULT_TEST_AGE_EXECUTABLE.");
            _keygenExecutable = Path.Combine(Path.GetDirectoryName(_ageExecutable)!, "age-keygen.exe");
            if (!File.Exists(_ageExecutable) || !File.Exists(_keygenExecutable))
                throw new XunitException("The temporary age test tools are unavailable.");
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(StagingRoot);
            Directory.CreateDirectory(BackupRoot);
            _identityFile = GenerateIdentity("identity.txt");
            Recipient = ReadRecipient(_identityFile);
        }

        public X509Certificate2 CreateCertificate()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest("CN=synthetic-pocketvault-backup", key, HashAlgorithmName.SHA256);
            return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        }

        public string WriteFile(byte[] bytes)
        {
            var path = Path.Combine(StagingRoot, Guid.NewGuid().ToString("N") + ".dat");
            File.WriteAllBytes(path, bytes);
            return path;
        }

        public string GenerateIdentity(string name)
        {
            var path = Path.Combine(Root, name);
            var start = new ProcessStartInfo(_keygenExecutable) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("--output");
            start.ArgumentList.Add(path);
            using var process = Process.Start(start) ?? throw new XunitException("The synthetic age key could not be generated.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            Task.WaitAll(stdout, stderr);
            if (process.ExitCode != 0 || !File.Exists(path)) throw new XunitException("The synthetic age key could not be generated.");
            return path;
        }

        public BackupToolOptions Options(X509Certificate2 certificate, string recipient) => new(
            StagingRoot, BackupRoot, _ageExecutable, [recipient], _identityFile,
            certificate.Thumbprint!, new HashSet<string>([certificate.Thumbprint!], StringComparer.OrdinalIgnoreCase),
            null, null, null, RetentionPolicy.Default);

        public BackupBundleService CreateService(X509Certificate2 certificate) => new(new AgeCli(_ageExecutable),
            (_, _) => new X509Certificate2(certificate));

        public void Dispose()
        {
            try { if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true); } catch (IOException) { }
        }

        private static string ReadRecipient(string identityPath)
        {
            var recipientLine = File.ReadLines(identityPath).FirstOrDefault(line => line.StartsWith("# public key: age1", StringComparison.Ordinal));
            return recipientLine?.Split(':', 2).Last().Trim()
                ?? throw new XunitException("The synthetic age identity did not contain a public recipient.");
        }
    }

    private sealed class AgeFactAttribute : FactAttribute
    {
        public AgeFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("POCKETVAULT_TEST_AGE_EXECUTABLE")))
                Skip = "Set POCKETVAULT_TEST_AGE_EXECUTABLE to run tests that require the external age tool.";
        }
    }
}
