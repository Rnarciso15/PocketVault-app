// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Reflection;
using PocketVault.WebBackup.Commands;
using PocketVault.WebBackup.Configuration;
using PocketVault.WebBackup.Operations;

namespace PocketVault.WebBackup.Tests.Operations;

public sealed class BackupToolRunnerTests
{
    [Fact]
    public async Task Audit_export_rejects_missing_age_identity_before_creating_operation_directories()
    {
        var root = Path.Combine(Path.GetTempPath(), "PocketVaultAuditPreflight_" + Guid.NewGuid().ToString("N"));
        var options = new BackupToolOptions(
            Path.Combine(root, "staging"),
            Path.Combine(root, "backup"),
            typeof(BackupToolRunner).Assembly.Location,
            ["age1synthetic"],
            null,
            new string('A', 40),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            null,
            "Server=synthetic;Database=does-not-exist;Password=synthetic-only",
            null,
            RetentionPolicy.Default,
            Path.Combine(root, "audit"),
            "Server=synthetic-source;Database=does-not-exist;Password=synthetic-only");

        var failure = await Assert.ThrowsAsync<BackupToolConfigurationException>(() =>
            new BackupToolRunner().RunAsync(BackupCommand.AuditExport, apply: false, options, CancellationToken.None));

        Assert.Equal("AGE_IDENTITY_REQUIRED", failure.Code);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void Audit_archive_summary_contains_only_package_name_and_aggregate_count()
    {
        var formatter = typeof(BackupToolRunner).GetMethod("FormatAuditArchiveSuccess",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(formatter);

        var summary = Assert.IsType<string>(formatter!.Invoke(null, ["admin-auth-audit-synthetic.pvb.age", 12L]));

        Assert.Contains("admin-auth-audit-synthetic.pvb.age", summary, StringComparison.Ordinal);
        Assert.Contains("rows=12", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic-event-type", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("00000000-0000-0000-0000-000000000001", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("00112233445566778899AABBCCDDEEFF", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("Server=synthetic;Password=synthetic-only", summary, StringComparison.Ordinal);
    }
}
