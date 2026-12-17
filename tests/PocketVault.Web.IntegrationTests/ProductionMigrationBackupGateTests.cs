// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using PocketVault.Web.Infrastructure.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>ADR-0076 (ruling 2026-11-12): a migração sobre uma base existente exige prova recente, ligada ao bundle e à base alvo.</summary>
public sealed class ProductionMigrationBackupGateTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 12, 12, 0, 0, TimeSpan.Zero);
    private static readonly string Fingerprint = MigrationDatabaseFingerprint.Compute(["legacy|a|2026-11-01T00:00:00.0000000+00:00", "ef|b"]);
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("pv-migration-gate-");

    public void Dispose()
    {
        foreach (var junction in _directory.EnumerateDirectories("junction-*")) junction.Delete();
        _directory.Delete(recursive: true);
    }

    [Fact]
    public void The_fingerprint_matches_the_shared_test_vector_with_the_backup_tool()
    {
        // Mesmo vetor em PocketVault.WebBackup.Tests: as duas implementações têm de coincidir.
        Assert.Equal(64, Fingerprint.Length);
        Assert.Equal(
            MigrationDatabaseFingerprint.Compute(["ef|20261111000000_LegacySchemaBaseline", MigrationDatabaseFingerprint.LegacyLine("20261110_x", new DateTimeOffset(2026, 11, 10, 8, 30, 0, TimeSpan.Zero))]),
            MigrationDatabaseFingerprint.Compute(["legacy|20261110_x|2026-11-10T08:30:00.0000000+00:00", "ef|20261111000000_LegacySchemaBaseline"]));
        Assert.Equal(VectorHash, MigrationDatabaseFingerprint.Compute(["legacy|20261110_x|2026-11-10T08:30:00.0000000+00:00", "ef|20261111000000_LegacySchemaBaseline"]));
    }

    private const string VectorHash = "266E3B1099FF8C16D0B02D090EB2C427A0EA5CEE91FB8B20FBD847371F697412";

    [Fact]
    public void A_fresh_proof_bound_to_the_bundle_and_the_target_database_is_accepted() =>
        ProductionMigrationBackupGate.Validate(WriteProof(), Now, Fingerprint);

    [Fact]
    public void Missing_or_unqualified_proofs_are_rejected_with_stable_reason_codes()
    {
        AssertReason("proof-missing", null, Fingerprint);
        AssertReason("proof-missing", "", Fingerprint);
        AssertReason("proof-missing", Path.Combine(_directory.FullName, "web-backup-20261112T100000000Z.pvb.age.restore-proof.json"), Fingerprint);
        AssertReason("unsafe-path", "relative.pvb.age.restore-proof.json", Fingerprint);
        AssertReason("unsafe-path", Path.Combine(_directory.FullName, "other.json"), Fingerprint);
    }

    [Fact]
    public void Tampering_with_the_same_size_a_stale_input_or_an_unvalidated_proof_are_rejected()
    {
        var tampered = WriteProof(bundleStamp: "20261112T100000001Z");
        var bundlePath = tampered[..^".restore-proof.json".Length];
        var bytes = File.ReadAllBytes(bundlePath);
        bytes[0] ^= 0xFF;
        File.WriteAllBytes(bundlePath, bytes);
        Assert.Equal(512, new FileInfo(bundlePath).Length);
        AssertReason("bundle-mismatch", tampered, Fingerprint);

        AssertReason("proof-stale", WriteProof(bundleStamp: "20261112T100000002Z", verified: Now.AddHours(-25)), Fingerprint);
        AssertReason("proof-stale", WriteProof(bundleStamp: "20261110T100000003Z", verified: Now.AddMinutes(-1)), Fingerprint);
        AssertReason("proof-stale", WriteProof(bundleStamp: "20261112T100000004Z", verified: Now.AddHours(1)), Fingerprint);
        AssertReason("proof-stale", WriteProof(bundleStamp: "20261112T100000005Z", manifestCreated: Now.AddDays(-3)), Fingerprint);
        AssertReason("proof-stale", WriteProof(bundleStamp: "20261112T100000006Z", sqlExport: Now.AddDays(-2)), Fingerprint);
        AssertReason("proof-invalid", WriteProof(bundleStamp: "20261112T110000007Z", verified: Now.AddHours(-2)), Fingerprint);
        AssertReason("proof-invalid", WriteProof(bundleStamp: "20261112T100000008Z", recoveryValidated: false), Fingerprint);
        AssertReason("proof-invalid", WriteProof(bundleStamp: "20261112T100000009Z", version: 1), Fingerprint);
        AssertReason("proof-invalid", WriteProof(bundleStamp: "20261112T100000010Z", fingerprint: "zz"), Fingerprint);
    }

    [Fact]
    public void A_proof_for_another_database_is_rejected_before_any_ddl()
    {
        var proof = WriteProof();
        AssertReason("database-mismatch", proof, MigrationDatabaseFingerprint.Compute(["legacy|other|2026-11-02T00:00:00.0000000+00:00"]));
        AssertReason("database-mismatch", proof, null);
    }

    [Fact]
    public void A_proof_that_points_outside_its_directory_or_to_a_different_name_is_rejected()
    {
        var proof = WriteProof(bundleStamp: "20261112T100000007Z");
        File.WriteAllText(proof, File.ReadAllText(proof).Replace("web-backup-20261112T100000007Z.pvb.age", "..\\\\web-backup-20261112T100000007Z.pvb.age", StringComparison.Ordinal));
        AssertReason("unsafe-path", proof, Fingerprint);

        var renamed = Path.Combine(_directory.FullName, "web-backup-20261112T100000008Z.pvb.age.restore-proof.json");
        File.Copy(WriteProof(bundleStamp: "20261112T100000009Z"), renamed);
        AssertReason("unsafe-path", renamed, Fingerprint);
    }

    [Fact]
    public void A_junction_in_the_proof_path_is_rejected_as_unsafe()
    {
        var real = Directory.CreateDirectory(Path.Combine(_directory.FullName, "real"));
        var proof = WriteProof(bundleStamp: "20261112T100000011Z", directory: real.FullName);
        var junction = Path.Combine(_directory.FullName, "junction-" + Guid.NewGuid().ToString("N"));
        using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{real.FullName}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!)
            mklink.WaitForExit();
        Assert.True(Directory.Exists(junction), "the test needs directory junctions");

        AssertReason("unsafe-path", Path.Combine(junction, Path.GetFileName(proof)), Fingerprint);
        ProductionMigrationBackupGate.Validate(proof, Now, Fingerprint);
    }

    [Fact]
    public void Rejections_never_leak_paths_hashes_or_fingerprints()
    {
        var failure = Assert.Throws<ProductionMigrationBackupGateException>(() => ProductionMigrationBackupGate.Validate(
            Path.Combine(_directory.FullName, "web-backup-20261112T100000010Z.pvb.age.restore-proof.json"), Now, Fingerprint));

        Assert.DoesNotContain(_directory.Name, failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Fingerprint, failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Production", "Server=(localdb)\\x;Database=d", false)]
    [InlineData("Staging", "Server=localhost;Database=d", false)]
    [InlineData("", "Server=localhost;Database=d", false)]
    [InlineData(null, "Server=localhost;Database=d", false)]
    [InlineData("Development", "Server=db.example.invalid;Database=d", false)]
    [InlineData("Testing", "Server=tcp:db.example.invalid,1433;Database=d", false)]
    [InlineData("Development", "Server=(localdb)\\MSSQLLocalDB;Database=d", true)]
    [InlineData("Testing", "Server=localhost,1433;Database=d", true)]
    [InlineData("Testing", "Server=127.0.0.1;Database=d", true)]
    [InlineData("Testing", "Server=.\\SQLEXPRESS;Database=d", true)]
    public void Only_an_explicit_allow_list_of_environment_and_local_server_skips_the_proof(string? environment, string connection, bool exempt) =>
        Assert.Equal(exempt, SqlServerSchemaMigrationCommand.IsBackupProofExempt(environment, connection));

    [Fact]
    public async Task The_migration_command_refuses_an_existing_database_without_proof_before_any_ddl_but_not_a_fresh_one()
    {
        await using var existing = new SqlServerDisposableFixture();
        await existing.InitializeAsync();
        await using (var connection = await SqlServerTestConnection.OpenAsync(existing))
        {
            await using var create = connection.CreateCommand();
            create.CommandText = "CREATE TABLE dbo.preexisting_probe(x int NOT NULL);";
            await create.ExecuteNonQueryAsync();
        }

        var failure = await Assert.ThrowsAsync<ProductionMigrationBackupGateException>(() => SqlServerSchemaMigrationCommand.RunAsync(
            existing.ConnectionString, "Production", backupProofPath: null, new FixedTime(Now)));
        Assert.Equal("proof-missing", failure.ReasonCode);
        Assert.Equal(1, await CountTablesAsync(existing));

        await using var fresh = new SqlServerDisposableFixture();
        await fresh.InitializeAsync();
        Assert.Equal("not-required-empty", await SqlServerSchemaMigrationCommand.RunAsync(fresh.ConnectionString, "Production", null, new FixedTime(Now)));
        Assert.Equal(SqlServerSchemaContract.RequiredTableNames.Count, await CountTablesAsync(fresh));
    }

    [Fact]
    public async Task The_migration_command_binds_the_proof_to_the_target_database_and_reports_the_status()
    {
        await using var fixture = new SqlServerDisposableFixture();
        await fixture.InitializeAsync();
        Assert.Equal("not-required-environment", await SqlServerSchemaMigrationCommand.RunAsync(fixture.ConnectionString, "Testing", null, new FixedTime(Now)));
        string fingerprint;
        await using (var connection = await SqlServerTestConnection.OpenAsync(fixture))
            fingerprint = await MigrationDatabaseFingerprint.ReadAsync(connection, default);

        Assert.Equal("validated", await SqlServerSchemaMigrationCommand.RunAsync(fixture.ConnectionString, "Production", WriteProof(fingerprint: fingerprint), new FixedTime(Now)));
        var other = await Assert.ThrowsAsync<ProductionMigrationBackupGateException>(() => SqlServerSchemaMigrationCommand.RunAsync(
            fixture.ConnectionString, "Production", WriteProof(bundleStamp: "20261112T100000012Z"), new FixedTime(Now)));
        Assert.Equal("database-mismatch", other.ReasonCode);
        var stale = await Assert.ThrowsAsync<ProductionMigrationBackupGateException>(() => SqlServerSchemaMigrationCommand.RunAsync(
            fixture.ConnectionString, "Production", WriteProof(bundleStamp: "20261112T100000013Z", verified: Now.AddDays(-3), fingerprint: fingerprint), new FixedTime(Now)));
        Assert.Equal("proof-stale", stale.ReasonCode);
    }

    [Fact]
    public async Task The_storage_recount_applies_the_same_proof_gate_before_any_write()
    {
        await using var fixture = new SqlServerDisposableFixture();
        await fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(fixture.ConnectionString)).MigrateAsync();
        await AccountDeletionTestData.ScalarAsync(fixture, "UPDATE dbo.cloud_storage_usage SET used_bytes=5 WHERE singleton=1; SELECT 0;");
        string fingerprint;
        await using (var connection = await SqlServerTestConnection.OpenAsync(fixture))
            fingerprint = await MigrationDatabaseFingerprint.ReadAsync(connection, default);

        var missing = await Assert.ThrowsAsync<ProductionMigrationBackupGateException>(() => SqlServerCloudStorageRecountCommand.RunAsync(
            fixture.ConnectionString, @"CONTOSO\operator", new FixedTime(Now), "Production", null));
        Assert.Equal("proof-missing", missing.ReasonCode);
        var foreign = await Assert.ThrowsAsync<ProductionMigrationBackupGateException>(() => SqlServerCloudStorageRecountCommand.RunAsync(
            fixture.ConnectionString, @"CONTOSO\operator", new FixedTime(Now), "Production", WriteProof(bundleStamp: "20261112T100000021Z")));
        Assert.Equal("database-mismatch", foreign.ReasonCode);
        Assert.Equal(5, await AccountDeletionTestData.ScalarAsync(fixture, "SELECT CONVERT(int,used_bytes) FROM dbo.cloud_storage_usage WHERE singleton=1;"));
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(fixture, "SELECT COUNT(*) FROM dbo.beta_access_audit WHERE detail LIKE N'storage-recount%';"));

        var done = await SqlServerCloudStorageRecountCommand.RunAsync(fixture.ConnectionString, @"CONTOSO\operator", new FixedTime(Now), "Production",
            WriteProof(bundleStamp: "20261112T100000022Z", fingerprint: fingerprint));
        Assert.Equal("validated", done.BackupProof);
        Assert.Equal(0, await AccountDeletionTestData.ScalarAsync(fixture, "SELECT CONVERT(int,used_bytes) FROM dbo.cloud_storage_usage WHERE singleton=1;"));
        Assert.Equal(1, await AccountDeletionTestData.ScalarAsync(fixture, "SELECT COUNT(*) FROM dbo.beta_access_audit WHERE detail LIKE N'storage-recount%';"));
    }

    [Theory]
    [InlineData(@"CONTOSO\ana", @"CONTOSO\ana")]
    [InlineData("", "unknown")]
    [InlineData("   ", "unknown")]
    public void The_audit_operator_label_keeps_a_clean_name_unchanged(string raw, string expected) =>
        Assert.Equal(expected, SqlServerCloudStorageRecountCommand.OperatorLabel(raw));

    [Fact]
    public void Operators_whose_names_are_changed_by_sanitising_or_truncation_never_share_a_label()
    {
        var longA = new string('a', 70) + "-one";
        var longB = new string('a', 70) + "-two";
        var accentedA = @"José\ana";
        var accentedB = @"Josè\ana";

        var labels = new[] { longA, longB, accentedA, accentedB, "semi;colon=x" }.Select(SqlServerCloudStorageRecountCommand.OperatorLabel).ToList();

        Assert.Equal(labels.Count, labels.Distinct(StringComparer.Ordinal).Count());
        Assert.All(labels, label => Assert.Matches(@"^[A-Za-z0-9\\._~-]{1,80}$", label));
    }

    [Fact]
    public async Task The_pre_migration_backup_check_runs_under_the_schema_lock()
    {
        await using var fixture = new SqlServerDisposableFixture();
        await fixture.InitializeAsync();
        var migrator = new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(fixture.ConnectionString));

        await migrator.MigrateAsync(async (_, cancellationToken) =>
        {
            await using var competingConnection = await SqlServerTestConnection.OpenAsync(fixture);
            Assert.False(await SqlServerAuthSchemaMigrator.TryAcquireLockAsync(
                competingConnection, exclusive: true, timeoutMs: 0, cancellationToken));
        });
    }

    [Fact]
    public async Task Program_composition_requires_the_proof_in_production_prints_the_status_and_allows_only_the_allow_list()
    {
        await using var fixture = new SqlServerDisposableFixture();
        await fixture.InitializeAsync();
        await using (var connection = await SqlServerTestConnection.OpenAsync(fixture))
        {
            await using var create = connection.CreateCommand();
            create.CommandText = "CREATE TABLE dbo.preexisting_probe(x int NOT NULL);";
            await create.ExecuteNonQueryAsync();
        }

        var production = await RunMigrationProcessAsync(fixture.ConnectionString, "Production");
        Assert.NotEqual(0, production.ExitCode);
        Assert.Contains("backup_proof=rejected reason=proof-missing", production.Output, StringComparison.Ordinal);
        Assert.Equal(1, await CountTablesAsync(fixture));

        var unknown = await RunMigrationProcessAsync(fixture.ConnectionString, "Staging");
        Assert.NotEqual(0, unknown.ExitCode);
        Assert.Contains("backup_proof=rejected", unknown.Output, StringComparison.Ordinal);
        Assert.Equal(1, await CountTablesAsync(fixture));

        // Lista de permissão: Testing + LocalDB dispensa a prova e a linha de estado diz-o.
        await using (var connection = await SqlServerTestConnection.OpenAsync(fixture))
        {
            await using var drop = connection.CreateCommand();
            drop.CommandText = "DROP TABLE dbo.preexisting_probe;";
            await drop.ExecuteNonQueryAsync();
        }
        var testing = await RunMigrationProcessAsync(fixture.ConnectionString, "Testing");
        Assert.Contains("backup_proof=not-required-environment", testing.Output, StringComparison.Ordinal);
    }

    private static async Task<(int ExitCode, string Output)> RunMigrationProcessAsync(string connectionString, string environment)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }
        };
        process.StartInfo.ArgumentList.Add(typeof(Program).Assembly.Location);
        process.StartInfo.ArgumentList.Add("--migrate-schema");
        process.StartInfo.Environment["DOTNET_ENVIRONMENT"] = environment;
        process.StartInfo.Environment["ASPNETCORE_ENVIRONMENT"] = environment;
        process.StartInfo.Environment["ConnectionStrings__PocketVaultAuthMigration"] = connectionString;
        process.StartInfo.Environment.Remove("PocketVault__Migration__BackupProofPath");
        Assert.True(process.Start());
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(120)); }
        catch (TimeoutException) { process.Kill(entireProcessTree: true); throw; }
        return (process.ExitCode, (await stdout) + (await stderr));
    }

    private static async Task<int> CountTablesAsync(SqlServerDisposableFixture fixture)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0;";
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static void AssertReason(string reason, string? proofPath, string? fingerprint)
    {
        var failure = Assert.Throws<ProductionMigrationBackupGateException>(() => ProductionMigrationBackupGate.Validate(proofPath, Now, fingerprint));
        Assert.Equal(reason, failure.ReasonCode);
    }

    private string WriteProof(string bundleStamp = "20261112T100000000Z", DateTimeOffset? verified = null, bool recoveryValidated = true,
        DateTimeOffset? manifestCreated = null, DateTimeOffset? sqlExport = null, string? fingerprint = null, int version = 2, string? directory = null)
    {
        var folder = directory ?? _directory.FullName;
        var name = $"web-backup-{bundleStamp}.pvb.age";
        var bundle = Path.Combine(folder, name);
        var content = RandomNumberGenerator.GetBytes(512);
        File.WriteAllBytes(bundle, content);
        string Iso(DateTimeOffset value) => value.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        var proof = new
        {
            proofVersion = version,
            bundleFileName = name,
            bundleSha256 = Convert.ToHexString(SHA256.HashData(content)),
            bundleBytes = (long)content.Length,
            verifiedUtc = Iso(verified ?? Now.AddMinutes(-30)),
            recoveryValidated,
            manifestCreatedUtc = Iso(manifestCreated ?? Now.AddHours(-3)),
            sqlExportSourceUtc = Iso(sqlExport ?? Now.AddHours(-3)),
            databaseFingerprint = fingerprint ?? Fingerprint
        };
        var path = bundle + ".restore-proof.json";
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(proof));
        return path;
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
