// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Cryptography;

namespace PocketVault.Core.Vaults;

public enum KdfAlgorithm : byte
{
    Argon2id = 1
}

public sealed record VaultHeader(
    byte FormatVersion,
    uint SchemaVersion,
    Guid VaultId,
    KdfAlgorithm KdfAlgorithm,
    KdfParameters KdfParameters,
    byte[] Salt,
    Guid VaultKeyId,
    byte[] WrappedVaultKey);

public sealed record EncryptedEntry(Guid EntryId, long Revision, byte[] Envelope);

/// <summary>A note as it sits on disk: an opaque envelope and the concurrency revision.</summary>
public sealed record EncryptedNote(Guid NoteId, long Revision, byte[] Envelope);

/// <summary>
/// A linha de um documento: o identificador, a revisão, e tudo o resto dentro do envelope.
/// </summary>
/// <remarks>Só o `documentId` (chave primária) e a revisão estão em claro; sem colunas de nome, tamanho, `contentId` nem ligações a entradas.</remarks>
public sealed record EncryptedDocument(Guid DocumentId, long Revision, byte[] Envelope);

public interface IVaultRepository
{
    Task CreateAsync(VaultHeader header, CancellationToken cancellationToken = default);
    Task<VaultHeader> ReadHeaderAsync(CancellationToken cancellationToken = default);
    Task UpdateHeaderAsync(VaultHeader header, CancellationToken cancellationToken = default);
    async Task<VaultSecurityMetadata?> ReadSecurityMetadataAsync(Guid vaultId, CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        return null;
    }

