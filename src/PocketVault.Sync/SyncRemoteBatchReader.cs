// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.Sync;

/// <summary>Converte uma página coerente do Server num batch local sem ler o estado actual.</summary>
public sealed class SyncRemoteBatchReader(SyncChangeReader changes) : ISyncRemoteBatchSource
{
    private readonly SyncChangeReader _changes = changes ?? throw new ArgumentNullException(nameof(changes));

    public async Task<SyncRemoteApplyBatch> ReadAsync(Guid vaultId, long cursor,
        CancellationToken cancellationToken = default)
    {
        var page = await _changes.ReadAsync(vaultId, cursor, cancellationToken).ConfigureAwait(false);
        var mutations = new List<SyncRemoteMutation>(page.Changes.Count);
        foreach (var change in page.Changes)
        {
            if (!change.IsDeleted && change.Envelope is null)
                throw new SyncResynchronizationRequiredException();
            mutations.Add(new SyncRemoteMutation(ToLocal(change.RecordType), change.RecordId, change.Revision,
                change.Envelope, change.IsDeleted));
        }
        return new SyncRemoteApplyBatch(page.NextCursor(cursor), mutations);
    }

    private static VaultRecordType ToLocal(SyncRecordType type) => type switch
    {
        SyncRecordType.Entry => VaultRecordType.Entry,
        SyncRecordType.Note => VaultRecordType.Note,
        SyncRecordType.Document => VaultRecordType.Document,
        _ => throw new SyncTransportException("The sync service answered with something else.")
    };
}

/// <summary>O histórico não contém ciphertext suficiente para uma aplicação segura.</summary>
public sealed class SyncResynchronizationRequiredException : Exception
{
    public SyncResynchronizationRequiredException() : base("The sync history requires a full resynchronization.") { }
}
