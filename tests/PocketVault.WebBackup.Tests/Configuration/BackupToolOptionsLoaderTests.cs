// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using PocketVault.WebBackup.Configuration;

namespace PocketVault.WebBackup.Tests.Configuration;

public sealed class BackupToolOptionsLoaderTests
{
    [Fact]
    public void Missing_host_key_pin_is_rejected_without_echoing_configuration_values()
    {
        using var fixture = new ConfigurationFixture();
        const string marker = "synthetic-secret-marker-never-log";
        var configurationPath = fixture.WriteConfiguration(fixture.CreateConfiguration(sftpHostKey: null, sftpUsername: marker));

        var exception = Assert.Throws<BackupToolConfigurationException>(() => BackupToolOptionsLoader.Load(configurationPath, new Dictionary<string, string?>()));

        Assert.Equal("SFTP_HOST_KEY_REQUIRED", exception.Code);
        Assert.DoesNotContain(marker, exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Malformed_configuration_is_reported_without_echoing_file_contents()
    {
        using var fixture = new ConfigurationFixture();
        const string marker = "synthetic-secret-marker-never-log";
        var configurationPath = fixture.WriteConfiguration("{\"password\":\"" + marker + "\"");

        var exception = Assert.Throws<BackupToolConfigurationException>(() => BackupToolOptionsLoader.Load(configurationPath, new Dictionary<string, string?>()));

        Assert.Equal("CONFIG_INVALID", exception.Code);
        Assert.DoesNotContain(marker, exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Overlapping_staging_and_backup_paths_are_rejected()
    {
        using var fixture = new ConfigurationFixture();
        var configurationPath = fixture.WriteConfiguration(fixture.CreateConfiguration(stagingRoot: "data", backupRoot: "data/backups"));

        var exception = Assert.Throws<BackupToolConfigurationException>(() => BackupToolOptionsLoader.Load(configurationPath, new Dictionary<string, string?>()));

        Assert.Equal("PATHS_OVERLAP", exception.Code);
    }

    [Fact]
    public void Invalid_recipient_and_untrusted_signer_are_rejected()
    {
        using var fixture = new ConfigurationFixture();
        var configurationPath = fixture.WriteConfiguration(fixture.CreateConfiguration(ageRecipients: ["not-an-age-recipient"], trustedSigners: []));

        var exception = Assert.Throws<BackupToolConfigurationException>(() => BackupToolOptionsLoader.Load(configurationPath, new Dictionary<string, string?>()));

        Assert.Equal("AGE_RECIPIENT_REQUIRED", exception.Code);
    }

    [Fact]
    public void Audit_export_options_load_without_sftp()
    {
        using var fixture = new ConfigurationFixture();
        var configurationPath = fixture.WriteConfiguration(fixture.CreateConfiguration(includeSftp: false, auditArchiveRoot: "audit"));

        var options = BackupToolOptionsLoader.Load(configurationPath, new Dictionary<string, string?>
        {
            ["POCKETVAULT_ADMIN_AUDIT_SOURCE_SQL_CONNECTION_STRING"] = "Server=synthetic.invalid;Database=PocketVaultAuditTest"
        });

        Assert.Null(options.Sftp);
        Assert.Equal(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(configurationPath)!, "audit")),
            ReadOption(options, "AdminAuditArchiveRoot"));
        Assert.Equal("Server=synthetic.invalid;Database=PocketVaultAuditTest",
            ReadOption(options, "AdminAuditSourceConnectionString"));
    }

    [Fact]
    public void Audit_archive_root_must_not_overlap_staging_or_backup()
    {
        using var fixture = new ConfigurationFixture();
        var configurationPath = fixture.WriteConfiguration(fixture.CreateConfiguration(
            stagingRoot: "data", backupRoot: "backups", auditArchiveRoot: "data/audit"));

        var exception = Assert.Throws<BackupToolConfigurationException>(() =>
            BackupToolOptionsLoader.Load(configurationPath, new Dictionary<string, string?>()));

        Assert.Equal("PATHS_OVERLAP", exception.Code);
    }

    [Fact]
    public void Audit_source_connection_comes_only_from_environment()
    {
        using var fixture = new ConfigurationFixture();
        const string marker = "synthetic-audit-source-connection-marker";
        var configurationPath = fixture.WriteConfiguration(fixture.CreateConfiguration());
        var options = BackupToolOptionsLoader.Load(configurationPath, new Dictionary<string, string?>
        {
            ["POCKETVAULT_ADMIN_AUDIT_SOURCE_SQL_CONNECTION_STRING"] = marker
        });
        Assert.Equal(marker, ReadOption(options, "AdminAuditSourceConnectionString"));

        var secretInFile = fixture.WriteConfiguration(fixture.CreateConfiguration(sourceConnectionString: marker));
        var exception = Assert.Throws<BackupToolConfigurationException>(() =>
            BackupToolOptionsLoader.Load(secretInFile, new Dictionary<string, string?>()));
        Assert.Equal("CONFIG_INVALID", exception.Code);
        Assert.DoesNotContain(marker, exception.ToString(), StringComparison.Ordinal);
    }

    private static object? ReadOption(BackupToolOptions options, string name) =>
        options.GetType().GetProperty(name)?.GetValue(options);

    private sealed class ConfigurationFixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "PocketVaultBackupTest_" + Guid.NewGuid().ToString("N"));

        public ConfigurationFixture() => Directory.CreateDirectory(_root);

        public string CreateConfiguration(
            string stagingRoot = "stage",
            string backupRoot = "backups",
            string? sftpHostKey = "SHA256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            string sftpUsername = "synthetic-operator",
            string[]? ageRecipients = null,
            string[]? trustedSigners = null,
            string? auditArchiveRoot = null,
            bool includeSftp = true,
            string? sourceConnectionString = null)
        {
            object? sftp = includeSftp ? new
            {
                host = "backup.invalid",
                port = 22,
                username = sftpUsername,
                remoteRoot = "/backups",
                hostKeySha256 = sftpHostKey,
                privateKeyFile = "synthetic-id_ed25519"
            } : null;
            var paths = new Dictionary<string, object?>
            {
                ["stagingRoot"] = stagingRoot,
                ["backupRoot"] = backupRoot
            };
            if (auditArchiveRoot is not null) paths["auditArchiveRoot"] = auditArchiveRoot;

            var config = new Dictionary<string, object?>
            {
                ["paths"] = paths,
                ["ageExecutable"] = "age.exe",
                ["security"] = new
                {
                    ageRecipients = ageRecipients ?? ["age1syntheticrecipient"],
                    signingCertificateThumbprint = new string('A', 40),
                    trustedSignerThumbprints = trustedSigners ?? [new string('A', 40)]
                },
                ["sftp"] = sftp
            };
            if (sourceConnectionString is not null) config["sourceConnectionString"] = sourceConnectionString;
            return JsonSerializer.Serialize(config);
        }

        public string WriteConfiguration(string json)
        {
            var path = Path.Combine(_root, "backup.json");
            File.WriteAllText(path, json);
            return path;
        }

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
    }
}
