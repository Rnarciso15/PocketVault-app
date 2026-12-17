// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.WebBackup.Configuration;

public sealed record BackupToolOptions(
    string StagingRoot,
    string BackupRoot,
    string AgeExecutable,
    IReadOnlyList<string> AgeRecipients,
    string? AgeIdentityFile,
    string SigningCertificateThumbprint,
    IReadOnlySet<string> TrustedSignerThumbprints,
    SftpSourceOptions? Sftp,
    string? SqlServerConnectionString,
    Uri? DiscordWebhook,
    RetentionPolicy Retention,
    string? AdminAuditArchiveRoot = null,
    string? AdminAuditSourceConnectionString = null);

public sealed record SftpSourceOptions(
    string Host,
    int Port,
    string Username,
    string RemoteRoot,
    string HostKeySha256,
    string PrivateKeyFile,
    int TimeoutSeconds = 30,
    int MaxRetries = 3,
    int RetryDelayMilliseconds = 500,
    long MaxFileBytes = 1_099_511_627_776);

public sealed record RetentionPolicy(int Daily, int Weekly, int Monthly)
{
    public static RetentionPolicy Default { get; } = new(7, 4, 3);
}

public sealed class BackupToolConfigurationException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
