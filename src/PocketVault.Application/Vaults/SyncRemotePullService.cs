// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;
using PocketVault.Application.Backups;

namespace PocketVault.Application.Vaults;

/// <summary>Lê e aplica uma página remota como uma única operação de sessão.</summary>
/// <remarks>
/// O portão mantém a VEK revogável durante toda a fronteira: se o cofre bloquear enquanto a rede
/// responde, o token cancelado impede que o batch alcance a transação SQLite.
/// </remarks>
public sealed class SyncRemotePullService
{
    private readonly IVaultRepository _repository;
    private readonly ISyncRemoteBatchSource _source;
    private readonly DocumentSyncRemoteContentPreflightService? _documents;
    private readonly IPostCommitBackupScheduler? _postCommitBackup;

    public SyncRemotePullService(IVaultRepository repository, ISyncRemoteBatchSource source,
        IPostCommitBackupScheduler? postCommitBackup = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _postCommitBackup = postCommitBackup;
    }

    public SyncRemotePullService(IVaultRepository repository, ISyncRemoteBatchSource source,
        DocumentSyncRemoteContentPreflightService documents,
        IPostCommitBackupScheduler? postCommitBackup = null) : this(repository, source, postCommitBackup)
        => _documents = documents ?? throw new ArgumentNullException(nameof(documents));

    public Task<SyncRemoteApplyBatch> PullOnceAsync(IVaultSession session, Guid vaultId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (vaultId == Guid.Empty) throw new ArgumentException("A vault identifier is required.", nameof(vaultId));
        return RunAsync(session, async (access, token) =>
        {
            var cursor = await _repository.ReadSyncCursorAsync(token).ConfigureAwait(false);
            var batch = await _source.ReadAsync(vaultId, cursor.StoreVersion, token).ConfigureAwait(false);
            await ApplyAsync(access, batch, token).ConfigureAwait(false);
            return batch;
        }, cancellationToken);
    }

    /// <summary>Lê páginas sucessivas até a história conhecida ficar esgotada.</summary>
    /// <remarks>Cada página é aplicada na sua transação local: uma falha conserva o cursor da última página confirmada e a ronda seguinte retoma daí.</remarks>
    public Task<SyncRemoteApplyBatch> PullUntilCurrentAsync(IVaultSession session, Guid vaultId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (vaultId == Guid.Empty) throw new ArgumentException("A vault identifier is required.", nameof(vaultId));
        return RunAsync(session, async (access, token) =>
        {
            var cursor = await _repository.ReadSyncCursorAsync(token).ConfigureAwait(false);
            while (true)
            {
                var batch = await _source.ReadAsync(vaultId, cursor.StoreVersion, token).ConfigureAwait(false);
                if (batch.Cursor < cursor.StoreVersion)
                    throw new SyncRecoveryDataException();
                if (batch.Mutations.Count == 0)
                    return batch;
                if (batch.Cursor == cursor.StoreVersion)
                    throw new SyncRecoveryDataException();

                await ApplyAsync(access, batch, token).ConfigureAwait(false);
                cursor = new SyncCursor(batch.Cursor);
            }
        }, cancellationToken);
    }

    private async Task ApplyAsync(VaultAccess? access, SyncRemoteApplyBatch batch, CancellationToken token)
    {
        if (_documents is not null) await _documents.PrepareAsync(access!, batch, token).ConfigureAwait(false);
        access?.ThrowIfRevoked();
        token.ThrowIfCancellationRequested();
        await _repository.ApplyRemoteSyncBatchAsync(batch, token).ConfigureAwait(false);
        if (batch.Mutations.Count > 0 && _postCommitBackup is not null)
            await _postCommitBackup.ScheduleAsync().ConfigureAwait(false);
    }

    private Task<T> RunAsync<T>(IVaultSession session, Func<VaultAccess?, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        if (_documents is null) return session.RunAsync(token => operation(null, token), cancellationToken);
        if (session is not VaultSession owned)
            throw new ArgumentException("The session is not owned by PocketVault.", nameof(session));
        return owned.RunWithAccessAsync((access, token) => operation(access, token), cancellationToken);
    }
}
