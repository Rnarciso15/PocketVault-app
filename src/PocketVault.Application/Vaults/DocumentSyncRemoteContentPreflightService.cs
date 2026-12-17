// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>Prepara os conteúdos de documento de um batch remoto antes de a projeção/cursor avançar.</summary>
public sealed class DocumentSyncRemoteContentPreflightService(VaultDocumentService documents,
    DocumentContentSyncDownloadService download, IDocumentContentStore contents)
{
    private readonly VaultDocumentService _documents = documents ?? throw new ArgumentNullException(nameof(documents));
    private readonly DocumentContentSyncDownloadService _download = download ?? throw new ArgumentNullException(nameof(download));
    private readonly IDocumentContentStore _contents = contents ?? throw new ArgumentNullException(nameof(contents));

    public async Task PrepareAsync(VaultAccess access, SyncRemoteApplyBatch batch, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(batch);
        await PrepareAsync(access, batch.Mutations, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Prepara apenas o estado final de uma recuperação: snapshot e cauda podem repetir o mesmo registo.</summary>
    public Task PrepareAsync(VaultAccess access, SyncSnapshotRecovery recovery, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(recovery);
        return PrepareAsync(access, FinalMutations(recovery), cancellationToken);
    }

    private static IEnumerable<SyncRemoteMutation> FinalMutations(SyncSnapshotRecovery recovery)
    {
        var final = new Dictionary<(VaultRecordType Type, Guid Id), SyncRemoteMutation>();
        foreach (var mutation in recovery.SnapshotMutations) final[(mutation.RecordType, mutation.RecordId)] = mutation;
        foreach (var batch in recovery.SubsequentBatches)
            foreach (var mutation in batch.Mutations) final[(mutation.RecordType, mutation.RecordId)] = mutation;
        return final.Values;
    }

    private async Task PrepareAsync(VaultAccess access, IEnumerable<SyncRemoteMutation> mutations, CancellationToken cancellationToken)
    {
        var restored = new List<Guid>();
        try
        {
            foreach (var mutation in mutations.Where(mutation => mutation.RecordType == VaultRecordType.Document
                && !mutation.IsDeleted))
            {
                if (mutation.Envelope is null) throw new SyncRecoveryDataException();
                var document = _documents.DecryptSyncDocument(access,
                    new EncryptedDocument(mutation.RecordId, mutation.Revision, mutation.Envelope));
                if (await _download.DownloadAsync(access, document, cancellationToken).ConfigureAwait(false))
                    restored.Add(document.ContentId);
            }
            access.ThrowIfRevoked();
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch
        {
            // Projeção ainda por aplicar: só os ficheiros criados por esta tentativa são lixo.
            foreach (var contentId in restored)
            {
                try { _contents.Delete(contentId); }
                // A causa original continua a ser o erro relevante; um órfão local seguro será
                // recolhido pelo varrimento posterior se o dispositivo também tiver falhado.
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            throw;
        }
    }
}
