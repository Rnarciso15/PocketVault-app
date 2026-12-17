// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;
using PocketVault.Application.Backups;

namespace PocketVault.Application.Vaults;

/// <summary>Aplica ciphertext remoto através do portão da sessão desbloqueada.</summary>
/// <remarks>
/// A rede constrói um <see cref="SyncRemoteApplyBatch"/> antes de chegar aqui. Este caso de uso
/// não desencripta nem conhece HTTP, mas impede que uma resposta tardia escreva no cofre depois
/// do lock: o portão de <see cref="IVaultSession"/> cancela e rejeita o trabalho revogado.
/// </remarks>
public sealed class SyncRemoteApplyService
{
    private readonly IVaultRepository _repository;
    private readonly IPostCommitBackupScheduler? _postCommitBackup;

    public SyncRemoteApplyService(IVaultRepository repository, IPostCommitBackupScheduler? postCommitBackup = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _postCommitBackup = postCommitBackup;
    }

    public Task ApplyAsync(IVaultSession session, SyncRemoteApplyBatch batch,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(batch);
        return ApplyCoreAsync(session, batch, cancellationToken);
    }

    private async Task ApplyCoreAsync(IVaultSession session, SyncRemoteApplyBatch batch, CancellationToken cancellationToken)
    {
        await session.RunAsync(token => _repository.ApplyRemoteSyncBatchAsync(batch, token), cancellationToken).ConfigureAwait(false);
        if (batch.Mutations.Count > 0 && _postCommitBackup is not null)
            await _postCommitBackup.ScheduleAsync().ConfigureAwait(false);
    }
}
