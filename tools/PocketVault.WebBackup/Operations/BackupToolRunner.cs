// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.WebBackup.Acquisition;
using PocketVault.WebBackup.Administration;
using PocketVault.WebBackup.Bundles;
using PocketVault.WebBackup.Commands;
using PocketVault.WebBackup.Configuration;
using PocketVault.WebBackup.Cryptography;
using PocketVault.WebBackup.Recovery;
using PocketVault.WebBackup.Reporting;
using PocketVault.WebBackup.Retention;

namespace PocketVault.WebBackup.Operations;

public sealed class BackupToolRunner
{
    public async Task<int> RunAsync(BackupCommand command, bool apply, BackupToolOptions options,
        CancellationToken cancellationToken, string? bundlePath = null, ManualBakImportRequest? import = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (command == BackupCommand.AuditExport)
        {
            if (string.IsNullOrWhiteSpace(options.AdminAuditArchiveRoot))
                throw new BackupToolConfigurationException("AUDIT_ARCHIVE_ROOT_REQUIRED", "A separate audit archive directory must be configured.");
            if (string.IsNullOrWhiteSpace(options.AdminAuditSourceConnectionString))
                throw new BackupToolConfigurationException("AUDIT_SOURCE_REQUIRED", "The administrative audit source connection must be supplied through the process environment.");
            if (!File.Exists(options.AgeExecutable))
                throw new BackupToolConfigurationException("AGE_EXECUTABLE_REQUIRED", "The configured age executable is unavailable.");
            if (string.IsNullOrWhiteSpace(options.AgeIdentityFile) || !File.Exists(options.AgeIdentityFile))
                throw new BackupToolConfigurationException("AGE_IDENTITY_REQUIRED", "The configured age identity file is unavailable.");
            using (ManifestSigner.FindCertificate(options.SigningCertificateThumbprint, requirePrivateKey: true)) { }
            Directory.CreateDirectory(options.StagingRoot);
            Directory.CreateDirectory(options.AdminAuditArchiveRoot);
            EnsureNoReparsePoints(options.StagingRoot);
            EnsureNoReparsePoints(options.AdminAuditArchiveRoot);
            PrivateDirectoryAcl.RestrictToCurrentUserAndSystem(options.StagingRoot);
            PrivateDirectoryAcl.RestrictToCurrentUserAndSystem(options.AdminAuditArchiveRoot);
            return await AuditExportAsync(options, new BackupBundleService(new AgeCli(options.AgeExecutable)), cancellationToken).ConfigureAwait(false);
        }
        Directory.CreateDirectory(options.StagingRoot);
        Directory.CreateDirectory(options.BackupRoot);
        if (command == BackupCommand.ImportBak) return await ImportBakAsync(options, import, cancellationToken).ConfigureAwait(false);
        var age = new AgeCli(options.AgeExecutable);
        var bundles = new BackupBundleService(age);
        return command switch
        {
            BackupCommand.Acquire => await AcquireAsync(options, cancellationToken).ConfigureAwait(false),
            BackupCommand.Package => await PackageAsync(options, bundles, cancellationToken).ConfigureAwait(false),
            BackupCommand.Verify => await VerifyAsync(options, bundles, cancellationToken, bundlePath).ConfigureAwait(false),
            BackupCommand.RestoreCheck => await RestoreCheckAsync(options, bundles, cancellationToken).ConfigureAwait(false),
            BackupCommand.Retention => await RetentionAsync(options, bundles, apply, cancellationToken).ConfigureAwait(false),
            BackupCommand.Status => await StatusAsync(options, bundles, cancellationToken).ConfigureAwait(false),
            _ => 2
        };
    }

