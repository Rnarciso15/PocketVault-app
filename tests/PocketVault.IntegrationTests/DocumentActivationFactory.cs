// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Backups;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Persistence;
using PocketVault.Infrastructure.Backups;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

internal static class DocumentActivationFactory
{
    public static VaultDocumentActivation Create(SqliteVaultRepository repository,
        IKeyDerivationService keyDerivation, ICryptoService crypto, string contentRoot)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var backupDirectory = Path.Combine(Path.GetDirectoryName(repository.DatabasePath)!, "backups");
        var backups = new SqliteBackupService(repository.DatabasePath, backupDirectory);
        var restore = new VaultRestoreCoordinator(new VaultRestoreService(repository.DatabasePath,
            contentRoot, backupDirectory, keyDerivation, crypto), backupDirectory);
        return new VaultDocumentActivation(repository, keyDerivation, crypto, backups, restore);
    }
}
