// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>Transforma escolhas explícitas de documento em intents pendentes sem reutilizar conteúdo opaco.</summary>
public sealed class DocumentSyncConflictResolutionService(IVaultRepository repository, VaultDocumentService documents)
{
    private readonly IVaultRepository _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    private readonly VaultDocumentService _documents = documents ?? throw new ArgumentNullException(nameof(documents));

    public Task KeepLocalAsync(IVaultSession session, Guid operationId, CancellationToken cancellationToken = default)
        => ResolveAsync(session, operationId, keepBoth: false, cancellationToken);

    /// <summary>Conserva a projeção remota e recria a versão local sob outra identidade.</summary>
    public Task KeepBothAsync(IVaultSession session, Guid operationId, CancellationToken cancellationToken = default)
        => ResolveAsync(session, operationId, keepBoth: true, cancellationToken);

    private Task ResolveAsync(IVaultSession session, Guid operationId, bool keepBoth, CancellationToken cancellationToken)
    {
        if (session is not VaultSession owned) throw new ArgumentException("The session is not owned by PocketVault.", nameof(session));
        if (operationId == Guid.Empty) throw new ArgumentException("A sync operation identifier is required.", nameof(operationId));
        return owned.RunWithAccessAsync(async (access, token) =>
        {
            await ResolveAsync(access, operationId, keepBoth, token).ConfigureAwait(false);
            return true;
        }, cancellationToken);
    }

    private async Task ResolveAsync(VaultAccess access, Guid operationId, bool keepBoth, CancellationToken cancellationToken)
    {
        SyncOutboxItem? conflict = null;
        EncryptedDocument? replacementDocument = null;
        Guid reencryptedContentId = Guid.Empty;
        var replacementCommitted = false;
        try
        {
            conflict = (await _repository.ReadSyncOutboxAsync(SyncOutboxState.Conflict, cancellationToken).ConfigureAwait(false))
                .SingleOrDefault(item => item.OperationId == operationId);
            if (conflict is null || conflict.RecordType != VaultRecordType.Document)
                throw new InvalidOperationException("Este conflito de documento não pode manter a versão local.");
            var remote = await _repository.ReadDocumentAsync(conflict.RecordId, cancellationToken).ConfigureAwait(false);
            if (conflict.OperationKind == SyncOperationKind.Delete)
            {
                if (keepBoth) throw new InvalidOperationException("Não é possível manter ambas as versões de uma eliminação.");
                if (remote is null) throw new InvalidOperationException("A eliminação do documento já convergiu no servidor.");
                var deleteReplacement = SyncIntentFactory.Create(VaultRecordType.Document, SyncOperationKind.Delete, remote.DocumentId,
                    remote.Revision, VaultRecordRevision.Next(remote.Revision), null);
                access.ThrowIfRevoked();
                if (!await _repository.ReplaceSyncConflictAsync(operationId, deleteReplacement, cancellationToken).ConfigureAwait(false))
                    throw new VaultConcurrencyException();
                return;
            }

            if (conflict.OperationKind is not SyncOperationKind.Create and not SyncOperationKind.Update || conflict.Envelope is null)
                throw new InvalidOperationException("Este conflito de documento não contém uma versão local recifrável.");
            var local = _documents.DecryptSyncDocument(access, new EncryptedDocument(conflict.RecordId, conflict.Revision, conflict.Envelope));
            var createNewIdentity = keepBoth || conflict.OperationKind == SyncOperationKind.Create || remote is null;
            DocumentMetadata chosen;
            long? remoteRevision = null;
            if (createNewIdentity)
                chosen = await _documents.ReencryptSyncConflictDocumentAsync(access, local, NewId(), cancellationToken).ConfigureAwait(false);
            else
            {
                var activeRemote = remote ?? throw new VaultConcurrencyException();
                remoteRevision = activeRemote.Revision;
                chosen = local with { DocumentId = activeRemote.DocumentId, Revision = VaultRecordRevision.Next(activeRemote.Revision) };
            }
            if (createNewIdentity) reencryptedContentId = chosen.ContentId;
            replacementDocument = _documents.EncryptSyncConflictDocument(access, chosen);
            var replacement = createNewIdentity
                ? SyncIntentFactory.Create(VaultRecordType.Document, SyncOperationKind.Create, replacementDocument.DocumentId,
                    null, replacementDocument.Revision, replacementDocument.Envelope)
                : SyncIntentFactory.Create(VaultRecordType.Document, SyncOperationKind.Update, replacementDocument.DocumentId,
                    remoteRevision ?? throw new VaultConcurrencyException(), replacementDocument.Revision, replacementDocument.Envelope);
            try
            {
                access.ThrowIfRevoked();
                if (!await _repository.ReplaceSyncConflictAsync(operationId, replacement, cancellationToken).ConfigureAwait(false))
                    throw new VaultConcurrencyException();
                replacementCommitted = true;
            }
            finally { if (replacement.Envelope is not null) CryptographicOperations.ZeroMemory(replacement.Envelope); }
        }
        finally
        {
            if (!replacementCommitted && reencryptedContentId != Guid.Empty)
                _documents.DeleteUncommittedSyncConflictContent(reencryptedContentId);
            if (replacementDocument is not null) CryptographicOperations.ZeroMemory(replacementDocument.Envelope);
            if (conflict?.Envelope is not null) CryptographicOperations.ZeroMemory(conflict.Envelope);
        }
    }

    private static Guid NewId() => new(RandomNumberGenerator.GetBytes(16), bigEndian: true);
}