    private static async Task<int> AcquireAsync(BackupToolOptions options, CancellationToken cancellationToken)
    {
        if (options.Sftp is null) throw new InvalidOperationException("SFTP is not configured.");
        var source = new SftpBackupSource(options.Sftp);
        var items = await source.ListAsync(cancellationToken).ConfigureAwait(false);
        var acquiredRoot = Path.Combine(options.StagingRoot, "acquired");
        PrivateDirectoryAcl.RestrictToCurrentUserAndSystem(acquiredRoot);
        var incomingBytes = items.Aggregate(0L, (sum, item) => checked(sum + item.Length));
        DiskSpaceGuard.RequireAvailable(acquiredRoot, incomingBytes);
        long bytes = 0;
        var count = 0;
        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var destination = Path.GetFullPath(item.RelativePath.Replace('/', Path.DirectorySeparatorChar), acquiredRoot);
            EnsureContained(acquiredRoot, destination);
            var acquired = await source.DownloadAsync(item, destination, cancellationToken).ConfigureAwait(false);
            bytes = checked(bytes + acquired.Length);
            count++;
        }
        Console.WriteLine($"acquisition=complete files={count} bytes={bytes} source=sftp");
        return 0;
    }

    private static async Task<int> ImportBakAsync(BackupToolOptions options, ManualBakImportRequest? request, CancellationToken cancellationToken)
    {
        if (request is null) throw new InvalidOperationException("The import request is missing.");
        if (string.IsNullOrWhiteSpace(options.SqlServerConnectionString))
            throw new BackupToolConfigurationException("SQL_TARGET_REQUIRED", "A disposable local SQL target is required to read the backup header.");
        EnsureNoReparsePoints(options.StagingRoot);
        PrivateDirectoryAcl.RestrictToCurrentUserAndSystem(options.StagingRoot);
        var now = DateTimeOffset.UtcNow;
        var result = await ManualBakImporter.ImportAsync(options.StagingRoot, request,
            (path, token) => SqlBakHeaderReader.ReadAsync(options.SqlServerConnectionString, path, token), now, cancellationToken).ConfigureAwait(false);
        Console.WriteLine($"import=complete file={ManualBakImporter.DestinationRelativePath} bytes={result.Length} sha256={result.Sha256} exported_utc={request.ExportedUtc.ToUniversalTime():O} proof_window_ends_utc={request.ExportedUtc.ToUniversalTime().AddHours(24):O} documents={result.DocumentFiles}");
        if (request.ExportedUtc < now.AddHours(-24)) Console.WriteLine("warning=export_older_than_24h the production migration gate will reject a proof built from it");
        return 0;
    }

    private static async Task<int> PackageAsync(BackupToolOptions options, BackupBundleService bundles,
        CancellationToken cancellationToken)
    {
        var inputRoot = Path.Combine(options.StagingRoot, "acquired");
        if (!Directory.Exists(inputRoot)) throw new DirectoryNotFoundException("The acquired staging directory is missing.");
        var inputs = new List<BackupBundleInput>();
        foreach (var path in Directory.EnumerateFiles(inputRoot, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(inputRoot, path).Replace(Path.DirectorySeparatorChar, '/');
            var info = new FileInfo(path);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("An acquired file is unsafe.");
            inputs.Add(new BackupBundleInput(path, relative, info.LastWriteTimeUtc));
        }
        var sourceBytes = inputs.Aggregate(0L, (sum, item) => checked(sum + new FileInfo(item.SourcePath).Length));
        DiskSpaceGuard.RequireAvailable(options.StagingRoot, checked(sourceBytes * 2));
        DiskSpaceGuard.RequireAvailable(options.BackupRoot, sourceBytes);
        var output = Path.Combine(options.BackupRoot, "web-backup-" + DateTimeOffset.UtcNow.ToString("yyyyMMddTHHmmssfffZ", System.Globalization.CultureInfo.InvariantCulture) + ".pvb.age");
        var result = await bundles.CreateAsync(inputs, output, options, cancellationToken).ConfigureAwait(false);
        Console.WriteLine($"package=encrypted files={result.FileCount} bytes={result.ExpandedBytes} recovery_validated=false");
        return 0;
    }

    private static async Task<int> VerifyAsync(BackupToolOptions options, BackupBundleService bundles,
        CancellationToken cancellationToken, string? explicitBundlePath = null)
    {
        var bundle = explicitBundlePath ?? FindLatestBundle(options.BackupRoot);
        var output = CreateOperationDirectory(options.StagingRoot, "verify");
        try
        {
            var result = await bundles.VerifyAsync(bundle, output, options, cancellationToken).ConfigureAwait(false);
            if (result.Manifest?.Entries.Any(entry => entry.Path.StartsWith("admin_auth_audit/", StringComparison.OrdinalIgnoreCase)) == true)
                await AdminAuthAuditArchiveReader.ValidateAsync(output, result.Manifest, cancellationToken).ConfigureAwait(false);
            Console.WriteLine($"bundle=verified files={result.FileCount} bytes={result.ExpandedBytes} recovery_validated=false");
            return 0;
        }
        finally { DeleteDirectoryRequired(output); }
    }

    private static async Task<int> AuditExportAsync(BackupToolOptions options, BackupBundleService bundles,
        CancellationToken cancellationToken)
    {
        var archiveRoot = options.AdminAuditArchiveRoot!;
        var stage = CreateOperationDirectory(options.StagingRoot, "audit-export");
        var verification = CreateOperationDirectory(options.StagingRoot, "audit-verify");
        string? output = null;
        try
        {
            var exported = await AdminAuthAuditArchiveExporter.ExportAsync(
                options.AdminAuditSourceConnectionString!, stage, cancellationToken).ConfigureAwait(false);
            var inputs = new[]
            {
                new BackupBundleInput(exported.RecordsPath, AdminAuthAuditArchiveReader.RecordsRelativePath, exported.ExportedUtc),
                new BackupBundleInput(exported.IndexPath, AdminAuthAuditArchiveReader.IndexRelativePath, exported.ExportedUtc)
            };
            var sourceBytes = inputs.Sum(input => new FileInfo(input.SourcePath).Length);
            DiskSpaceGuard.RequireAvailable(options.StagingRoot, checked(sourceBytes * 2));
            DiskSpaceGuard.RequireAvailable(archiveRoot, sourceBytes);
            var fileName = "admin-auth-audit-" + DateTimeOffset.UtcNow.ToString("yyyyMMddTHHmmssfffZ", System.Globalization.CultureInfo.InvariantCulture)
                + "-" + Guid.NewGuid().ToString("N") + ".pvb.age";
            output = Path.Combine(archiveRoot, fileName);
            var archiveOptions = options with { BackupRoot = archiveRoot };
            await bundles.CreateAsync(inputs, output, archiveOptions, cancellationToken).ConfigureAwait(false);
            var verified = await bundles.VerifyAsync(output, verification, archiveOptions, cancellationToken).ConfigureAwait(false);
            var index = await AdminAuthAuditArchiveReader.ValidateAsync(verified.Path, verified.Manifest!, cancellationToken).ConfigureAwait(false);
            if (index.RowCount != exported.RowCount)
                throw new InvalidDataException("The verified audit archive row count differs from the SQL snapshot.");
            DeleteDirectoryRequired(verification);
            DeleteDirectoryRequired(stage);
            Console.WriteLine(FormatAuditArchiveSuccess(fileName, index.RowCount));
            return 0;
        }
        catch
        {
            if (output is not null && File.Exists(output)) File.Delete(output);
            throw;
        }
        finally
        {
            DeleteDirectoryRequired(verification);
            DeleteDirectoryRequired(stage);
        }
    }

    private static async Task<int> RestoreCheckAsync(BackupToolOptions options, BackupBundleService bundles,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.SqlServerConnectionString))
            throw new InvalidOperationException("A disposable local SQL restore target is required.");
        var bundle = FindLatestBundle(options.BackupRoot);
        var extracted = CreateOperationDirectory(options.StagingRoot, "restore-check");
        try
        {
            var hashBeforeVerification = await RestoreProofWriter.HashBundleAsync(bundle, cancellationToken).ConfigureAwait(false);
            var verified = await bundles.VerifyAsync(bundle, extracted, options, cancellationToken).ConfigureAwait(false);
            await using var target = await DisposableSqlTarget.CreateAsync(options.SqlServerConnectionString, options.StagingRoot, cancellationToken).ConfigureAwait(false);
            var report = await new RecoveryValidator().ValidateAsync(verified.Path, verified.Manifest!, target, cancellationToken).ConfigureAwait(false);
            Console.WriteLine($"restore_check={report.IsRecoveryValidated.ToString().ToLowerInvariant()} schema={report.SchemaCompatible.ToString().ToLowerInvariant()} ownership={report.OwnershipValid.ToString().ToLowerInvariant()} committed_contents={report.CommittedContents} validated_chunks={report.ValidatedChunks} failures={string.Join(',', report.Failures.Select(item => item.Code))}");
            if (report.IsRecoveryValidated)
            {
                var manifest = verified.Manifest!;
                var export = manifest.Entries.Single(entry => entry.Path.StartsWith("database/", StringComparison.OrdinalIgnoreCase)
                    && entry.Path.EndsWith(".bak", StringComparison.OrdinalIgnoreCase));
                string fingerprint;
                await using (var restored = await target.OpenRestoredConnectionAsync(cancellationToken).ConfigureAwait(false))
                    fingerprint = await DatabaseFingerprint.ReadAsync(restored, cancellationToken).ConfigureAwait(false);
                var evidence = new RestoreProofEvidence(manifest.CreatedUtc, export.SourceTimestampUtc, fingerprint);
                Console.WriteLine("restore_proof=" + Path.GetFileName(await RestoreProofWriter.WriteAsync(
                    bundle, DateTimeOffset.UtcNow, evidence, hashBeforeVerification, cancellationToken).ConfigureAwait(false)));
            }
            return report.IsRecoveryValidated ? 0 : 1;
        }
        finally { TryDeleteDirectory(extracted); }
    }

    private static async Task<int> RetentionAsync(BackupToolOptions options, BackupBundleService bundles, bool apply,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.SqlServerConnectionString))
            throw new InvalidOperationException("A disposable local SQL restore target is required before retention can identify restorable bundles.");
        var planner = new RetentionPlanner(async (path, token) =>
        {
            var extracted = CreateOperationDirectory(options.StagingRoot, "retention-verify");
            try
            {
                var verified = await bundles.VerifyAsync(path, extracted, options, token).ConfigureAwait(false);
                await using var target = await DisposableSqlTarget.CreateAsync(options.SqlServerConnectionString, options.StagingRoot, token).ConfigureAwait(false);
                var report = await new RecoveryValidator().ValidateAsync(verified.Path, verified.Manifest!, target, token).ConfigureAwait(false);
                return new RecoveryVerificationEvidence(true, report.IsRecoveryValidated);
            }
            finally { TryDeleteDirectory(extracted); }
        });
        var execution = await new RetentionExecutor(planner).ExecuteAsync(options.BackupRoot, options.Retention, apply,
            DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
        foreach (var candidate in execution.Plan.DeleteCandidates)
            Console.WriteLine($"retention_candidate={Path.GetFileName(candidate.Path)} last_write_utc={candidate.LastWriteUtc:O}");
        Console.WriteLine($"retention_applied={execution.Applied.ToString().ToLowerInvariant()} deleted={execution.DeletedCount} kept={execution.Plan.Kept.Count} unverified={execution.Plan.UnverifiedFiles.Count}");
        return 0;
    }

    private static async Task<int> StatusAsync(BackupToolOptions options, BackupBundleService bundles,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(options.BackupRoot))
        {
            Console.WriteLine(new BackupStatusReporter().Format(new BackupStatusSnapshot("missing", null, false, 0, ["BACKUP_DIRECTORY_MISSING"])));
            return 1;
        }
        var files = Directory.EnumerateFiles(options.BackupRoot, "*.pvb.age", SearchOption.TopDirectoryOnly)
            .Select(path => new FileInfo(path)).Where(info => (info.Attributes & FileAttributes.ReparsePoint) == 0)
            .OrderByDescending(info => info.LastWriteTimeUtc).ToArray();
        var verified = 0;
        var findings = new List<string>();
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (options.AgeIdentityFile is null) { findings.Add("AGE_IDENTITY_UNAVAILABLE"); break; }
            var output = CreateOperationDirectory(options.StagingRoot, "status-verify");
            try { await bundles.VerifyAsync(file.FullName, output, options, cancellationToken).ConfigureAwait(false); verified++; }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { findings.Add("BUNDLE_INVALID"); }
            finally { TryDeleteDirectory(output); }
        }
        var latest = files.FirstOrDefault();
        var latestUtc = latest is null ? (DateTimeOffset?)null : new DateTimeOffset(latest.LastWriteTimeUtc);
        var ageHours = latestUtc is null ? (double?)null : (DateTimeOffset.UtcNow - latestUtc.Value).TotalHours;
        if (latest is null) findings.Add("BACKUP_MISSING");
        else if (ageHours > 24) findings.Add("BACKUP_STALE");
        long? freeSpace = null;
        try
        {
            var volume = new DriveInfo(Path.GetPathRoot(options.BackupRoot)!);
            if (volume.IsReady) freeSpace = volume.AvailableFreeSpace;
        }
        catch (Exception) { findings.Add("FREE_SPACE_UNAVAILABLE"); }
        var snapshot = new BackupStatusSnapshot(files.Length == 0 ? "missing" : findings.Count == 0 ? "integrity_verified" : "attention_required",
            latestUtc, false, verified, findings.Distinct().ToArray(), latest?.Length ?? 0, ageHours, freeSpace);
        Console.WriteLine(new BackupStatusReporter().Format(snapshot));
        return findings.Count == 0 && verified > 0 ? 0 : 1;
    }

    private static string FindLatestBundle(string directory) =>
        Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*.pvb.age", SearchOption.TopDirectoryOnly)
                .Select(path => new FileInfo(path)).Where(info => (info.Attributes & FileAttributes.ReparsePoint) == 0)
                .OrderByDescending(info => info.LastWriteTimeUtc).Select(info => info.FullName).FirstOrDefault()
                ?? throw new FileNotFoundException("No backup bundle is available.")
            : throw new DirectoryNotFoundException("The backup directory does not exist.");

    private static string CreateOperationDirectory(string stagingRoot, string prefix)
    {
        PrivateDirectoryAcl.RestrictToCurrentUserAndSystem(stagingRoot);
        var path = Path.Combine(stagingRoot, ".pv-" + prefix + "-" + Guid.NewGuid().ToString("N"));
        return path;
    }

    private static void EnsureContained(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        if (Path.IsPathRooted(relative) || relative.Equals("..", StringComparison.Ordinal)
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("An acquired path is outside the staging directory.");
    }

    private static void EnsureNoReparsePoints(string path)
    {
        var current = new DirectoryInfo(Path.GetFullPath(path));
        while (current is not null)
        {
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("A backup operation path contains a reparse point.");
            current = current.Parent;
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch (IOException) { }
    }

    private static void DeleteDirectoryRequired(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        if (Directory.Exists(path)) throw new IOException("A temporary plaintext audit directory could not be removed.");
    }

    private static string FormatAuditArchiveSuccess(string fileName, long rowCount) =>
        $"audit_archive=created file={fileName} rows={rowCount} encryption=verified signature=verified";
}
