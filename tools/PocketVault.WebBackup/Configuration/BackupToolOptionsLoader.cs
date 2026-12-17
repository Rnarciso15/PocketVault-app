// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PocketVault.WebBackup.Configuration;

public static partial class BackupToolOptionsLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static BackupToolOptions Load(string configurationPath, IReadOnlyDictionary<string, string?> environment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configurationPath);
        ArgumentNullException.ThrowIfNull(environment);

        ConfigurationFile config;
        try
        {
            var json = File.ReadAllText(configurationPath);
            config = JsonSerializer.Deserialize<ConfigurationFile>(json, JsonOptions)
                ?? throw Invalid("CONFIG_INVALID", "The backup configuration is empty or invalid.");
        }
        catch (BackupToolConfigurationException) { throw; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            throw Invalid("CONFIG_INVALID", "The backup configuration could not be read or parsed.");
        }

        var sftpFile = config.Sftp;
        if (sftpFile is not null)
        {
            var hostKey = Get(environment, "POCKETVAULT_BACKUP_SFTP_HOST_KEY_SHA256") ?? sftpFile.HostKeySha256;
            if (string.IsNullOrWhiteSpace(hostKey) || !HostFingerprintRegex().IsMatch(hostKey))
                throw Invalid("SFTP_HOST_KEY_REQUIRED", "A valid pinned SFTP host-key fingerprint is required.");

            if (string.IsNullOrWhiteSpace(sftpFile.Host) || string.IsNullOrWhiteSpace(sftpFile.Username)
                || sftpFile.Port is < 1 or > 65535 || !IsSafeRemoteRoot(sftpFile.RemoteRoot)
                || string.IsNullOrWhiteSpace(sftpFile.PrivateKeyFile)
                || sftpFile.TimeoutSeconds is < 1 or > 300
                || sftpFile.MaxRetries is < 0 or > 5
                || sftpFile.RetryDelayMilliseconds is < 0 or > 10_000
                || sftpFile.MaxFileBytes is < 1 or > 1_099_511_627_776)
                throw Invalid("SFTP_CONFIG_INVALID", "The SFTP source configuration is invalid.");
        }

        var security = config.Security ?? throw Invalid("SECURITY_CONFIG_REQUIRED", "Backup cryptography configuration is required.");
        var recipients = security.AgeRecipients ?? [];
        if (recipients.Count == 0 || recipients.Any(value => string.IsNullOrWhiteSpace(value) || !value.StartsWith("age1", StringComparison.Ordinal) || value.Length > 4096))
            throw Invalid("AGE_RECIPIENT_REQUIRED", "At least one valid age recipient is required.");

        var trusted = security.TrustedSignerThumbprints ?? [];
        if (trusted.Count == 0 || trusted.Any(value => !IsThumbprint(value)))
            throw Invalid("SIGNER_TRUST_REQUIRED", "At least one trusted signing certificate thumbprint is required.");

        if (!IsThumbprint(security.SigningCertificateThumbprint))
            throw Invalid("SIGNER_REQUIRED", "A valid signing certificate thumbprint is required.");

        var paths = config.Paths ?? throw Invalid("PATHS_REQUIRED", "Backup paths are required.");
        var baseDirectory = Path.GetDirectoryName(Path.GetFullPath(configurationPath))!;
        var stagingRoot = ResolvePath(paths.StagingRoot, baseDirectory, "staging");
        var backupRoot = ResolvePath(paths.BackupRoot, baseDirectory, "backup");
        if (PathsOverlap(stagingRoot, backupRoot))
            throw Invalid("PATHS_OVERLAP", "Staging and backup directories must be separate.");
        var auditArchiveRoot = paths.AuditArchiveRoot is null ? null : ResolvePath(paths.AuditArchiveRoot, baseDirectory, "audit archive");
        if (auditArchiveRoot is not null
            && (PathsOverlap(stagingRoot, auditArchiveRoot) || PathsOverlap(backupRoot, auditArchiveRoot)))
            throw Invalid("PATHS_OVERLAP", "The audit archive directory must be separate from staging and backup directories.");

        var ageExecutable = ResolveExecutable(Get(environment, "POCKETVAULT_BACKUP_AGE_EXECUTABLE") ?? config.AgeExecutable, baseDirectory);
        if (string.IsNullOrWhiteSpace(ageExecutable))
            throw Invalid("AGE_EXECUTABLE_REQUIRED", "The supported age executable must be configured.");

        var identity = Get(environment, "POCKETVAULT_BACKUP_AGE_IDENTITY_FILE") ?? security.AgeIdentityFile;
        var signingThumbprint = NormalizeThumbprint(security.SigningCertificateThumbprint!);
        var webhook = ParseWebhook(config.Notifications?.DiscordWebhook);
        var retention = config.Retention is null
            ? RetentionPolicy.Default
            : new RetentionPolicy(config.Retention.Daily, config.Retention.Weekly, config.Retention.Monthly);
        if (retention.Daily is < 1 or > 31 || retention.Weekly is < 1 or > 16 || retention.Monthly is < 1 or > 24)
            throw Invalid("RETENTION_INVALID", "Retention limits are outside supported bounds.");

        SftpSourceOptions? sftp = null;
        if (sftpFile is not null)
        {
            var privateKey = Get(environment, "POCKETVAULT_BACKUP_SFTP_PRIVATE_KEY_FILE") ?? sftpFile.PrivateKeyFile;
            sftp = new SftpSourceOptions(
                sftpFile.Host!, sftpFile.Port, sftpFile.Username!, sftpFile.RemoteRoot!,
                Get(environment, "POCKETVAULT_BACKUP_SFTP_HOST_KEY_SHA256") ?? sftpFile.HostKeySha256!,
                ResolvePath(privateKey, baseDirectory, "SFTP private key"), sftpFile.TimeoutSeconds,
                sftpFile.MaxRetries, sftpFile.RetryDelayMilliseconds, sftpFile.MaxFileBytes);
        }

        return new BackupToolOptions(
            stagingRoot, backupRoot, ageExecutable, recipients.AsReadOnly(),
            identity is null ? null : ResolvePath(identity, baseDirectory, "age identity"),
            signingThumbprint,
            trusted.Select(NormalizeThumbprint).ToHashSet(StringComparer.OrdinalIgnoreCase),
            sftp,
            Get(environment, "POCKETVAULT_BACKUP_SQL_CONNECTION_STRING"), webhook, retention,
            auditArchiveRoot, Get(environment, "POCKETVAULT_ADMIN_AUDIT_SOURCE_SQL_CONNECTION_STRING"));
    }

    private static string? Get(IReadOnlyDictionary<string, string?> environment, string key) =>
        environment.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static string ResolvePath(string? value, string baseDirectory, string label)
    {
        if (string.IsNullOrWhiteSpace(value)) throw Invalid("PATH_REQUIRED", $"A {label} path is required.");
        try { return Path.GetFullPath(value, baseDirectory); }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw Invalid("PATH_INVALID", $"The {label} path is invalid.");
        }
    }

    private static string? ResolveExecutable(string? value, string baseDirectory) =>
        string.IsNullOrWhiteSpace(value) ? null : Path.IsPathFullyQualified(value) ? Path.GetFullPath(value) : ResolvePath(value, baseDirectory, "age executable");

    private static bool IsSafeRemoteRoot(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.StartsWith("/", StringComparison.Ordinal)
        && value.Split('/').All(segment => segment is not ("." or ".."))
        && !value.Contains('\0');

    private static bool PathsOverlap(string left, string right)
    {
        var normalizedLeft = EnsureSeparator(Path.GetFullPath(left));
        var normalizedRight = EnsureSeparator(Path.GetFullPath(right));
        return normalizedLeft.StartsWith(normalizedRight, StringComparison.OrdinalIgnoreCase)
            || normalizedRight.StartsWith(normalizedLeft, StringComparison.OrdinalIgnoreCase);
    }

    private static string EnsureSeparator(string value) => Path.EndsInDirectorySeparator(value) ? value : value + Path.DirectorySeparatorChar;

    private static bool IsThumbprint(string? value) =>
        value is not null && (value.Length is 40 or 64) && ThumbprintRegex().IsMatch(value);

    private static string NormalizeThumbprint(string value) => value.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();

    private static Uri? ParseWebhook(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || uri.Host is not ("discord.com" or "discordapp.com")
            || !uri.AbsolutePath.StartsWith("/api/webhooks/", StringComparison.Ordinal))
            throw Invalid("WEBHOOK_INVALID", "The notification webhook configuration is invalid.");
        return uri;
    }

    private static BackupToolConfigurationException Invalid(string code, string message) => new(code, message);

    [GeneratedRegex("^SHA256:[A-Za-z0-9+/]{43}=?$", RegexOptions.CultureInvariant)]
    private static partial Regex HostFingerprintRegex();

    [GeneratedRegex("^[A-Fa-f0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex ThumbprintRegex();

    private sealed class ConfigurationFile
    {
        public PathFile? Paths { get; init; }
        public SecurityFile? Security { get; init; }
        public SftpFile? Sftp { get; init; }
        public RetentionFile? Retention { get; init; }
        public NotificationFile? Notifications { get; init; }
        public string? AgeExecutable { get; init; }
    }

    private sealed class PathFile
    {
        public string? StagingRoot { get; init; }
        public string? BackupRoot { get; init; }
        public string? AuditArchiveRoot { get; init; }
    }

    private sealed class SecurityFile
    {
        public List<string>? AgeRecipients { get; init; }
        public string? AgeIdentityFile { get; init; }
        public string? SigningCertificateThumbprint { get; init; }
        public List<string>? TrustedSignerThumbprints { get; init; }
    }

    private sealed class SftpFile
    {
        public string? Host { get; init; }
        public int Port { get; init; } = 22;
        public string? Username { get; init; }
        public string? RemoteRoot { get; init; }
        public string? HostKeySha256 { get; init; }
        public string? PrivateKeyFile { get; init; }
        public int TimeoutSeconds { get; init; } = 30;
        public int MaxRetries { get; init; } = 3;
        public int RetryDelayMilliseconds { get; init; } = 500;
        public long MaxFileBytes { get; init; } = 1_099_511_627_776;
    }

    private sealed class RetentionFile
    {
        public int Daily { get; init; } = 7;
        public int Weekly { get; init; } = 4;
        public int Monthly { get; init; } = 3;
    }

    private sealed class NotificationFile
    {
        public string? DiscordWebhook { get; init; }
    }
}
