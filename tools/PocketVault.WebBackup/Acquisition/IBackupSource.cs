// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.WebBackup.Acquisition;

public sealed record BackupSourceItem(
    string RelativePath,
    string SourceReference,
    long Length,
    DateTimeOffset SourceTimestampUtc,
    string? Sha256 = null);

public sealed record AcquiredBackupFile(
    string RelativePath,
    string LocalPath,
    long Length,
    string Sha256,
    DateTimeOffset SourceTimestampUtc,
    bool WasAlreadyPresent);

public interface IBackupSource
{
    Task<IReadOnlyList<BackupSourceItem>> ListAsync(CancellationToken cancellationToken);
    Task<AcquiredBackupFile> DownloadAsync(BackupSourceItem item, string destinationPath, CancellationToken cancellationToken);
}

public sealed class BackupAcquisitionException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
