// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.E2EFixtures.Manifest;
using PocketVault.E2EFixtures.Signing;

namespace PocketVault.E2EFixtures.Verification;

public sealed record E2EFixtureVerificationRequest(
    string ManifestPath,
    string SignaturePath,
    string PublicCertificatePath,
    string BackupPath,
    Guid ExpectedFixtureId,
    Guid ExpectedVaultId,
    string ApprovedCertificateSha256);

public sealed class VerifiedE2EFixturePackage : IAsyncDisposable
{
    private readonly FileStream _backupLease;
    private readonly string _snapshotDirectory;

    internal VerifiedE2EFixturePackage(E2EFixtureManifest manifest, string backupPath, FileStream backupLease,
        string snapshotDirectory, string backupSha256, int entryCount, int noteCount)
    {
        Manifest = manifest;
        BackupSnapshotPath = backupPath;
        _backupLease = backupLease;
        _snapshotDirectory = snapshotDirectory;
        BackupSha256 = backupSha256;
        EntryCount = entryCount;
        NoteCount = noteCount;
    }

    public E2EFixtureManifest Manifest { get; }
    public Guid FixtureId => Manifest.FixtureId;
    public Guid VaultId => Manifest.VaultId;
    public string BackupSnapshotPath { get; }
    public string BackupSha256 { get; }
    public int EntryCount { get; }
    public int NoteCount { get; }

    public async ValueTask DisposeAsync()
    {
        await _backupLease.DisposeAsync().ConfigureAwait(false);
        try { Directory.Delete(_snapshotDirectory, recursive: true); }
        catch (DirectoryNotFoundException) { }
    }
}

public static class E2EFixturePackageVerifier
{
    public const long MaximumBackupBytes = 512L * 1024 * 1024;
    public const int MaximumEntries = 10_000;
    public const int MaximumNotes = 10_000;
    public const long MaximumEncryptedRecordBytes = 512L * 1024 * 1024;
    private const int MaximumCertificateFileBytes = E2EFixtureCmsSigner.MaximumCertificateBytes;

