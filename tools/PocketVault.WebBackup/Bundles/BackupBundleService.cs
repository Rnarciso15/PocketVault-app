// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PocketVault.WebBackup.Configuration;
using PocketVault.WebBackup.Cryptography;
using PocketVault.WebBackup.Operations;

namespace PocketVault.WebBackup.Bundles;

public sealed record BackupBundleInput(string SourcePath, string RelativePath, DateTimeOffset SourceTimestampUtc);

public enum BackupBundlePhase
{
    PackageCreated,
    PackageVerified
}

public sealed record BackupBundleResult(BackupBundlePhase Phase, string Path, int FileCount, long ExpandedBytes,
    bool RecoveryValidated, BackupManifest? Manifest = null);

public sealed class BackupBundleService
{
    public const int MaximumEntryCount = 10_000;
    public const long MaximumExpandedBytes = 1_099_511_627_776;
    private const string ManifestPath = "_pocketvault/manifest.json";
    private const string SignaturePath = "_pocketvault/manifest.sig";

    private readonly AgeCli _age;
    private readonly Func<string, bool, X509Certificate2> _certificateResolver;

    public BackupBundleService(AgeCli age, Func<string, bool, X509Certificate2>? certificateResolver = null)
    {
        _age = age;
        _certificateResolver = certificateResolver ?? ManifestSigner.FindCertificate;
    }

