// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
#if POCKETVAULT_PORTABLE
namespace PocketVault.Core.Persistence;

public enum PortableRootFailure
{
    MarkerMissing,
    PackagedIdentity,
    NotLocalPath,
    ReparsePoint,
    UnsupportedFileSystem,
    NotWritable,
}

public sealed class PortableRootException(PortableRootFailure reason)
    : Exception($"Portable root rejected: {reason}.")
{
    public PortableRootFailure Reason { get; } = reason;
}

public enum PortableVaultState
{
    /// <summary>Nem sentinela nem base: primeira utilização, o cofre pode ser criado.</summary>
    FirstRun,
    /// <summary>Base presente.</summary>
    Ready,
    /// <summary>Existiu um cofre (sentinela) mas a base não está acessível: nunca se cria um cofre novo em silêncio.</summary>
    Unavailable,
}

/// <summary>
/// Política de raiz do canal PocketVault Portable (ADR-0104, experimental). Existe só no build compilado com
/// <c>POCKETVAULT_PORTABLE</c>; os canais MSI e MSIX não contêm esta classe. O marcador junto do executável
/// confirma o canal, não o decide.
/// </summary>
public static class PortableRootPolicy
{
    public const string MarkerFileName = "pocketvault.portable";
    public const string DataFolderName = "PocketVaultData";
    public const string SentinelFileName = "vault.sentinel";

    public static string ResolveForProcess() => Resolve(AppContext.BaseDirectory, PackageIdentity.IsPackaged, FileSystemOf, IsReparsePoint);

    /// <summary>Validação pura (sem criar nada), testável com delegados.</summary>
    public static string Resolve(string baseDirectory, bool isPackaged, Func<string, string?> fileSystemOf, Func<string, bool> isReparsePoint)
    {
        ArgumentNullException.ThrowIfNull(fileSystemOf);
        ArgumentNullException.ThrowIfNull(isReparsePoint);
        if (isPackaged) throw new PortableRootException(PortableRootFailure.PackagedIdentity);
        if (string.IsNullOrWhiteSpace(baseDirectory) || !Path.IsPathFullyQualified(baseDirectory))
            throw new PortableRootException(PortableRootFailure.NotLocalPath);
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDirectory));
        if (full.StartsWith(@"\\", StringComparison.Ordinal)) throw new PortableRootException(PortableRootFailure.NotLocalPath);
        if (!File.Exists(Path.Combine(full, MarkerFileName))) throw new PortableRootException(PortableRootFailure.MarkerMissing);
        var root = Path.Combine(full, DataFolderName);
        for (var current = full; current is not null; current = Path.GetDirectoryName(current))
            if (isReparsePoint(current)) throw new PortableRootException(PortableRootFailure.ReparsePoint);
        if (isReparsePoint(root)) throw new PortableRootException(PortableRootFailure.ReparsePoint);
        // NTFS e exFAT (a maioria das pens); FAT32 não (limite de 4 GiB por ficheiro). Em exFAT não há ACL: a proteção em disco é só a
        // cifra, e a abertura externa de documentos falha em segurança (TemporaryOpenStore).
        var fileSystem = fileSystemOf(full);
        if (!string.Equals(fileSystem, "NTFS", StringComparison.OrdinalIgnoreCase) && !string.Equals(fileSystem, "exFAT", StringComparison.OrdinalIgnoreCase))
            throw new PortableRootException(PortableRootFailure.UnsupportedFileSystem);
        return root;
    }

    /// <summary>Cria a pasta de dados se faltar e prova que se escreve nela. Chamado uma vez no arranque.</summary>
    public static void EnsureWritable(string root)
    {
        try
        {
            Directory.CreateDirectory(root);
            var probe = Path.Combine(root, $".write-probe-{Guid.NewGuid():N}");
            File.WriteAllBytes(probe, [0]);
            File.Delete(probe);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new PortableRootException(PortableRootFailure.NotWritable);
        }
    }

    public static PortableVaultState Inspect(string root)
    {
        var hasDatabase = File.Exists(Path.Combine(root, "data", "vault.db"));
        var hasSentinel = File.Exists(Path.Combine(root, SentinelFileName));
        if (hasDatabase) return PortableVaultState.Ready;
        return hasSentinel ? PortableVaultState.Unavailable : PortableVaultState.FirstRun;
    }

    /// <summary>Sentinela mínima (sem segredos): marca que existiu um cofre nesta raiz.</summary>
    public static void WriteSentinel(string root)
    {
        var path = Path.Combine(root, SentinelFileName);
        if (!File.Exists(path)) File.WriteAllText(path, "PocketVault Portable sentinel v1\n");
    }

    private static string? FileSystemOf(string path)
    {
        try { return new DriveInfo(Path.GetPathRoot(path)!).DriveFormat; }
        catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    private static bool IsReparsePoint(string path)
    {
        try { return (File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return true; }
    }
}
#endif
