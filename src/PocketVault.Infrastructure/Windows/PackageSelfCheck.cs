// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;
using PocketVault.Core.Persistence;

namespace PocketVault.Infrastructure.Windows;

/// <summary>
/// Autodiagnóstico do pacote MSIX (<c>PocketVault.App.exe --package-self-check</c>): diz se há identidade de pacote, onde ficaria o
/// cofre e se uma escrita sintética em cada zona fica visível fora do pacote. Não abre, lê nem escreve o cofre; só cria
/// ficheiros sintéticos em pastas <c>PocketVault-selfcheck</c> próprias e nunca regista conteúdo do utilizador.
/// </summary>
public static class PackageSelfCheck
{
    public const string FolderName = "PocketVault-selfcheck";

    public static string ResultPath(string userProfile) => Path.Combine(userProfile, FolderName, "result.json");

    public static void Run()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var profileProbe = Path.Combine(profile, FolderName, "profile-probe.txt");
        var appDataProbe = Path.Combine(localAppData, FolderName, "appdata-probe.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(profileProbe)!);
        Directory.CreateDirectory(Path.GetDirectoryName(appDataProbe)!);
        File.WriteAllText(profileProbe, "synthetic");
        File.WriteAllText(appDataProbe, "synthetic");
        var result = new
        {
            utc = DateTimeOffset.UtcNow,
            isPackaged = PackageIdentity.IsPackaged,
            vaultRoot = AppDataVaultPaths.Root,
            legacyRoot = AppDataVaultPaths.LegacyRoot,
            relocated = AppDataVaultPaths.IsRelocatedForPackage,
            profileProbe,
            appDataProbe,
            seenInsideProfileProbe = File.Exists(profileProbe),
            seenInsideAppDataProbe = File.Exists(appDataProbe)
        };
        File.WriteAllText(ResultPath(profile), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
    }
}
