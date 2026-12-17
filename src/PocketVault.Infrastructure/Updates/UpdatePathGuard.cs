// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Updates;
using PocketVault.Core.Persistence;

namespace PocketVault.Infrastructure.Updates;

internal static class UpdatePathGuard
{
    public static string EnsureVersionDirectory(string version, bool create)
    {
        if (!SemanticVersion.TryParse(version, out var parsed) || parsed.IsPrerelease)
            throw new InvalidDataException("A versão do caminho de atualização não é válida.");

        var root = Path.GetFullPath(AppDataVaultPaths.Root);
        EnsureDirectory(root, create);
        var updates = AppDataVaultPaths.ResolveUnderRoot("updates");
        EnsureDirectory(updates, create);
        var versionDirectory = AppDataVaultPaths.ResolveUnderRoot("updates", version);
        AppDataVaultPaths.EnsureUnderRoot(versionDirectory);
        EnsureDirectory(versionDirectory, create);
        return versionDirectory;
    }

    public static void EnsureRegularFile(string path)
    {
        AppDataVaultPaths.EnsureUnderRoot(path);
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        var attributes = File.GetAttributes(path);
        if (attributes.HasFlag(FileAttributes.ReparsePoint) || attributes.HasFlag(FileAttributes.Directory))
            throw new InvalidDataException("O caminho de atualização não é um ficheiro local normal.");
    }

    private static void EnsureDirectory(string path, bool create)
    {
        if (!Directory.Exists(path))
        {
            if (!create || File.Exists(path)) throw new DirectoryNotFoundException("A pasta de atualização não está disponível.");
            Directory.CreateDirectory(path);
        }
        var attributes = File.GetAttributes(path);
        if (attributes.HasFlag(FileAttributes.ReparsePoint) || !attributes.HasFlag(FileAttributes.Directory))
            throw new InvalidDataException("A pasta de atualização não é um diretório local normal.");
    }
}