    Task ReplaceSecurityMetadataAsync(VaultSecurityMetadata metadata, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    /// <summary>Substitui metadata enquanto a sessão ainda não foi revogada.</summary>
    Task ReplaceSecurityMetadataAsync(VaultSecurityMetadata metadata, VaultAccess access,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        access.ThrowIfRevoked();
        return ReplaceSecurityMetadataAsync(metadata, cancellationToken);
    }
    Task<IReadOnlyList<EncryptedEntry>> ReadEntriesAsync(CancellationToken cancellationToken = default);
    Task<EncryptedEntry?> ReadEntryAsync(Guid entryId, CancellationToken cancellationToken = default);
    Task CreateEntryAsync(EncryptedEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts a batch inside one connection and one transaction, so a bulk import pays one
    /// journal and one flush for the whole batch instead of one per row.
    /// </summary>
    Task CreateEntriesAsync(IReadOnlyList<EncryptedEntry> entries, CancellationToken cancellationToken = default);
    Task<bool> UpdateEntryAsync(EncryptedEntry entry, long expectedRevision, CancellationToken cancellationToken = default);

    /// <summary>Atualiza vários registos por CAS, confirmando-os todos ou nenhum.</summary>
    Task<bool> UpdateEntriesAsync(IReadOnlyList<(EncryptedEntry Entry, long ExpectedRevision)> entries,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("This vault repository cannot update entries atomically.");
    Task<bool> DeleteEntryAsync(Guid entryId, long expectedRevision, CancellationToken cancellationToken = default);

    // Notas: corpos por omissão aditivos; só o repositório SQLite as implementa de facto.
    Task<IReadOnlyList<EncryptedNote>> ReadNotesAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<EncryptedNote>>([]);

    Task<EncryptedNote?> ReadNoteAsync(Guid noteId, CancellationToken cancellationToken = default)
        => Task.FromResult<EncryptedNote?>(null);

    Task CreateNoteAsync(EncryptedNote note, CancellationToken cancellationToken = default) => Task.CompletedTask;

    Task<bool> UpdateNoteAsync(EncryptedNote note, long expectedRevision, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    Task<bool> DeleteNoteAsync(Guid noteId, long expectedRevision, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    // Documentos (esquema 2): um cofre ainda no esquema 1 responde «nenhum» a todas as leituras.
    Task<IReadOnlyList<EncryptedDocument>> ReadDocumentsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<EncryptedDocument>>([]);

    Task<EncryptedDocument?> ReadDocumentAsync(Guid documentId, CancellationToken cancellationToken = default)
        => Task.FromResult<EncryptedDocument?>(null);

    Task CreateDocumentAsync(EncryptedDocument document, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    Task<bool> UpdateDocumentAsync(EncryptedDocument document, long expectedRevision, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    Task<bool> DeleteDocumentAsync(Guid documentId, long expectedRevision, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    /// <summary>
    /// Cria a tabela dos documentos e grava o cabeçalho migrado, numa transação só.
    /// </summary>
    /// <remarks>
    /// O cabeçalho chega já com a VEK reembrulhada sob o AAD do esquema novo (a criptografia é de
    /// quem chama); tabela e cabeçalho vão juntos para o esquema declarado nunca divergir da estrutura.
    /// Idempotente: devolve <c>false</c> se o cofre já estiver no esquema dos documentos.
    /// </remarks>
    Task<bool> MigrateToDocumentsSchemaAsync(VaultHeader migratedHeader, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    /// <summary>Cria a estrutura aditiva da outbox, cursor e tombstones locais.</summary>
    Task<bool> MigrateToSyncSchemaAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    /// <summary>Indica se a migração local de sync já foi concluída.</summary>
    Task<bool> HasSyncSchemaAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    Task EnqueueSyncIntentAsync(SyncOutboxItem item, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    Task<IReadOnlyList<SyncOutboxItem>> ReadSyncOutboxAsync(SyncOutboxState state = SyncOutboxState.Pending,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<SyncOutboxItem>>([]);

    Task MarkSyncIntentAsync(Guid operationId, SyncOutboxState state, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    Task<IReadOnlyList<SyncConflict>> ReadSyncConflictsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<SyncConflict>>([]);

    /// <summary>Descarta uma intenção apenas depois de a pessoa escolher manter o estado remoto.</summary>
    Task DiscardSyncConflictAsync(Guid operationId, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    /// <summary>
    /// Substitui uma intenção em conflito por uma mutação pendente, alterando também a projeção local numa só transação.
    /// </summary>
    /// <remarks>
    /// A nova intenção já transporta ciphertext recifrado pela aplicação e a revisão esperada da projeção remota.
    /// Devolve <c>false</c> se essa projeção mudou antes do commit; nesse caso o conflito original fica intacto.
    /// </remarks>
    Task<bool> ReplaceSyncConflictAsync(Guid conflictOperationId, SyncOutboxItem replacement,
        CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    Task<SyncCursor> ReadSyncCursorAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(new SyncCursor(0));

    Task SaveSyncCursorAsync(SyncCursor cursor, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    Task<IReadOnlyList<SyncTombstone>> ReadSyncTombstonesAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<SyncTombstone>>([]);

    Task SaveSyncTombstoneAsync(SyncTombstone tombstone, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    /// <summary>
    /// Aplica uma página remota coalescida e avança o cursor na mesma transação local.
    /// </summary>
    /// <remarks>Não pode substituir um registo com intenção pendente: isso é um conflito, não uma escrita remota silenciosa.</remarks>
    Task ApplyRemoteSyncBatchAsync(SyncRemoteApplyBatch batch, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("This vault repository cannot apply remote sync changes.");

    /// <summary>
    /// Troca a projeção remota inteira por uma recuperação já validada, numa única transação local.
    /// </summary>
    /// <remarks>
    /// Trabalho pendente ou em conflito na outbox aborta antes de qualquer alteração: a recuperação nunca escolhe
    /// silenciosamente entre o estado remoto e a intenção local.
    /// </remarks>
    Task ReplaceWithSyncSnapshotRecoveryAsync(SyncSnapshotRecovery recovery,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This vault repository cannot replace the remote sync projection.");

    Task CreateEntryWithSyncIntentAsync(EncryptedEntry entry, SyncOutboxItem intent,
        CancellationToken cancellationToken = default)
        => CreateEntryAsync(entry, cancellationToken);

    async Task CreateEntriesWithSyncIntentsAsync(
        IReadOnlyList<(EncryptedEntry Entry, SyncOutboxItem Intent)> entries,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        foreach (var (entry, intent) in entries)
            await CreateEntryWithSyncIntentAsync(entry, intent, cancellationToken).ConfigureAwait(false);
    }

    Task<bool> UpdateEntryWithSyncIntentAsync(EncryptedEntry entry, long expectedRevision, SyncOutboxItem intent,
        CancellationToken cancellationToken = default)
        => UpdateEntryAsync(entry, expectedRevision, cancellationToken);

    /// <summary>Atualiza vários registos e grava os intents correspondentes na mesma transação.</summary>
    Task<bool> UpdateEntriesWithSyncIntentsAsync(
        IReadOnlyList<(EncryptedEntry Entry, long ExpectedRevision, SyncOutboxItem Intent)> entries,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("This vault repository cannot update entries and sync intents atomically.");

    Task<bool> DeleteEntryWithSyncIntentAsync(Guid entryId, long expectedRevision, SyncOutboxItem intent,
        CancellationToken cancellationToken = default)
        => DeleteEntryAsync(entryId, expectedRevision, cancellationToken);

    Task CreateNoteWithSyncIntentAsync(EncryptedNote note, SyncOutboxItem intent,
        CancellationToken cancellationToken = default)
        => CreateNoteAsync(note, cancellationToken);

    Task<bool> UpdateNoteWithSyncIntentAsync(EncryptedNote note, long expectedRevision, SyncOutboxItem intent,
        CancellationToken cancellationToken = default)
        => UpdateNoteAsync(note, expectedRevision, cancellationToken);

    Task<bool> DeleteNoteWithSyncIntentAsync(Guid noteId, long expectedRevision, SyncOutboxItem intent,
        CancellationToken cancellationToken = default)
        => DeleteNoteAsync(noteId, expectedRevision, cancellationToken);

    Task CreateDocumentWithSyncIntentAsync(EncryptedDocument document, SyncOutboxItem intent,
        CancellationToken cancellationToken = default)
        => CreateDocumentAsync(document, cancellationToken);

    Task<bool> UpdateDocumentWithSyncIntentAsync(EncryptedDocument document, long expectedRevision, SyncOutboxItem intent,
        CancellationToken cancellationToken = default)
        => UpdateDocumentAsync(document, expectedRevision, cancellationToken);

    Task<bool> DeleteDocumentWithSyncIntentAsync(Guid documentId, long expectedRevision, SyncOutboxItem intent,
        CancellationToken cancellationToken = default)
        => DeleteDocumentAsync(documentId, expectedRevision, cancellationToken);
}

/// <summary>Application boundary for vault creation and authenticated opening (no durable unlocked session).</summary>
public interface IVaultService
{
    Task CreateAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default);
    Task<VaultAccess> OpenAsync(ReadOnlyMemory<byte> masterPassword, CancellationToken cancellationToken = default);
    Task ChangeMasterPasswordAsync(VaultAccess access, ReadOnlyMemory<byte> currentMasterPassword, ReadOnlyMemory<byte> newMasterPassword, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LoginEntry>> ReadEntriesAsync(VaultAccess access, CancellationToken cancellationToken = default);
    Task<LoginEntry?> ReadEntryAsync(VaultAccess access, Guid entryId, CancellationToken cancellationToken = default);
    Task<LoginEntry> CreateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Encrypts one entry at a time and writes the envelopes in bounded batches, so plaintext for
    /// at most one entry exists at any moment. Returns how many entries were written.
    /// </summary>
    Task<int> ImportEntriesAsync(VaultAccess access, IAsyncEnumerable<LoginEntry> entries, int batchSize, IProgress<int>? written, CancellationToken cancellationToken = default);
    Task<LoginEntry> UpdateEntryAsync(VaultAccess access, LoginEntry entry, CancellationToken cancellationToken = default);

    /// <summary>Atualiza várias entradas de uma vez, com CAS e atomicidade de lote.</summary>
    Task<IReadOnlyList<LoginEntry>> UpdateEntriesAsync(VaultAccess access, IReadOnlyList<LoginEntry> entries,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("This vault service cannot update entries atomically.");
    Task DeleteEntryAsync(VaultAccess access, Guid entryId, long expectedRevision, CancellationToken cancellationToken = default);
}

public sealed class VaultAccess : IDisposable
{
    private SensitiveBuffer? _vaultKey;
    // Bit 0 = revogado; bit 1 = uma escrita que ganhou a linearização e está a concluir.
    private int _commitState;

    public VaultAccess(VaultHeader header, SensitiveBuffer vaultKey)
    {
        Header = header ?? throw new ArgumentNullException(nameof(header));
        _vaultKey = vaultKey ?? throw new ArgumentNullException(nameof(vaultKey));
    }

    public VaultHeader Header { get; private set; }

    /// <summary>True once the key has been revoked, whether by lock, dispose or volume loss.</summary>
    public bool IsRevoked => (Volatile.Read(ref _commitState) & 1) != 0;

    public ReadOnlySpan<byte> VaultKey
    {
        get
        {
            ThrowIfRevoked();
            var vaultKey = _vaultKey ?? throw new ObjectDisposedException(nameof(VaultAccess));
            return vaultKey.Span;
        }
    }

    /// <summary>
    /// The commit barrier. A span already taken over the zeroed key silently reads zeros, so
    /// callers must check this before anything computed with the key reaches persistence;
    /// otherwise a write racing the revocation would store an envelope nobody can decrypt.
    /// </summary>
    public void ThrowIfRevoked()
    {
        if (IsRevoked) throw new VaultLockedException();
    }

    /// <summary>
    /// Lineariza uma escrita sensível contra o lock: ou a escrita adquire este ponto antes da
    /// revogação e termina como operação já admitida, ou a revogação ganha e a escrita nem começa.
    /// </summary>
    public async Task<T> CommitAsync<T>(Func<Task<T>> commit)
    {
        ArgumentNullException.ThrowIfNull(commit);
        if (Interlocked.CompareExchange(ref _commitState, 2, 0) != 0)
            throw new VaultLockedException();
        try { return await commit().ConfigureAwait(false); }
        finally
        {
            while (true)
            {
                var state = Volatile.Read(ref _commitState);
                var after = state & ~2;
                if (Interlocked.CompareExchange(ref _commitState, after, state) == state) break;
            }
        }
    }

    /// <summary>
    /// Invalidates the key and zeroes it. Synchronous, allocation-free, idempotent, thread-safe:
    /// it must never wait or throw. The flag is set before the buffer is cleared so no in-flight
    /// operation can commit with a key that is already gone.
    /// </summary>
    public void Revoke()
    {
        Interlocked.Or(ref _commitState, 1);
        Interlocked.Exchange(ref _vaultKey, null)?.Dispose();
    }

    public void Dispose() => Revoke();

    /// <summary>Updates non-secret authenticated header metadata after an atomic rewrap.</summary>
    public void ReplaceHeader(VaultHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        if (header.VaultId != Header.VaultId || header.VaultKeyId != Header.VaultKeyId)
            throw new InvalidOperationException("A vault access object cannot change vault identity.");
        Header = header;
    }
}

public sealed class VaultConcurrencyException : Exception
{
    public VaultConcurrencyException() : base("The entry was changed by another operation.") { }
}
