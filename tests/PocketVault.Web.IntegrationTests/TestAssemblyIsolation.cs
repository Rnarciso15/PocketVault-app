// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.CompilerServices;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Em Development o host Web carrega os user-secrets do computador, que podem conter ligações SQL reais.
/// As variáveis de ambiente têm precedência sobre os user-secrets, pelo que valores vazios impedem que
/// qualquer teste HTTP chegue a uma base não descartável. Os testes que precisam de SQL usam apenas o
/// alvo descartável de <see cref="SqlServerTestTarget"/>.
/// </summary>
internal static class TestAssemblyIsolation
{
    private static readonly string[] ConnectionStringVariables =
    [
        "ConnectionStrings__PocketVaultAuth",
        "ConnectionStrings__PocketVaultAuthMigration",
        "ConnectionStrings__MonsterAspTesting"
    ];

    [ModuleInitializer]
    internal static void Initialize()
    {
        foreach (var variable in ConnectionStringVariables)
            Environment.SetEnvironmentVariable(variable, string.Empty);
    }
}
