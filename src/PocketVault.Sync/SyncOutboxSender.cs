// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.Sync;

/// <summary>Envia a outbox durável, sem criar operações nem repetir pedidos por iniciativa própria.</summary>
/// <remarks>
/// O <see cref="SyncRecordWriter"/> recebe um <see cref="HttpClient"/> já autorizado pela fronteira que compõe
/// sync. Esta classe não conhece bearer, password, VEK ou plaintext: só recebe ciphertext que já estava na outbox.
/// Uma operação só sai de <see cref="SyncOutboxState.Pending"/> depois de a resposta ter sido validada. Se marcar o
/// estado local falhar depois de o Server aceitar, repetir a mesma operação mantém a chave de idempotência original.
/// </remarks>
public sealed class SyncOutboxSender : ISyncOutboxDispatcher
{
    private readonly IVaultRepository _repository;
    private readonly SyncRecordWriter _writer;

    public SyncOutboxSender(IVaultRepository repository, SyncRecordWriter writer)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _writer = writer ?? throw new ArgumentNullException(nameof(writer));
    }

    /// <summary>Processa cada intenção pendente uma vez, por ordem durável.</summary>
    /// <remarks>
    /// Uma falha de transporte propaga-se e deixa a operação pendente para uma execução futura. Um conflito CAS é um
    /// resultado previsto: fica marcado como conflito e as operações seguintes continuam, para não transformar uma
    /// divergência num bloqueio global do sync.
    /// </remarks>
    public async Task<SyncOutboxDispatchResult> SendPendingAsync(Guid vaultId,
        CancellationToken cancellationToken = default)
        => await SendPendingAsync(vaultId, new Dictionary<Guid, Guid>(), cancellationToken).ConfigureAwait(false);

    public async Task<SyncOutboxDispatchResult> SendPendingAsync(Guid vaultId,
        IReadOnlyDictionary<Guid, Guid> documentContentIds, CancellationToken cancellationToken = default)
    {
        if (vaultId == Guid.Empty) throw new ArgumentException("A vault identifier is required.", nameof(vaultId));
        ArgumentNullException.ThrowIfNull(documentContentIds);
        var pending = await _repository.ReadSyncOutboxAsync(SyncOutboxState.Pending, cancellationToken)
            .ConfigureAwait(false);
        var applied = 0;
        try
        {
            foreach (var item in pending)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Validate(item);
                var outcome = await SendAsync(vaultId, item, documentContentIds, cancellationToken).ConfigureAwait(false);
                var state = outcome == SyncWriteOutcome.Applied ? SyncOutboxState.Applied : SyncOutboxState.Conflict;
                await _repository.MarkSyncIntentAsync(item.OperationId, state, cancellationToken).ConfigureAwait(false);
                if (state == SyncOutboxState.Applied) applied++;
            }
            var unresolved = await _repository.ReadSyncOutboxAsync(SyncOutboxState.Conflict, cancellationToken)
                .ConfigureAwait(false);
            return new SyncOutboxDispatchResult(applied, unresolved.Count);
        }
        finally
        {
            foreach (var item in pending)
                if (item.Envelope is not null) CryptographicOperations.ZeroMemory(item.Envelope);
        }
    }

    public Task<SyncOutboxDispatchResult> DispatchAsync(Guid vaultId, CancellationToken cancellationToken = default)
        => SendPendingAsync(vaultId, cancellationToken);

    public Task<SyncOutboxDispatchResult> DispatchAsync(Guid vaultId,
        IReadOnlyDictionary<Guid, Guid> documentContentIds, CancellationToken cancellationToken = default)
        => SendPendingAsync(vaultId, documentContentIds, cancellationToken);

    private Task<SyncWriteOutcome> SendAsync(Guid vaultId, SyncOutboxItem item,
        IReadOnlyDictionary<Guid, Guid> documentContentIds, CancellationToken cancellationToken) =>
        item.OperationKind switch
        {
            SyncOperationKind.Create => _writer.CreateAsync(vaultId, RecordType(item.RecordType),
                new SyncRecord(item.RecordId, item.Revision, item.Envelope!), item.IdempotencyKey, cancellationToken,
                GetDocumentContentId(item, documentContentIds)),
            SyncOperationKind.Update => _writer.UpdateAsync(vaultId, RecordType(item.RecordType), item.RecordId,
                item.ExpectedRevision!.Value, item.Revision, item.Envelope!, item.IdempotencyKey, cancellationToken,
                GetDocumentContentId(item, documentContentIds)),
            SyncOperationKind.Delete => _writer.DeleteAsync(vaultId, RecordType(item.RecordType), item.RecordId,
                item.ExpectedRevision!.Value, item.Revision, item.IdempotencyKey, cancellationToken),
            _ => throw InvalidQueue()
        };

    private static Guid? GetDocumentContentId(SyncOutboxItem item, IReadOnlyDictionary<Guid, Guid> ids) =>
        item.RecordType == VaultRecordType.Document
            ? ids.TryGetValue(item.OperationId, out var id) ? id : null
            : null;

    private static void Validate(SyncOutboxItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.State != SyncOutboxState.Pending || item.OperationId == Guid.Empty || item.IdempotencyKey == Guid.Empty
            || item.RecordId == Guid.Empty || !VaultRecordRevision.IsValid(item.Revision))
            throw InvalidQueue();
        _ = RecordType(item.RecordType);
        if (item.OperationKind == SyncOperationKind.Create)
        {
            if (item.ExpectedRevision is not null || item.Envelope is null) throw InvalidQueue();
        }
        else if (item.OperationKind is SyncOperationKind.Update or SyncOperationKind.Delete)
        {
            if (!item.ExpectedRevision.HasValue || !VaultRecordRevision.IsValid(item.ExpectedRevision.Value))
                throw InvalidQueue();
            if (item.OperationKind == SyncOperationKind.Delete ? item.Envelope is not null : item.Envelope is null)
                throw InvalidQueue();
        }
        else throw InvalidQueue();

        if (item.Envelope is { } envelope
            && (envelope.Length == 0 || envelope.Length > SyncEnvelopeLimits.For(RecordType(item.RecordType))))
            throw InvalidQueue();
    }

    private static SyncRecordType RecordType(VaultRecordType type) => type switch
    {
        VaultRecordType.Entry => SyncRecordType.Entry,
        VaultRecordType.Note => SyncRecordType.Note,
        VaultRecordType.Document => SyncRecordType.Document,
        _ => throw InvalidQueue()
    };

    private static SyncTransportException InvalidQueue() =>
        new("The local sync queue is invalid.");
}

