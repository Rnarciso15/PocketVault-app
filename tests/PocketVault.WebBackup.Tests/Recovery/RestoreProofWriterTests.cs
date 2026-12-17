// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.Json;
using PocketVault.Web.Infrastructure.Auth;
using PocketVault.WebBackup.Recovery;

namespace PocketVault.WebBackup.Tests.Recovery;

public sealed class RestoreProofWriterTests
{
    private static readonly string Fingerprint = DatabaseFingerprint.Compute(["legacy|a|2026-11-01T00:00:00.0000000+00:00", "ef|b"]);

    [Fact]
    public void The_fingerprint_rule_is_identical_to_the_one_the_migration_gate_compares_with()
    {
        var lines = new[] { "legacy|20261110_x|2026-11-10T08:30:00.0000000+00:00", "ef|20261111000000_LegacySchemaBaseline" };
        Assert.Equal("266E3B1099FF8C16D0B02D090EB2C427A0EA5CEE91FB8B20FBD847371F697412", DatabaseFingerprint.Compute(lines));
        Assert.Equal(DatabaseFingerprint.Compute(lines), MigrationDatabaseFingerprint.Compute(lines));
        var applied = new DateTimeOffset(2026, 11, 10, 9, 30, 0, TimeSpan.FromHours(1));
        Assert.Equal(DatabaseFingerprint.LegacyLine("m", applied), MigrationDatabaseFingerprint.LegacyLine("m", applied));
        Assert.Equal(DatabaseFingerprint.EfLine("m"), MigrationDatabaseFingerprint.EfLine("m"));
    }

    [Fact]
    public async Task The_proof_binds_the_exact_bundle_bytes_the_evidence_ages_and_carries_no_environment_details()
    {
        var directory = Directory.CreateTempSubdirectory("pv-restore-proof-");
        try
        {
            var (bundle, content) = await NewBundleAsync(directory, "web-backup-20261112T101500123Z.pvb.age");
            var verified = new DateTimeOffset(2026, 11, 12, 10, 20, 0, TimeSpan.Zero);
            var evidence = new RestoreProofEvidence(new DateTimeOffset(2026, 11, 12, 10, 15, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 12, 9, 0, 0, TimeSpan.Zero), Fingerprint);

            var path = await RestoreProofWriter.WriteAsync(bundle, verified, evidence, Convert.ToHexString(SHA256.HashData(content)), CancellationToken.None);

            Assert.Equal(bundle + ".restore-proof.json", path);
            Assert.False(File.Exists(path + ".part"));
            using var json = JsonDocument.Parse(await File.ReadAllBytesAsync(path));
            var root = json.RootElement;
            Assert.Equal(2, root.GetProperty("proofVersion").GetInt32());
            Assert.Equal("web-backup-20261112T101500123Z.pvb.age", root.GetProperty("bundleFileName").GetString());
            Assert.Equal(Convert.ToHexString(SHA256.HashData(content)), root.GetProperty("bundleSha256").GetString());
            Assert.Equal(4096, root.GetProperty("bundleBytes").GetInt64());
            Assert.Equal(verified, root.GetProperty("verifiedUtc").GetDateTimeOffset());
            Assert.True(root.GetProperty("recoveryValidated").GetBoolean());
            Assert.Equal(evidence.ManifestCreatedUtc, root.GetProperty("manifestCreatedUtc").GetDateTimeOffset());
            Assert.Equal(evidence.SqlExportSourceUtc, root.GetProperty("sqlExportSourceUtc").GetDateTimeOffset());
            Assert.Equal(Fingerprint, root.GetProperty("databaseFingerprint").GetString());
            Assert.Equal(9, root.EnumerateObject().Count());
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task A_bundle_that_changes_during_the_verification_gets_no_proof()
    {
        var directory = Directory.CreateTempSubdirectory("pv-restore-proof-");
        try
        {
            var (bundle, content) = await NewBundleAsync(directory, "web-backup-20261112T101500123Z.pvb.age");
            var before = Convert.ToHexString(SHA256.HashData(content));
            content[0] ^= 0xFF;
            await File.WriteAllBytesAsync(bundle, content);

            await Assert.ThrowsAsync<InvalidDataException>(() => RestoreProofWriter.WriteAsync(bundle, DateTimeOffset.UtcNow,
                new(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, Fingerprint), before, CancellationToken.None));
            Assert.False(File.Exists(bundle + ".restore-proof.json"));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task A_missing_bundle_writes_no_proof()
    {
        var directory = Directory.CreateTempSubdirectory("pv-restore-proof-");
        try
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => RestoreProofWriter.WriteAsync(
                Path.Combine(directory.FullName, "web-backup-20261112T101500123Z.pvb.age"), DateTimeOffset.UtcNow,
                new(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, Fingerprint), new string('0', 64), CancellationToken.None));
            Assert.Empty(Directory.GetFiles(directory.FullName));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task What_the_writer_produces_is_accepted_by_the_real_migration_gate_and_a_flipped_byte_is_not()
    {
        var directory = Directory.CreateTempSubdirectory("pv-restore-proof-");
        try
        {
            var now = DateTimeOffset.UtcNow;
            var name = "web-backup-" + now.AddMinutes(-20).ToString("yyyyMMdd'T'HHmmssfff'Z'", System.Globalization.CultureInfo.InvariantCulture) + ".pvb.age";
            var (bundle, content) = await NewBundleAsync(directory, name);
            var evidence = new RestoreProofEvidence(now.AddMinutes(-25), now.AddHours(-1), Fingerprint);
            var proof = await RestoreProofWriter.WriteAsync(bundle, now.AddMinutes(-10), evidence, Convert.ToHexString(SHA256.HashData(content)), CancellationToken.None);

            ProductionMigrationBackupGate.Validate(proof, now, Fingerprint);
            var otherDatabase = Assert.Throws<ProductionMigrationBackupGateException>(() =>
                ProductionMigrationBackupGate.Validate(proof, now, DatabaseFingerprint.Compute(["legacy|other|2026-11-02T00:00:00.0000000+00:00"])));
            Assert.Equal("database-mismatch", otherDatabase.ReasonCode);
            Assert.Equal("proof-stale", Assert.Throws<ProductionMigrationBackupGateException>(() =>
                ProductionMigrationBackupGate.Validate(proof, now.AddDays(2), Fingerprint)).ReasonCode);

            content[10] ^= 0x01;
            await File.WriteAllBytesAsync(bundle, content);
            Assert.Equal("bundle-mismatch", Assert.Throws<ProductionMigrationBackupGateException>(() =>
                ProductionMigrationBackupGate.Validate(proof, now, Fingerprint)).ReasonCode);
        }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task<(string Path, byte[] Content)> NewBundleAsync(DirectoryInfo directory, string name)
    {
        var bundle = Path.Combine(directory.FullName, name);
        var content = RandomNumberGenerator.GetBytes(4096);
        await File.WriteAllBytesAsync(bundle, content);
        return (bundle, content);
    }
}
