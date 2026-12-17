// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>Transforma uma escolha explícita «manter local» numa nova intenção de entrada.</summary>
/// <remarks>
/// Nunca reutiliza a revisão nem o envelope em conflito: ambos pertencem à escrita recusada. A recifra acontece
/// dentro do portão da sessão e a troca de outbox/projeção pertence a uma transação do repositório.
/// </remarks>
public sealed class EntrySyncConflictResolutionService(IVaultRepository repository, VaultService vaults)
{
    private readonly IVaultRepository _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    private readonly VaultService _vaults = vaults ?? throw new ArgumentNullException(nameof(vaults));

    public Task KeepLocalAsync(IVaultSession session, Guid operationId, CancellationToken cancellationToken = default)
        => ResolveAsync(session, operationId, keepBoth: false, cancellationToken);

    /// <summary>Conserva a versão remota e recria a versão local com uma identidade nova.</summary>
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
        EncryptedEntry? replacementEntry = null;
        try
        {
            conflict = (await _repository.ReadSyncOutboxAsync(SyncOutboxState.Conflict, cancellationToken)
                .ConfigureAwait(false)).SingleOrDefault(item => item.OperationId == operationId);
            if (conflict is null || conflict.RecordType != VaultRecordType.Entry)
                throw new InvalidOperationException("O conflito de entrada já não está disponível.");

            var remote = await _repository.ReadEntryAsync(conflict.RecordId, cancellationToken).ConfigureAwait(false);
            var replacement = CreateReplacement(access, conflict, remote, keepBoth, out replacementEntry);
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
            if (replacementEntry is not null) CryptographicOperations.ZeroMemory(replacementEntry.Envelope);
            if (conflict?.Envelope is not null) CryptographicOperations.ZeroMemory(conflict.Envelope);
        }
    }

    private SyncOutboxItem CreateReplacement(VaultAccess access, SyncOutboxItem conflict, EncryptedEntry? remote,
        bool keepBoth, out EncryptedEntry? replacementEntry)
    {
        replacementEntry = null;
        if (conflict.OperationKind == SyncOperationKind.Delete)
        {
            if (keepBoth) throw new InvalidOperationException("Não é possível manter ambas as versões de uma eliminação.");
            if (remote is null) throw new InvalidOperationException("A eliminação já convergiu no servidor.");
            var revision = VaultRecordRevision.Next(remote.Revision);
            return SyncIntentFactory.Create(VaultRecordType.Entry, SyncOperationKind.Delete, remote.EntryId,
                remote.Revision, revision, null);
        }

        if (conflict.Envelope is null)
            throw new InvalidOperationException("O conflito de entrada não contém ciphertext.");
        var local = _vaults.DecryptSyncConflictEntry(access,
            new EncryptedEntry(conflict.RecordId, conflict.Revision, conflict.Envelope), out var unknown);
        var createNewIdentity = keepBoth || conflict.OperationKind == SyncOperationKind.Create || remote is null;
        var chosen = createNewIdentity
            ? local with { Id = NewId(), Revision = VaultRecordRevision.Next() }
            : local with { Id = remote!.EntryId, Revision = VaultRecordRevision.Next(remote.Revision) };
        replacementEntry = _vaults.EncryptSyncConflictEntry(access, chosen, unknown);
        return createNewIdentity
            ? SyncIntentFactory.Create(VaultRecordType.Entry, SyncOperationKind.Create, replacementEntry.EntryId,
                null, replacementEntry.Revision, replacementEntry.Envelope)
            : SyncIntentFactory.Create(VaultRecordType.Entry, SyncOperationKind.Update, replacementEntry.EntryId,
                remote!.Revision, replacementEntry.Revision, replacementEntry.Envelope);
    }

    private static Guid NewId() => new(RandomNumberGenerator.GetBytes(16), bigEndian: true);
}