    public async Task<BackupBundleResult> CreateAsync(IReadOnlyCollection<BackupBundleInput> inputs, string output,
        BackupToolOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(options);
        if (inputs.Count == 0 || inputs.Count > MaximumEntryCount) throw new InvalidDataException("The backup input count is outside supported limits.");
        var stagingRoot = Path.GetFullPath(options.StagingRoot);
        var backupRoot = Path.GetFullPath(options.BackupRoot);
        Directory.CreateDirectory(stagingRoot);
        Directory.CreateDirectory(backupRoot);
        EnsureNoReparsePoints(stagingRoot);
        EnsureNoReparsePoints(backupRoot);
        var outputFullPath = Path.GetFullPath(output);
        EnsureContained(backupRoot, outputFullPath);
        if (File.Exists(outputFullPath) || Directory.Exists(outputFullPath)) throw new IOException("The backup output already exists.");
        Directory.CreateDirectory(Path.GetDirectoryName(outputFullPath)!);
        EnsureNoReparsePoints(Path.GetDirectoryName(outputFullPath)!);
        var normalizedInputs = inputs.Select(input => input with { RelativePath = BundlePathPolicy.Validate(input.RelativePath) })
            .OrderBy(input => input.RelativePath, StringComparer.Ordinal).ToArray();
        if (normalizedInputs.Select(input => input.RelativePath).Distinct(StringComparer.OrdinalIgnoreCase).Count() != normalizedInputs.Length
            || normalizedInputs.Any(input => input.RelativePath.Equals(ManifestPath, StringComparison.OrdinalIgnoreCase)
                || input.RelativePath.Equals(SignaturePath, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("The backup contains duplicate or reserved paths.");

        var workRoot = CreatePrivateWorkDirectory(stagingRoot);
        var plainBundle = Path.Combine(workRoot, "bundle.zip");
        var encryptedPart = outputFullPath + ".part";
        BackupManifest? createdManifest = null;
        try
        {
            var entries = new List<BackupManifestEntry>(normalizedInputs.Length);
            long totalLength = 0;
            using (var stream = new FileStream(plainBundle, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false))
            {
                foreach (var input in normalizedInputs)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var fileInfo = new FileInfo(input.SourcePath);
                    if (!fileInfo.Exists || (fileInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException("A backup input is missing or is a reparse point.");
                    var inputFullPath = Path.GetFullPath(input.SourcePath);
                    EnsureContained(stagingRoot, inputFullPath);
                    EnsureNoReparsePoints(Path.GetDirectoryName(inputFullPath)!);
                    totalLength = checked(totalLength + fileInfo.Length);
                    if (totalLength > MaximumExpandedBytes) throw new InvalidDataException("The backup expanded size exceeds supported limits.");
                    var entry = archive.CreateEntry(input.RelativePath, CompressionLevel.Optimal);
                    long copiedLength;
                    string hash;
                    await using (var source = new FileStream(input.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
                    await using (var destination = entry.Open())
                        (copiedLength, hash) = await CopyAndHashAsync(source, destination, cancellationToken).ConfigureAwait(false);
                    if (copiedLength > MaximumExpandedBytes || copiedLength != fileInfo.Length)
                        throw new InvalidDataException("A backup input changed while it was being packaged.");
                    entries.Add(new BackupManifestEntry(input.RelativePath, copiedLength, hash, input.SourceTimestampUtc.ToUniversalTime()));
                }

                using var certificate = _certificateResolver(options.SigningCertificateThumbprint, true);
                var manifest = new BackupManifest(1, DateTimeOffset.UtcNow, ManifestSigner.NormalizeThumbprint(certificate.Thumbprint!),
                    false, entries);
                createdManifest = manifest;
                var canonicalManifest = BackupManifestSerializer.SerializeCanonical(manifest);
                var signature = ManifestSigner.Sign(canonicalManifest, certificate);
                await WriteZipEntryAsync(archive, ManifestPath, canonicalManifest, cancellationToken).ConfigureAwait(false);
                await WriteZipEntryAsync(archive, SignaturePath, signature, cancellationToken).ConfigureAwait(false);
            }

            await _age.EncryptAsync(plainBundle, encryptedPart, options.AgeRecipients, cancellationToken).ConfigureAwait(false);
            DeleteFileRequired(plainBundle);
            DeleteDirectoryRequired(workRoot);
            File.Move(encryptedPart, outputFullPath);
            return new BackupBundleResult(BackupBundlePhase.PackageCreated, outputFullPath, entries.Count, totalLength, false, createdManifest);
        }
        finally
        {
            TryDelete(encryptedPart);
            TryDelete(plainBundle);
            TryDeleteDirectory(workRoot);
        }
    }

    public async Task<BackupBundleResult> VerifyAsync(string bundlePath, string outputDirectory, BackupToolOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.AgeIdentityFile is null || !File.Exists(options.AgeIdentityFile))
            throw new InvalidOperationException("A configured age identity file is unavailable.");
        var bundle = new FileInfo(bundlePath);
        if (!bundle.Exists || (bundle.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("The backup bundle is unavailable or unsafe.");
        if (bundle.Length > MaximumExpandedBytes + 67_108_864)
            throw new InvalidDataException("The backup bundle exceeds supported size limits.");
        var target = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(target) || File.Exists(target)) throw new IOException("The verification output already exists.");
        var parent = Path.GetDirectoryName(target)!;
        if (!Directory.Exists(parent)) throw new DirectoryNotFoundException("The verification output parent must exist.");
        EnsureNoReparsePoints(parent);
        EnsureContained(Path.GetFullPath(options.StagingRoot), target);

        var workRoot = CreatePrivateWorkDirectory(Path.GetFullPath(options.StagingRoot));
        var plainBundle = Path.Combine(workRoot, "bundle.zip");
        var extractionRoot = Path.Combine(parent, ".pv-verify-" + Guid.NewGuid().ToString("N"));
        try
        {
            PrivateDirectoryAcl.RestrictToCurrentUserAndSystem(extractionRoot);
            await _age.DecryptAsync(bundle.FullName, plainBundle, options.AgeIdentityFile, cancellationToken).ConfigureAwait(false);
            var verified = await VerifyAndExtractAsync(plainBundle, extractionRoot, options.TrustedSignerThumbprints,
                _certificateResolver, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            DeleteFileRequired(plainBundle);
            DeleteDirectoryRequired(workRoot);
            Directory.Move(extractionRoot, target);
            return verified with { Phase = BackupBundlePhase.PackageVerified, Path = target };
        }
        finally
        {
            TryDelete(plainBundle);
            TryDeleteDirectory(workRoot);
            TryDeleteDirectory(extractionRoot);
        }
    }

    private static async Task<BackupBundleResult> VerifyAndExtractAsync(string archivePath, string extractionRoot,
        IReadOnlySet<string> trustedSigners, Func<string, bool, X509Certificate2> certificateResolver,
        CancellationToken cancellationToken)
    {
        await using var file = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: false);
        if (archive.Entries.Count is < 2 or > MaximumEntryCount + 2) throw new InvalidDataException("The backup entry count is outside supported limits.");
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        long expanded = 0;
        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = BundlePathPolicy.Validate(entry.FullName);
            if (!entries.TryAdd(path, entry)) throw new InvalidDataException("The backup contains duplicate paths.");
            if (entry.Length < 0) throw new InvalidDataException("The backup contains an invalid entry length.");
            expanded = checked(expanded + entry.Length);
            if (expanded > MaximumExpandedBytes) throw new InvalidDataException("The backup expanded size exceeds supported limits.");
        }
        if (!entries.TryGetValue(ManifestPath, out var manifestEntry) || !entries.TryGetValue(SignaturePath, out var signatureEntry))
            throw new InvalidDataException("The backup manifest or signature is missing.");
        if (manifestEntry.Length > 1_048_576 || signatureEntry.Length > 1024)
            throw new InvalidDataException("The backup signature metadata exceeds supported limits.");

        var manifestBytes = await ReadEntryBoundedAsync(manifestEntry, 1_048_576, cancellationToken).ConfigureAwait(false);
        var signature = await ReadEntryBoundedAsync(signatureEntry, 1024, cancellationToken).ConfigureAwait(false);
        var manifest = BackupManifestSerializer.Deserialize(manifestBytes);
        if (manifest.FormatVersion != 1 || manifest.RecoveryValidated || manifest.Entries is null
            || manifest.Entries.Count > MaximumEntryCount || string.IsNullOrWhiteSpace(manifest.SigningThumbprint))
            throw new InvalidDataException("The backup manifest version or validation state is unsupported.");
        var thumbprint = ManifestSigner.NormalizeThumbprint(manifest.SigningThumbprint);
        if (!trustedSigners.Contains(thumbprint)) throw new CryptographicException("The backup signer is not trusted.");
        using var signer = certificateResolver(thumbprint, false);
        if (!ManifestSigner.Verify(manifestBytes, signature, signer)) throw new CryptographicException("The backup manifest signature is invalid.");

        var manifestPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in manifest.Entries)
        {
            var safePath = BundlePathPolicy.Validate(item.Path);
            if (!manifestPaths.Add(safePath) || safePath.Equals(ManifestPath, StringComparison.OrdinalIgnoreCase)
                || safePath.Equals(SignaturePath, StringComparison.OrdinalIgnoreCase)
                || !entries.TryGetValue(safePath, out var zipEntry)
                || item.Length < 0 || item.Length != zipEntry.Length || string.IsNullOrEmpty(item.Sha256) || !IsSha256(item.Sha256))
                throw new InvalidDataException("The backup manifest inventory is invalid.");
            var (actualHash, actualLength) = await HashEntryAsync(zipEntry, cancellationToken).ConfigureAwait(false);
            if (actualLength != item.Length || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(item.Sha256), Convert.FromHexString(actualHash)))
                throw new CryptographicException("A backup file failed its SHA-256 integrity check.");
        }
        if (entries.Keys.Any(path => !path.Equals(ManifestPath, StringComparison.OrdinalIgnoreCase)
            && !path.Equals(SignaturePath, StringComparison.OrdinalIgnoreCase) && !manifestPaths.Contains(path)))
            throw new InvalidDataException("The backup contains files absent from its signed manifest.");

        if (!Directory.Exists(extractionRoot)) PrivateDirectoryAcl.RestrictToCurrentUserAndSystem(extractionRoot);
        foreach (var item in manifest.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var destination = Path.GetFullPath(item.Path.Replace('/', Path.DirectorySeparatorChar), extractionRoot);
            if (!destination.StartsWith(EnsureSeparator(extractionRoot), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The backup contains an unsafe path.");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await using var source = entries[item.Path].Open();
            await using var target = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await CopyEntryBoundedAsync(source, target, item.Length, cancellationToken).ConfigureAwait(false);
        }
        return new BackupBundleResult(BackupBundlePhase.PackageVerified, Path.GetFullPath(extractionRoot), manifest.Entries.Count,
            manifest.Entries.Sum(entry => entry.Length), false, manifest);
    }

    private static async Task WriteZipEntryAsync(ZipArchive archive, string path, byte[] content, CancellationToken cancellationToken)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.NoCompression);
        await using var stream = entry.Open();
        await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<byte[]> ReadEntryBoundedAsync(ZipArchiveEntry entry, int maximum, CancellationToken cancellationToken)
    {
        await using var stream = entry.Open();
        using var memory = new MemoryStream((int)entry.Length);
        var buffer = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) return memory.ToArray();
            if (memory.Length + read > maximum) throw new InvalidDataException("The backup metadata exceeds supported limits.");
            memory.Write(buffer, 0, read);
        }
    }

    private static async Task<(long Length, string Sha256)> CopyAndHashAsync(Stream source, Stream destination,
        CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long length = 0;
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            length = checked(length + read);
            hash.AppendData(buffer, 0, read);
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
        return (length, Convert.ToHexString(hash.GetHashAndReset()));
    }

    private static async Task<(string Sha256, long Length)> HashEntryAsync(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        await using var stream = entry.Open();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long length = 0;
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            length = checked(length + read);
            if (length > entry.Length || length > MaximumExpandedBytes)
                throw new InvalidDataException("A backup entry expanded beyond its declared size.");
            hash.AppendData(buffer, 0, read);
        }
        return (Convert.ToHexString(hash.GetHashAndReset()), length);
    }

    private static async Task CopyEntryBoundedAsync(Stream source, Stream destination, long expectedLength,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        long length = 0;
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            length = checked(length + read);
            if (length > expectedLength) throw new InvalidDataException("A backup entry expanded beyond its declared size.");
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
        if (length != expectedLength) throw new InvalidDataException("A backup entry is shorter than its declared size.");
    }

    private static string CreatePrivateWorkDirectory(string stagingRoot)
    {
        Directory.CreateDirectory(stagingRoot);
        EnsureNoReparsePoints(stagingRoot);
        var path = Path.Combine(stagingRoot, ".pv-work-" + Guid.NewGuid().ToString("N"));
        PrivateDirectoryAcl.RestrictToCurrentUserAndSystem(path);
        return path;
    }

    private static void EnsureNoReparsePoints(string path)
    {
        var current = new DirectoryInfo(Path.GetFullPath(path));
        while (current is not null)
        {
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("The verification output path contains a reparse point.");
            current = current.Parent;
        }
    }

    private static void EnsureContained(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        if (relative.Equals("..", StringComparison.Ordinal)
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || Path.IsPathRooted(relative))
            throw new InvalidDataException("A backup path is outside its configured root.");
    }

    private static bool IsSha256(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);
    private static string EnsureSeparator(string path) => Path.EndsInDirectorySeparator(path) ? path : path + Path.DirectorySeparatorChar;

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch (IOException) { }
    }

    private static void DeleteFileRequired(string path)
    {
        if (File.Exists(path)) File.Delete(path);
        if (File.Exists(path)) throw new IOException("A temporary plaintext backup file could not be removed.");
    }

    private static void DeleteDirectoryRequired(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        if (Directory.Exists(path)) throw new IOException("A temporary backup directory could not be removed.");
    }
}