    public static async Task<VerifiedE2EFixturePackage> VerifyAsync(E2EFixtureVerificationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string? snapshotDirectory = null;
        FileStream? lease = null;
        try
        {
            if (request.ExpectedFixtureId == Guid.Empty || request.ExpectedVaultId == Guid.Empty) throw new E2EFixtureVerificationException();
            var manifestPath = RequireSafeFile(request.ManifestPath, E2EFixtureManifestCodec.MaximumManifestBytes);
            var signaturePath = RequireSafeFile(request.SignaturePath, E2EFixtureCmsSigner.MaximumSignatureBytes);
            var certificatePath = RequireSafeFile(request.PublicCertificatePath, MaximumCertificateFileBytes);
            var manifestDirectory = Path.GetDirectoryName(manifestPath)!;
            if (!Path.GetFileName(manifestPath).Equals("manifest.json", StringComparison.Ordinal)
                || !Path.GetFullPath(signaturePath).Equals(Path.Combine(manifestDirectory, "manifest.p7s"), PathComparison)
                || !Path.GetDirectoryName(signaturePath)!.Equals(manifestDirectory, PathComparison)
                || !Path.GetFullPath(certificatePath).Equals(Path.Combine(manifestDirectory, "fixture-public.cer"), PathComparison))
                throw new E2EFixtureVerificationException();

            EnsureExactPackageMembers(manifestDirectory);

            var manifestBytes = await ReadBoundedFileAsync(manifestPath, E2EFixtureManifestCodec.MaximumManifestBytes, cancellationToken).ConfigureAwait(false);
            var signatureBytes = await ReadBoundedFileAsync(signaturePath, E2EFixtureCmsSigner.MaximumSignatureBytes, cancellationToken).ConfigureAwait(false);
            var certificateBytes = await ReadBoundedFileAsync(certificatePath, MaximumCertificateFileBytes, cancellationToken).ConfigureAwait(false);
            E2EFixtureCmsSigner.VerifyDetached(manifestBytes, signatureBytes, certificateBytes, request.ApprovedCertificateSha256);
            var manifest = E2EFixtureManifestCodec.ParseStrict(manifestBytes);
            if (manifest.FixtureId != request.ExpectedFixtureId || manifest.VaultId != request.ExpectedVaultId) throw new E2EFixtureVerificationException();

            var expectedBackupPath = Path.GetFullPath(Path.Combine(manifestDirectory, manifest.BackupFile));
            var suppliedBackupPath = RequireSafeFile(request.BackupPath, MaximumBackupBytes);
            if (!expectedBackupPath.Equals(suppliedBackupPath, PathComparison)
                || !Path.GetDirectoryName(suppliedBackupPath)!.Equals(manifestDirectory, PathComparison))
                throw new E2EFixtureVerificationException();
            var backupMembers = Directory.EnumerateFiles(manifestDirectory, "*.pvbak", SearchOption.TopDirectoryOnly).ToArray();
            if (backupMembers.Length != 1 || !Path.GetFullPath(backupMembers[0]).Equals(suppliedBackupPath, PathComparison))
                throw new E2EFixtureVerificationException();

            snapshotDirectory = CreatePrivateSnapshotDirectory();
            var snapshotPath = Path.Combine(snapshotDirectory, "verified.pvbak");
            lease = await CopyAndHashSnapshotAsync(suppliedBackupPath, snapshotPath, manifest.BackupSha256, cancellationToken).ConfigureAwait(false);
            var inspection = await E2EFixtureDatabaseInspector.InspectAsync(snapshotPath, manifest, cancellationToken).ConfigureAwait(false);
            var result = new VerifiedE2EFixturePackage(manifest, snapshotPath, lease, snapshotDirectory,
                manifest.BackupSha256, inspection.EntryCount, inspection.NoteCount);
            lease = null;
            snapshotDirectory = null;
            return result;
        }
        catch (E2EFixtureVerificationException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (Exception exception) when (exception is not OutOfMemoryException and not AccessViolationException)
        {
            throw new E2EFixtureVerificationException();
        }
        finally
        {
            if (lease is not null) await lease.DisposeAsync().ConfigureAwait(false);
            if (snapshotDirectory is not null)
            {
                try { Directory.Delete(snapshotDirectory, recursive: true); }
                catch (DirectoryNotFoundException) { }
                catch (IOException) { }
            }
        }
    }

    private static StringComparison PathComparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static void EnsureExactPackageMembers(string directory)
    {
        var files = new List<string>(4);
        var count = 0;
        foreach (var member in Directory.EnumerateFileSystemEntries(directory, "*", SearchOption.TopDirectoryOnly))
        {
            if (++count > 4 || (File.GetAttributes(member) & FileAttributes.ReparsePoint) != 0 || Directory.Exists(member))
                throw new E2EFixtureVerificationException();
            files.Add(Path.GetFileName(member));
        }
        var expected = new[] { "fixture-public.cer", "fixture.pvbak", "manifest.json", "manifest.p7s" };
        files.Sort(StringComparer.Ordinal);
        if (!files.SequenceEqual(expected, StringComparer.Ordinal))
            throw new E2EFixtureVerificationException();
    }

    private static string RequireSafeFile(string path, long maximumLength)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new E2EFixtureVerificationException();
        var fullPath = Path.GetFullPath(path);
        for (var current = fullPath; current is not null;)
        {
            if (File.Exists(current) || Directory.Exists(current))
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new E2EFixtureVerificationException();
            }
            var parent = Path.GetDirectoryName(current);
            current = string.IsNullOrEmpty(parent) || parent.Equals(current, PathComparison) ? null : parent;
        }
        if (!File.Exists(fullPath))
            throw new E2EFixtureVerificationException();
        var info = new FileInfo(fullPath);
        if (info.Length == 0 || info.Length > maximumLength) throw new E2EFixtureVerificationException();
        return fullPath;
    }

    private static async Task<byte[]> ReadBoundedFileAsync(string path, int maximumLength, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        RequireSafeFile(path, maximumLength);
        if (stream.Length == 0 || stream.Length > maximumLength) throw new E2EFixtureVerificationException();
        var bytes = new byte[checked((int)stream.Length)];
        await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        if (stream.ReadByte() != -1) throw new E2EFixtureVerificationException();
        return bytes;
    }

    private static string CreatePrivateSnapshotDirectory()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "PocketVault-E2E-Verified"));
        Directory.CreateDirectory(root);
        RequireSafeDirectoryPath(root);
        for (var parent = Directory.GetParent(root); parent is not null; parent = parent.Parent)
            if (File.Exists(Path.Combine(parent.FullName, ".git")) || Directory.Exists(Path.Combine(parent.FullName, ".git")))
                throw new E2EFixtureVerificationException();
        var directory = Path.Combine(root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) throw new E2EFixtureVerificationException();
        return directory;
    }

    private static string RequireSafeDirectory(string path)
    {
        if (!Directory.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new E2EFixtureVerificationException();
        return path;
    }

    private static void RequireSafeDirectoryPath(string path)
    {
        for (var current = path; current is not null;)
        {
            if (Directory.Exists(current) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new E2EFixtureVerificationException();
            var parent = Path.GetDirectoryName(current);
            current = string.IsNullOrEmpty(parent) || parent.Equals(current, PathComparison) ? null : parent;
        }
    }

    private static async Task<FileStream> CopyAndHashSnapshotAsync(string sourcePath, string snapshotPath, string expectedHash, CancellationToken cancellationToken)
    {
        await using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        RequireSafeFile(sourcePath, MaximumBackupBytes);
        if (source.Length is 0 or > MaximumBackupBytes) throw new E2EFixtureVerificationException();
        var snapshotWriter = new FileStream(snapshotPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[64 * 1024];
            long total = 0;
            while (true)
            {
                var count = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (count == 0) break;
                total = checked(total + count);
                if (total > MaximumBackupBytes) throw new E2EFixtureVerificationException();
                hash.AppendData(buffer.AsSpan(0, count));
                await snapshotWriter.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
            }
            var actualHash = hash.GetHashAndReset();
            var expected = Convert.FromHexString(expectedHash);
            if (total != source.Length || !CryptographicOperations.FixedTimeEquals(actualHash, expected)) throw new E2EFixtureVerificationException();
            await snapshotWriter.FlushAsync(cancellationToken).ConfigureAwait(false);
            snapshotWriter.Flush(flushToDisk: true);
            await snapshotWriter.DisposeAsync().ConfigureAwait(false);

            // Reopen read-only with a share mode that permits readers and rejects writers/deletes.
            // Hash this locked handle again to cover the close/reopen boundary.
            var snapshot = new FileStream(snapshotPath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var lockedHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var lockedBuffer = new byte[64 * 1024];
            while (true)
            {
                var count = await snapshot.ReadAsync(lockedBuffer, cancellationToken).ConfigureAwait(false);
                if (count == 0) break;
                lockedHash.AppendData(lockedBuffer.AsSpan(0, count));
            }
            if (!CryptographicOperations.FixedTimeEquals(lockedHash.GetHashAndReset(), expected))
            {
                await snapshot.DisposeAsync().ConfigureAwait(false);
                throw new E2EFixtureVerificationException();
            }
            snapshot.Position = 0;
            return snapshot;
        }
        catch
        {
            await snapshotWriter.DisposeAsync().ConfigureAwait(false);
            try { File.Delete(snapshotPath); } catch (IOException) { }
            throw;
        }
    }
}
