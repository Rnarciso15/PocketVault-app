// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Persistence;
using PocketVault.Application.Updates;

namespace PocketVault.Infrastructure.Updates;

public static class UpdateHelperStager
{
    private const string HelperPrefix = "helper-";
    private const string HelperFileName = "PocketVaultUpdateHelper.exe";
    private static readonly object VersionDirectorySync = new();

    internal static string Stage(string sourceExecutablePath, string version) =>
        Stage(sourceExecutablePath, version, EnsureHelperDirectory);

    internal static string Stage(string sourceExecutablePath, string version, Action<string> validateHelperDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceExecutablePath);
        ArgumentNullException.ThrowIfNull(validateHelperDirectory);
        var sourcePath = Path.GetFullPath(sourceExecutablePath);
        var sourceAttributes = File.GetAttributes(sourcePath);
        if (sourceAttributes.HasFlag(FileAttributes.Directory) || sourceAttributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("O executável da aplicação não é um ficheiro local normal.");
        var requestedVersionDirectory = AppDataVaultPaths.ResolveUnderRoot("updates", version);
        string versionDirectory;
        bool versionDirectoryCreatedByAttempt;
        lock (VersionDirectorySync)
        {
            versionDirectoryCreatedByAttempt = !Directory.Exists(requestedVersionDirectory);
            versionDirectory = UpdatePathGuard.EnsureVersionDirectory(version, create: true);
        }
        var helperDirectory = Path.Combine(versionDirectory, HelperPrefix + Guid.NewGuid().ToString("N"));
        AppDataVaultPaths.EnsureUnderRoot(helperDirectory);
        var stagedPath = Path.Combine(helperDirectory, HelperFileName);
        try
        {
            Directory.CreateDirectory(helperDirectory);
            validateHelperDirectory(helperDirectory);
            using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                128 * 1024, FileOptions.SequentialScan);
            using var staged = new FileStream(stagedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                128 * 1024, FileOptions.SequentialScan);
            source.CopyTo(staged);
            staged.Flush(flushToDisk: true);
            return stagedPath;
        }
        catch
        {
            Cleanup(stagedPath);
            CleanupEmptyVersionDirectory(versionDirectory, versionDirectoryCreatedByAttempt);
            throw;
        }
    }

    internal static void Cleanup(string helperExecutablePath)
    {
        try
        {
            var fullPath = Path.GetFullPath(helperExecutablePath);
            AppDataVaultPaths.EnsureUnderRoot(fullPath);
            var helperDirectory = Path.GetDirectoryName(fullPath);
            if (helperDirectory is null || !IsHelperDirectory(helperDirectory)) return;
            EnsureHelperDirectory(helperDirectory);
            UpdatePathGuard.EnsureRegularFile(fullPath);
            if (File.Exists(fullPath)) File.Delete(fullPath);
            if (!Directory.EnumerateFileSystemEntries(helperDirectory).Any()) Directory.Delete(helperDirectory);
        }
        catch (Exception) { }
    }

    public static void CleanupStaleHelpers()
    {
        try
        {
            var updatesDirectory = AppDataVaultPaths.ResolveUnderRoot("updates");
            if (!Directory.Exists(updatesDirectory)) return;
            var attributes = File.GetAttributes(updatesDirectory);
            if (attributes.HasFlag(FileAttributes.ReparsePoint) || !attributes.HasFlag(FileAttributes.Directory)) return;

            foreach (var versionDirectory in Directory.EnumerateDirectories(updatesDirectory))
            {
                var versionName = Path.GetFileName(versionDirectory);
                if (!SemanticVersion.TryParse(versionName, out var version) || version.IsPrerelease) continue;
                if (UpdatePathGuard.EnsureVersionDirectory(versionName, create: false) != versionDirectory) continue;
                foreach (var helperDirectory in Directory.EnumerateDirectories(versionDirectory, HelperPrefix + "*"))
                {
                    var executable = Path.Combine(helperDirectory, HelperFileName);
                    Cleanup(executable);
                }
            }
        }
        catch (Exception) { }
    }

    private static bool IsHelperDirectory(string path)
    {
        var name = Path.GetFileName(path);
        if (!name.StartsWith(HelperPrefix, StringComparison.Ordinal)
            || !Guid.TryParseExact(name[HelperPrefix.Length..], "N", out _)) return false;
        var versionDirectory = Path.GetDirectoryName(path);
        if (versionDirectory is null) return false;
        var version = Path.GetFileName(versionDirectory);
        if (!SemanticVersion.TryParse(version, out var parsed) || parsed.IsPrerelease) return false;
        var authorizedVersionDirectory = UpdatePathGuard.EnsureVersionDirectory(version, create: false);
        return string.Equals(Path.GetFullPath(versionDirectory), Path.GetFullPath(authorizedVersionDirectory),
            StringComparison.OrdinalIgnoreCase);
    }

    private static void CleanupEmptyVersionDirectory(string path, bool ownedByAttempt)
    {
        try
        {
            if (!ownedByAttempt) return;
            var name = Path.GetFileName(path);
            if (!SemanticVersion.TryParse(name, out var version) || version.IsPrerelease) return;
            var authorizedVersionDirectory = UpdatePathGuard.EnsureVersionDirectory(name, create: false);
            if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(authorizedVersionDirectory),
                    StringComparison.OrdinalIgnoreCase)) return;
            AppDataVaultPaths.EnsureUnderRoot(path);
            var attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.ReparsePoint) || !attributes.HasFlag(FileAttributes.Directory)) return;
            if (!Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
        }
        catch (Exception) { }
    }

    private static void EnsureHelperDirectory(string path)
    {
        AppDataVaultPaths.EnsureUnderRoot(path);
        var attributes = File.GetAttributes(path);
        if (attributes.HasFlag(FileAttributes.ReparsePoint) || !attributes.HasFlag(FileAttributes.Directory))
            throw new InvalidDataException("A pasta auxiliar da atualização não é um diretório local normal.");
    }
}
