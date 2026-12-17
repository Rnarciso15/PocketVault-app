// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Vaults;
using PocketVault.Core.Lifecycle;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Backups;

/// <summary>
/// O backup completo a correr dentro da sessão do cofre e do coordenador de operações.
/// </summary>
/// <remarks>
/// Corre dentro de <c>RunWithAccessAsync</c> (revogação verificada à entrada e saída; bloquear interrompe o
/// backup e apaga os temporários) e partilha o grupo exclusivo com o restauro.
/// </remarks>
public sealed class SessionFullBackupService
{
    private readonly IFullBackupWriter _writer;
    private readonly IApplicationOperationCoordinator _operations;

    public SessionFullBackupService(IFullBackupWriter writer, IApplicationOperationCoordinator operations)
    {
        _writer = writer ?? throw new ArgumentNullException(nameof(writer));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
    }

    public Task<FullBackupEstimate> EstimateAsync(CancellationToken cancellationToken = default) =>
        _writer.EstimateAsync(cancellationToken);

    public Task<FullBackupSummary> CreateAsync(IVaultSession session, IProgress<long>? progress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session is not VaultSession concrete) throw new VaultLockedException();
        return _operations.ExecuteAsync(ApplicationOperationCatalog.BackupCreate,
            token => concrete.RunWithAccessAsync((access, inner) => _writer.CreateAsync(access, progress, inner), token),
            cancellationToken);
    }

    public Task<FullBackupSummary> CreateExternalAsync(IVaultSession session, string destinationDirectory,
        IProgress<long>? progress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);
        if (session is not VaultSession concrete) throw new VaultLockedException();
        return _operations.ExecuteAsync(ApplicationOperationCatalog.BackupCreate,
            token => concrete.RunWithAccessAsync((access, inner) =>
                _writer.CreateExternalAsync(access, destinationDirectory, progress, inner), token),
            cancellationToken);
    }
}
