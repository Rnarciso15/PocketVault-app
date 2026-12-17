// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.CompilerServices;
using PocketVault.Core.Persistence;

namespace PocketVault.TestSupport;

/// <summary>
/// Isola o perfil de dados dos testes. <c>AppDataVaultPaths.Root</c> é <c>static readonly</c> e sem o override
/// <c>POCKETVAULT_TEST_PROFILE_ROOT</c> aponta para <c>%LOCALAPPDATA%\PocketVault</c>, o perfil verdadeiro do
/// utilizador. O inicializador de módulo corre antes de qualquer teste (e portanto antes do primeiro acesso a
/// <c>AppDataVaultPaths</c>) e define o override para <c>%TEMP%\PocketVault-TestProfiles\&lt;guid&gt;</c>, que é o
/// formato que o resolvedor exige. Se o ambiente já trouxer o override (scripts de teste), respeita-o e não limpa.
/// </summary>
internal static class TestProfileIsolation
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        if (Environment.GetEnvironmentVariable(AppDataVaultPaths.TestProfileEnvironmentVariable) is not null) return;

        var root = Path.Combine(Path.GetTempPath(), "PocketVault-TestProfiles", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Environment.SetEnvironmentVariable(AppDataVaultPaths.TestProfileEnvironmentVariable, root);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => TestDirectory.DeleteQuietly(root);
    }
}
