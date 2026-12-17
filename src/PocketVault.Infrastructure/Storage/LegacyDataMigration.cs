// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;

namespace PocketVault.Infrastructure.Storage;

public enum LegacyMigrationChoice
{
    /// <summary>Copiar o cofre anterior para a nova localização.</summary>
    Copy,
    /// <summary>Começar um cofre novo; o anterior fica intocado e a decisão é registada.</summary>
    StartEmpty,
    /// <summary>Não decidir agora: a aplicação fecha sem criar nada.</summary>
    Exit
}

public enum LegacyMigrationOutcome
{
    NotNeeded,
    Copied,
    StartedEmpty,
    ExitRequested,
    Failed
}

public sealed record LegacyMigrationResult(LegacyMigrationOutcome Outcome, int FilesCopied = 0, string? FailureReason = null);

/// <summary>
/// Copia, com consentimento, o cofre de uma instalação anterior (MSI/Inno/portátil em <c>%LOCALAPPDATA%\PocketVault</c>)
/// para a raiz persistente do pacote MSIX. Nunca altera nem apaga a origem; copia para uma pasta de preparação irmã,
/// verifica cada ficheiro por SHA-256 e só depois promove por rename. Não regista conteúdo do cofre.
/// </summary>
public static class LegacyDataMigration
{
    public const string MarkerFileName = "migration.json";
    private static readonly string[] ExcludedTopLevel = ["tmp", "logs"];
    private static readonly string[] ExcludedUnderData = [".open"];

    public static bool HasLegacyVault(string legacyRoot) =>
        File.Exists(Path.Combine(legacyRoot, "data", "vault.db"));

    public static bool HasCurrentVault(string newRoot) =>
        File.Exists(Path.Combine(newRoot, "data", "vault.db")) || File.Exists(Path.Combine(newRoot, MarkerFileName));

    public static async Task<LegacyMigrationResult> RunAsync(string legacyRoot, string newRoot,
        Func<LegacyMigrationChoice> askConsent, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(legacyRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(newRoot);
        ArgumentNullException.ThrowIfNull(askConsent);
        var legacy = Path.TrimEndingDirectorySeparator(Path.GetFullPath(legacyRoot));
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(newRoot));
        if (string.Equals(legacy, target, StringComparison.OrdinalIgnoreCase)) return new(LegacyMigrationOutcome.NotNeeded);
        if (!HasLegacyVault(legacy) || HasCurrentVault(target)) return new(LegacyMigrationOutcome.NotNeeded);

        var choice = askConsent();
        if (choice == LegacyMigrationChoice.Exit) return new(LegacyMigrationOutcome.ExitRequested);
        if (choice == LegacyMigrationChoice.StartEmpty)
        {
            Directory.CreateDirectory(target);
            WriteMarker(target, new Marker("declined", DateTimeOffset.UtcNow, legacy, 0));
            ApplyPrivateAcl(target);
            return new(LegacyMigrationOutcome.StartedEmpty);
        }

        var parent = Path.GetDirectoryName(target) ?? throw new IOException("A nova raiz não tem pasta-mãe.");
        var staging = Path.Combine(parent, $"PocketVault.migrating-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(staging);
            var count = 0;
            foreach (var source in Enumerate(legacy))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var relative = Path.GetRelativePath(legacy, source);
                var destination = Path.Combine(staging, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                var sourceHash = await CopyHashingAsync(source, destination, cancellationToken).ConfigureAwait(false);
                var copiedHash = await HashAsync(destination, cancellationToken).ConfigureAwait(false);
                if (!CryptographicOperations.FixedTimeEquals(sourceHash, copiedHash))
                    throw new IOException("A verificação de um ficheiro copiado falhou (a origem pode estar em uso por outra instância).");
                count++;
            }
            if (!File.Exists(Path.Combine(staging, "data", "vault.db"))) throw new IOException("O cofre não foi copiado por completo.");
            WriteMarker(staging, new Marker("copied", DateTimeOffset.UtcNow, legacy, count));
            ApplyPrivateAcl(staging);

            if (Directory.Exists(target))
            {
                if (Directory.EnumerateFileSystemEntries(target).Any()) throw new IOException("A nova pasta já tem conteúdo; nada foi substituído.");
                Directory.Delete(target); // pasta vazia criada por nós ou pelo Windows
            }
            Directory.Move(staging, target);
            return new(LegacyMigrationOutcome.Copied, count);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            TryDeleteOwnStaging(staging);
            return new(LegacyMigrationOutcome.Failed, FailureReason: exception.GetType().Name);
        }
    }

    private static IEnumerable<string> Enumerate(string legacy)
    {
        foreach (var file in Directory.EnumerateFiles(legacy, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(legacy, file).Split(Path.DirectorySeparatorChar);
            if (ExcludedTopLevel.Contains(relative[0], StringComparer.OrdinalIgnoreCase)) continue;
            if (relative.Length > 2 && relative[0].Equals("data", StringComparison.OrdinalIgnoreCase)
                && ExcludedUnderData.Contains(relative[1], StringComparer.OrdinalIgnoreCase)) continue; // texto em claro temporário
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
            yield return file;
        }
    }

    private static async Task<byte[]> CopyHashingAsync(string source, string destination, CancellationToken cancellationToken)
    {
        using var sha = SHA256.Create();
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, true);
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
        var buffer = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            sha.TransformBlock(buffer, 0, read, null, 0);
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
        sha.TransformFinalBlock([], 0, 0);
        return sha.Hash!;
    }

    private static async Task<byte[]> HashAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        return await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    private sealed record Marker(string Decision, DateTimeOffset AtUtc, string LegacyRoot, int Files);

    private static void WriteMarker(string root, Marker marker) =>
        File.WriteAllText(Path.Combine(root, MarkerFileName), JsonSerializer.Serialize(marker, new JsonSerializerOptions { WriteIndented = true }));

    /// <summary>Só o utilizador atual e o SYSTEM, sem herança: o mesmo alcance que a pasta em AppData tinha.</summary>
    private static void ApplyPrivateAcl(string directory)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var info = new DirectoryInfo(directory);
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            var user = WindowsIdentity.GetCurrent().User!;
            var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            info.SetAccessControl(security);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or PlatformNotSupportedException) { }
    }

    private static void TryDeleteOwnStaging(string staging)
    {
        try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }
}
