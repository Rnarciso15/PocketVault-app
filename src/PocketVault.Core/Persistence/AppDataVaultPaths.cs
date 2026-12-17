// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Persistence;

public static class AppDataVaultPaths
{
    public const string TestProfileEnvironmentVariable = "POCKETVAULT_TEST_PROFILE_ROOT";
    private static readonly string? TestProfileRoot = Environment.GetEnvironmentVariable(TestProfileEnvironmentVariable);

    /// <summary>Pasta persistente usada pelas instalações MSI/Inno e pela versão portátil: <c>%LOCALAPPDATA%\PocketVault</c>.</summary>
    public static string LegacyRoot { get; } = ResolveRoot(
        TestProfileRoot,
        Path.GetTempPath(),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    /// <summary>
    /// Instalado como pacote MSIX, o Windows virtualiza as escritas em <c>%LOCALAPPDATA%</c> para um armazenamento privado do
    /// pacote, apagado ao desinstalar (e que parte ficheiros companheiros do SQLite). O cofre vive então numa pasta do perfil
    /// fora do âmbito virtualizado (ADR-0102). Perfis de teste mantêm sempre o comportamento anterior.
    /// </summary>
#if POCKETVAULT_PORTABLE
    /// <summary>Canal Portable (ADR-0104, experimental): <c>PocketVaultData</c> ao lado do executável, validada por <see cref="PortableRootPolicy"/>.</summary>
    public static string Root { get; } = PortableRootPolicy.ResolveForProcess();

    public static bool IsRelocatedForPackage => false;
#else
    public static string Root { get; } = ResolveRoot(
        TestProfileRoot,
        Path.GetTempPath(),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        PackageIdentity.IsPackaged ? ResolvePackagedRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) : null);

    public static bool IsRelocatedForPackage => !string.Equals(Root, LegacyRoot, PathComparison);
#endif

    public static string ResolvePackagedRoot(string userProfileDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userProfileDirectory);
        return Path.GetFullPath(Path.Combine(userProfileDirectory, "PocketVault"));
    }

    public static string DatabasePath => ResolveUnderRoot("data", "vault.db");

    public static string ResolveUnderRoot(params string[] segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        var candidate = Path.GetFullPath(Path.Combine([Root, .. segments]));
        EnsureUnderRoot(candidate, nameof(segments));
        return candidate;
    }

    public static void EnsureUnderRoot(string fullPath, string paramName = "path")
    {
        var basePath = Path.GetFullPath(Root);
        var prefix = basePath.EndsWith(Path.DirectorySeparatorChar) ? basePath : basePath + Path.DirectorySeparatorChar;
        var resolvedPath = Path.GetFullPath(fullPath);
        if (!resolvedPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Persistent paths must remain below the application data directory.", paramName);

        if (TestProfileRoot is not null && ContainsReparsePointBetween(basePath, resolvedPath, IsReparsePoint))
            throw new ArgumentException("Test profile paths cannot contain symbolic links or junctions.", paramName);
    }

    public static string ResolveRoot(string? testProfileRoot, string temporaryDirectory, string localApplicationDataDirectory,
        string? packagedRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(temporaryDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(localApplicationDataDirectory);

        if (testProfileRoot is null)
            return packagedRoot is not null
                ? Path.GetFullPath(packagedRoot)
                : Path.GetFullPath(Path.Combine(localApplicationDataDirectory, "PocketVault"));

        if (string.IsNullOrWhiteSpace(testProfileRoot) || !Path.IsPathFullyQualified(testProfileRoot))
            throw new ArgumentException("The test profile path must be an absolute temporary run directory.", nameof(testProfileRoot));

        var expectedParent = Path.GetFullPath(Path.Combine(temporaryDirectory, "PocketVault-TestProfiles"));
        var resolvedRoot = Path.GetFullPath(testProfileRoot);
        var actualParent = Path.GetDirectoryName(resolvedRoot);
        var runId = Path.GetFileName(resolvedRoot);
        if (!Guid.TryParseExact(runId, "N", out _)
            || actualParent is null
            || !string.Equals(Path.TrimEndingDirectorySeparator(actualParent), Path.TrimEndingDirectorySeparator(expectedParent), PathComparison))
        {
            throw new ArgumentException("The test profile must be a GUID-named child of the temporary test-profile directory.", nameof(testProfileRoot));
        }

        RejectReparsePoint(expectedParent, nameof(testProfileRoot));
        RejectReparsePoint(resolvedRoot, nameof(testProfileRoot));
        return resolvedRoot;
    }

    private static StringComparison PathComparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private static void RejectReparsePoint(string path, string paramName)
    {
        if ((File.Exists(path) || Directory.Exists(path))
            && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new ArgumentException("Test profile paths cannot be symbolic links or junctions.", paramName);
        }
    }

    internal static bool ContainsReparsePointBetween(string root, string candidate, Func<string, bool> isReparsePoint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(candidate);
        ArgumentNullException.ThrowIfNull(isReparsePoint);

        var fullRoot = Path.GetFullPath(root);
        var fullCandidate = Path.GetFullPath(candidate);
        var prefix = fullRoot.EndsWith(Path.DirectorySeparatorChar) ? fullRoot : fullRoot + Path.DirectorySeparatorChar;
        if (!fullCandidate.StartsWith(prefix, PathComparison) && !string.Equals(fullCandidate, fullRoot, PathComparison))
            throw new ArgumentException("The candidate path must remain below its root.", nameof(candidate));

        var current = fullRoot;
        if (isReparsePoint(current))
            return true;

        var relative = Path.GetRelativePath(fullRoot, fullCandidate);
        foreach (var segment in relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            if (isReparsePoint(current))
                return true;
        }

        return false;
    }

    private static bool IsReparsePoint(string path)
    {
        return (File.Exists(path) || Directory.Exists(path))
            && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    }
}
