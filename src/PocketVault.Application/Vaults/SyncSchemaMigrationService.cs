// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Backups;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>
/// Prepara a estrutura local de sync só depois de criar um backup cifrado validado.
/// </summary>
/// <remarks>
/// Migração aditiva (não altera <c>vault_header.schema_version</c>); o backup é uma dependência explícita do caso de uso.
/// </remarks>
public sealed class SyncSchemaMigrationService
{
    private readonly IVaultRepository _repository;
    private readonly IBackupService _backups;

    public SyncSchemaMigrationService(IVaultRepository repository, IBackupService backups)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _backups = backups ?? throw new ArgumentNullException(nameof(backups));
    }

    public async Task<SyncSchemaMigrationResult> EnsureAsync(CancellationToken cancellationToken = default)
    {
        if (await _repository.HasSyncSchemaAsync(cancellationToken).ConfigureAwait(false))
            return new SyncSchemaMigrationResult(false, null);

        var backup = await _backups.CreateAsync(cancellationToken).ConfigureAwait(false);
        var migrated = await _repository.MigrateToSyncSchemaAsync(cancellationToken).ConfigureAwait(false);
        return new SyncSchemaMigrationResult(migrated, backup);
    }
}

public sealed record SyncSchemaMigrationResult(bool Migrated, BackupDescriptor? PreMigrationBackup);
