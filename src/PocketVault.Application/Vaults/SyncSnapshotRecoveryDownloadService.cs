// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>Obtém uma recuperação completa sem alterar o cofre local.</summary>
/// <remarks>
/// Descarregar e trocar são separados: uma falha a meio não deixa escrita parcial; o repositório recebe o valor inteiro numa transação.
/// </remarks>
public sealed class SyncSnapshotRecoveryDownloadService
{
    private readonly ISyncSnapshotSource _snapshots;
    private readonly ISyncRemoteBatchSource _changes;

    public SyncSnapshotRecoveryDownloadService(ISyncSnapshotSource snapshots, ISyncRemoteBatchSource changes)
    {
        _snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
        _changes = changes ?? throw new ArgumentNullException(nameof(changes));
    }

    public Task<SyncSnapshotRecovery> DownloadAsync(IVaultSession session, Guid vaultId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (vaultId == Guid.Empty) throw new ArgumentException("A vault identifier is required.", nameof(vaultId));
        return session.RunAsync(token => DownloadAsync(vaultId, token), cancellationToken);
    }

    internal async Task<SyncSnapshotRecovery> DownloadAsync(Guid vaultId, CancellationToken token)
    {
        var snapshot = await _snapshots.CreateAsync(vaultId, token).ConfigureAwait(false);
        var mutations = new List<SyncRemoteMutation>();
        var identities = new HashSet<(VaultRecordType Type, Guid Id)>();
        var offset = 0;
        while (true)
        {
            var page = await _snapshots.ReadPageAsync(vaultId, snapshot, offset, token).ConfigureAwait(false);
            if (page.SnapshotId != snapshot.SnapshotId || page.StoreVersion != snapshot.StoreVersion)
                throw new SyncRecoveryDataException();
            foreach (var mutation in page.Mutations)
            {
                if (!identities.Add((mutation.RecordType, mutation.RecordId)))
                    throw new SyncRecoveryDataException();
                mutations.Add(mutation);
            }
            if (!page.HasMore) break;
            if (page.Mutations.Count == 0) throw new SyncRecoveryDataException();
            offset = checked(offset + page.Mutations.Count);
        }

        var tail = new List<SyncRemoteApplyBatch>();
        var cursor = snapshot.StoreVersion;
        while (true)
        {
            var batch = await _changes.ReadAsync(vaultId, cursor, token).ConfigureAwait(false);
            if (batch.Cursor < cursor) throw new SyncRecoveryDataException();
            if (batch.Mutations.Count == 0) break;
            tail.Add(batch);
            if (batch.Cursor == cursor) throw new SyncRecoveryDataException();
            cursor = batch.Cursor;
        }

        return new SyncSnapshotRecovery(snapshot.SnapshotId, snapshot.StoreVersion, mutations, tail);
    }
}
