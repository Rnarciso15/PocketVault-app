// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Notes;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>Transforma uma escolha explícita «manter local» numa nova intenção de nota.</summary>
public sealed class NoteSyncConflictResolutionService(IVaultRepository repository, VaultNoteService notes)
{
    private readonly IVaultRepository _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    private readonly VaultNoteService _notes = notes ?? throw new ArgumentNullException(nameof(notes));

    public Task KeepLocalAsync(IVaultSession session, Guid operationId, CancellationToken cancellationToken = default)
        => ResolveAsync(session, operationId, keepBoth: false, cancellationToken);

    /// <summary>Conserva a nota remota e cria uma identidade nova para a versão local.</summary>
    public Task KeepBothAsync(IVaultSession session, Guid operationId, CancellationToken cancellationToken = default)
        => ResolveAsync(session, operationId, keepBoth: true, cancellationToken);

    private Task ResolveAsync(IVaultSession session, Guid operationId, bool keepBoth, CancellationToken cancellationToken)
    {
        if (session is not VaultSession owned)
            throw new ArgumentException("The session is not owned by PocketVault.", nameof(session));
        if (operationId == Guid.Empty)
            throw new ArgumentException("A sync operation identifier is required.", nameof(operationId));
        return owned.RunWithAccessAsync(async (access, token) =>
        {
            await ResolveAsync(access, operationId, keepBoth, token).ConfigureAwait(false);
            return true;
        }, cancellationToken);
    }

    private async Task ResolveAsync(VaultAccess access, Guid operationId, bool keepBoth, CancellationToken cancellationToken)
    {
        SyncOutboxItem? conflict = null;
        EncryptedNote? replacementNote = null;
        try
        {
            conflict = (await _repository.ReadSyncOutboxAsync(SyncOutboxState.Conflict, cancellationToken)
                .ConfigureAwait(false)).SingleOrDefault(item => item.OperationId == operationId);
            if (conflict is null || conflict.RecordType != VaultRecordType.Note)
                throw new InvalidOperationException("O conflito de nota já não está disponível.");

            var remote = await _repository.ReadNoteAsync(conflict.RecordId, cancellationToken).ConfigureAwait(false);
            var replacement = CreateReplacement(access, conflict, remote, keepBoth, out replacementNote);
            try
            {
                access.ThrowIfRevoked();
                if (!await _repository.ReplaceSyncConflictAsync(operationId, replacement, cancellationToken).ConfigureAwait(false))
                    throw new VaultConcurrencyException();
            }
            finally
            {
                if (replacement.Envelope is not null) CryptographicOperations.ZeroMemory(replacement.Envelope);
            }
        }
        finally
        {
            if (replacementNote is not null) CryptographicOperations.ZeroMemory(replacementNote.Envelope);
            if (conflict?.Envelope is not null) CryptographicOperations.ZeroMemory(conflict.Envelope);
        }
    }

    private SyncOutboxItem CreateReplacement(VaultAccess access, SyncOutboxItem conflict, EncryptedNote? remote,
        bool keepBoth, out EncryptedNote? replacementNote)
    {
        replacementNote = null;
        if (conflict.OperationKind == SyncOperationKind.Delete)
        {
            if (keepBoth) throw new InvalidOperationException("Não é possível manter ambas as versões de uma eliminação.");
            if (remote is null) throw new InvalidOperationException("A eliminação já convergiu no servidor.");
            var revision = VaultRecordRevision.Next(remote.Revision);
            return SyncIntentFactory.Create(VaultRecordType.Note, SyncOperationKind.Delete, remote.NoteId,
                remote.Revision, revision, null);
        }

        if (conflict.Envelope is null)
            throw new InvalidOperationException("O conflito de nota não contém ciphertext.");
        var local = _notes.DecryptSyncConflictNote(access,
            new EncryptedNote(conflict.RecordId, conflict.Revision, conflict.Envelope));
        var createNewIdentity = keepBoth || conflict.OperationKind == SyncOperationKind.Create || remote is null;
        var chosen = createNewIdentity
            ? local with { Id = NewId(), Revision = VaultRecordRevision.Next() }
            : local with { Id = remote!.NoteId, Revision = VaultRecordRevision.Next(remote.Revision) };
        replacementNote = _notes.EncryptSyncConflictNote(access, chosen);
        return createNewIdentity
            ? SyncIntentFactory.Create(VaultRecordType.Note, SyncOperationKind.Create, replacementNote.NoteId,
                null, replacementNote.Revision, replacementNote.Envelope)
            : SyncIntentFactory.Create(VaultRecordType.Note, SyncOperationKind.Update, replacementNote.NoteId,
                remote!.Revision, replacementNote.Revision, replacementNote.Envelope);
    }

    private static Guid NewId() => new(RandomNumberGenerator.GetBytes(16), bigEndian: true);
}
