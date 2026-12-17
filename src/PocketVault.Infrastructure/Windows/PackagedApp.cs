// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Persistence;

namespace PocketVault.Infrastructure.Windows;

/// <summary>
/// Diz se o processo corre como pacote MSIX da Microsoft Store. Num pacote, as atualizações e os atalhos são geridos pelo
/// Windows e pela Store, pelo que o atualizador interno e a integração por atalhos ficam desligados.
/// </summary>
public static class PackagedApp
{
    public static bool IsPackaged => PackageIdentity.IsPackaged;

    public static bool Detect(Func<int> queryPackageFullName) => PackageIdentity.Detect(queryPackageFullName);
}
