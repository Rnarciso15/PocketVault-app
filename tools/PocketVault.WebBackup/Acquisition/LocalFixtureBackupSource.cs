// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.WebBackup.Bundles;

namespace PocketVault.WebBackup.Acquisition;

public sealed class LocalFixtureBackupSource : IBackupSource
{
    private readonly string _root;

    public LocalFixtureBackupSource(string root)
    {
        _root = Path.GetFullPath(root);
        if (!Directory.Exists(_root)) throw new DirectoryNotFoundException("The local fixture source is unavailable.");
        EnsureNoReparsePoints(_root);
    }

    public async Task<IReadOnlyList<BackupSourceItem>> ListAsync(CancellationToken cancellationToken)
    {
        var result = new List<BackupSourceItem>();
        long totalLength = 0;
        var pendingDirectories = new Stack<string>();
        var files = new List<string>();
        pendingDirectories.Push(_root);
        while (pendingDirectories.TryPop(out var currentDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var entry in Directory.EnumerateFileSystemEntries(currentDirectory))
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("A fixture input is a reparse point.");
                if ((attributes & FileAttributes.Directory) != 0) pendingDirectories.Push(entry);
                else files.Add(entry);
            }
        }
        foreach (var path in files.Order(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var info = new FileInfo(path);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("A fixture input is a reparse point.");
            var relative = BundlePathPolicy.Validate(Path.GetRelativePath(_root, path).Replace(Path.DirectorySeparatorChar, '/'));
            var hash = await HashFileAsync(path, cancellationToken).ConfigureAwait(false);
            totalLength = checked(totalLength + info.Length);
            if (totalLength > 1_099_511_627_776 || result.Count >= 10_000)
                throw new InvalidDataException("The local fixture source exceeds supported limits.");
            result.Add(new BackupSourceItem(relative, relative, info.Length, info.LastWriteTimeUtc, hash));
        }
        return result.AsReadOnly();
    }

    public async Task<AcquiredBackupFile> DownloadAsync(BackupSourceItem item, string destinationPath,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        var relative = BundlePathPolicy.Validate(item.RelativePath);
        if (!string.Equals(relative, BundlePathPolicy.Validate(item.SourceReference), StringComparison.Ordinal))
            throw new InvalidDataException("The fixture source reference is invalid.");
        var sourcePath = Path.GetFullPath(relative.Replace('/', Path.DirectorySeparatorChar), _root);
        EnsureContained(_root, sourcePath);
        EnsureNoReparsePoints(Path.GetDirectoryName(sourcePath)!);
        var sourceInfo = new FileInfo(sourcePath);
        if (!sourceInfo.Exists || sourceInfo.Length != item.Length || item.Length is < 0 or > 1_099_511_627_776)
            throw new BackupAcquisitionException("SOURCE_CHANGED", "The fixture source changed after listing.");
        var destination = Path.GetFullPath(destinationPath);
        var parent = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(parent);
        EnsureNoReparsePoints(parent);

        if (File.Exists(destination))
        {
            var existing = new FileInfo(destination);
            if (existing.Length == item.Length && item.Sha256 is not null)
            {
                var existingHash = await HashFileAsync(destination, cancellationToken).ConfigureAwait(false);
                if (CryptographicOperations.FixedTimeEquals(Convert.FromHexString(existingHash), Convert.FromHexString(item.Sha256)))
                    return ToAcquired(item, destination, existingHash, wasAlreadyPresent: true);
            }
        }

        var partial = destination + ".part." + Guid.NewGuid().ToString("N");
        try
        {
            await using (var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var target = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
                await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            var partialInfo = new FileInfo(partial);
            if (partialInfo.Length != item.Length) throw new BackupAcquisitionException("TRANSFER_INCOMPLETE", "The fixture transfer was incomplete.");
            var sha256 = await HashFileAsync(partial, cancellationToken).ConfigureAwait(false);
            if (item.Sha256 is not null && !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(sha256), Convert.FromHexString(item.Sha256)))
                throw new BackupAcquisitionException("HASH_MISMATCH", "The fixture transfer failed its SHA-256 check.");
            File.SetLastWriteTimeUtc(partial, item.SourceTimestampUtc.UtcDateTime);
            File.Move(partial, destination, overwrite: true);
            return ToAcquired(item, destination, sha256, wasAlreadyPresent: false);
        }
        finally { TryDelete(partial); }
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }

    private static AcquiredBackupFile ToAcquired(BackupSourceItem item, string path, string hash, bool wasAlreadyPresent) =>
        new(item.RelativePath, path, item.Length, hash, item.SourceTimestampUtc, wasAlreadyPresent);

    private static void EnsureContained(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        if (Path.IsPathRooted(relative) || relative.Equals("..", StringComparison.Ordinal)
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("The fixture path is outside its configured root.");
    }

    private static void EnsureNoReparsePoints(string path)
    {
        var current = new DirectoryInfo(Path.GetFullPath(path));
        while (current is not null)
        {
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("The fixture path contains a reparse point.");
            current = current.Parent;
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
    }
}
