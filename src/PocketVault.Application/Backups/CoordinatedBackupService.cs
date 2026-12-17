// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Backups;
using PocketVault.Core.Lifecycle;

namespace PocketVault.Application.Backups;

public sealed class CoordinatedBackupService : IBackupService, IPreMigrationBackupService
{
    private readonly IBackupService _inner;
    private readonly IApplicationOperationCoordinator _operations;

    public CoordinatedBackupService(IBackupService inner, IApplicationOperationCoordinator operations)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
    }

    public Task<IReadOnlyList<BackupDescriptor>> ListAsync(CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.BackupList, _inner.ListAsync, cancellationToken);

    public Task<BackupDescriptor> CreateAsync(CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.BackupCreate, _inner.CreateAsync, cancellationToken);

    public Task<BackupDescriptor> CreateAndValidateAsync(
        Func<BackupDescriptor, CancellationToken, Task> validateAsync,
        CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.BackupCreate,
            token => ((IPreMigrationBackupService)_inner).CreateAndValidateAsync(validateAsync, token), cancellationToken);

    public Task DeleteAsync(string fileName, CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.BackupDelete, token => _inner.DeleteAsync(fileName, token), cancellationToken);

    public Task RestoreAsync(string fileName, bool confirmed, CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.BackupRestore, token => _inner.RestoreAsync(fileName, confirmed, token), cancellationToken);
}
