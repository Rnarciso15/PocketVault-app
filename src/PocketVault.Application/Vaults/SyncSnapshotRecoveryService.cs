// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>Recupera um cofre de um cursor remoto inutilizável sem uma escrita intermédia.</summary>
public sealed class SyncSnapshotRecoveryService
{
    private readonly IVaultRepository _repository;
    private readonly SyncSnapshotRecoveryDownloadService _download;
    private readonly DocumentSyncRemoteContentPreflightService? _documents;

    public SyncSnapshotRecoveryService(IVaultRepository repository, SyncSnapshotRecoveryDownloadService download)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _download = download ?? throw new ArgumentNullException(nameof(download));
    }

    public SyncSnapshotRecoveryService(IVaultRepository repository, SyncSnapshotRecoveryDownloadService download,
        DocumentSyncRemoteContentPreflightService documents) : this(repository, download)
        => _documents = documents ?? throw new ArgumentNullException(nameof(documents));

    public async Task<SyncSnapshotRecovery> RecoverAsync(IVaultSession session, Guid vaultId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (_documents is null)
        {
            var recovery = await _download.DownloadAsync(session, vaultId, cancellationToken).ConfigureAwait(false);
            await session.RunAsync(async token =>
            {
                token.ThrowIfCancellationRequested();
                await _repository.ReplaceWithSyncSnapshotRecoveryAsync(recovery, token).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
            return recovery;
        }
        if (session is not VaultSession owned)
            throw new ArgumentException("The session is not owned by PocketVault.", nameof(session));
        return await owned.RunWithAccessAsync(async (access, token) =>
        {
            var recovery = await _download.DownloadAsync(vaultId, token).ConfigureAwait(false);
            await _documents.PrepareAsync(access, recovery, token).ConfigureAwait(false);
            access.ThrowIfRevoked();
            token.ThrowIfCancellationRequested();
            await _repository.ReplaceWithSyncSnapshotRecoveryAsync(recovery, token).ConfigureAwait(false);
            return recovery;
        }, cancellationToken).ConfigureAwait(false);
    }
}
