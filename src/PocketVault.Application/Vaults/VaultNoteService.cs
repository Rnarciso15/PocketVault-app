// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Notes;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>
/// Notes under the vault key, using the same envelope and the same rules as entries.
/// </summary>
/// <remarks>
/// The authenticated purpose is <see cref="EnvelopePurpose.VaultNote"/> (not <c>VaultEntry</c>) and the
/// context includes the note and vault ids, so an envelope cannot be read as a password or moved
/// between records or vaults.
///
/// Every write calls <see cref="VaultAccess.ThrowIfRevoked"/> immediately before persisting
/// (security invariant 16).
/// </remarks>
public sealed class VaultNoteService
{
    private readonly IVaultRepository _repository;
    private readonly ICryptoService _crypto;

    public VaultNoteService(IVaultRepository repository, ICryptoService crypto)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));
    }

    public async Task<IReadOnlyList<Note>> ReadNotesAsync(VaultAccess access, CancellationToken cancellationToken = default)
    {
        var header = ValidateAccess(access);
        var stored = await _repository.ReadNotesAsync(cancellationToken).ConfigureAwait(false);
        var notes = new List<Note>(stored.Count);
        foreach (var encrypted in stored) notes.Add(Decrypt(header, access.VaultKey, encrypted));
        return notes;
    }

    /// <summary>
    /// Autentica e decifra cada nota pelo caminho normal e deita fora o resultado. Ver
    /// <see cref="VaultService.VerifyEntriesAsync"/>.
    /// </summary>
    public async Task<int> VerifyNotesAsync(VaultAccess access, Action<int>? verified, CancellationToken cancellationToken)
    {
        var header = ValidateAccess(access);
        var stored = await _repository.ReadNotesAsync(cancellationToken).ConfigureAwait(false);
        for (var index = 0; index < stored.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { _ = Decrypt(header, access.VaultKey, stored[index]); }
            catch (Exception exception) when (exception is VaultAuthenticationException or VaultFormatException or ArgumentException or FormatException or InvalidOperationException)
            {
                throw new PocketVault.Core.Backups.BackupIntegrityException("nota", index, exception);
            }
            verified?.Invoke(index + 1);
        }
        return stored.Count;
    }

    public async Task<Note?> ReadNoteAsync(VaultAccess access, Guid noteId, CancellationToken cancellationToken = default)
    {
        var header = ValidateAccess(access);
        var encrypted = await _repository.ReadNoteAsync(noteId, cancellationToken).ConfigureAwait(false);
        return encrypted is null ? null : Decrypt(header, access.VaultKey, encrypted);
    }

    public async Task<Note> CreateNoteAsync(VaultAccess access, Note note, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(note);
        var header = ValidateAccess(access);
        var created = note with { Id = note.Id == Guid.Empty ? Guid.NewGuid() : note.Id, Revision = NextRevision() };
        var encrypted = Encrypt(header, access.VaultKey, created);
        try
        {
            access.ThrowIfRevoked();
            var hasSync = await _repository.HasSyncSchemaAsync(cancellationToken).ConfigureAwait(false);
            access.ThrowIfRevoked();
            if (hasSync)
            {
                var intent = SyncIntentFactory.Create(VaultRecordType.Note, SyncOperationKind.Create,
                    encrypted.NoteId, null, encrypted.Revision, encrypted.Envelope);
                await _repository.CreateNoteWithSyncIntentAsync(encrypted, intent, cancellationToken).ConfigureAwait(false);
            }
            else await _repository.CreateNoteAsync(encrypted, cancellationToken).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(encrypted.Envelope); }
        return created;
    }

    public async Task<Note> UpdateNoteAsync(VaultAccess access, Note note, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(note);
        var header = ValidateAccess(access);
        if (note.Id == Guid.Empty || note.Revision < 1) throw new VaultFormatException("The note revision is invalid.");
        var updated = note with { Revision = NextRevision(note.Revision), UpdatedUtc = DateTimeOffset.UtcNow };
        var encrypted = Encrypt(header, access.VaultKey, updated);
        try
        {
            access.ThrowIfRevoked();
            var hasSync = await _repository.HasSyncSchemaAsync(cancellationToken).ConfigureAwait(false);
            access.ThrowIfRevoked();
            var updatedWithIntent = hasSync
                ? await _repository.UpdateNoteWithSyncIntentAsync(encrypted, note.Revision,
                    SyncIntentFactory.Create(VaultRecordType.Note, SyncOperationKind.Update, encrypted.NoteId,
                        note.Revision, encrypted.Revision, encrypted.Envelope), cancellationToken).ConfigureAwait(false)
                : await _repository.UpdateNoteAsync(encrypted, note.Revision, cancellationToken).ConfigureAwait(false);
            if (!updatedWithIntent)
                throw new VaultConcurrencyException();
        }
        finally { CryptographicOperations.ZeroMemory(encrypted.Envelope); }
        return updated;
    }

    public async Task DeleteNoteAsync(VaultAccess access, Guid noteId, long expectedRevision, CancellationToken cancellationToken = default)
    {
        _ = ValidateAccess(access);
        if (noteId == Guid.Empty || expectedRevision < 1) throw new VaultFormatException("The note revision is invalid.");
        access.ThrowIfRevoked();
        var tombstoneRevision = NextRevision(expectedRevision);
        var deleted = await _repository.HasSyncSchemaAsync(cancellationToken).ConfigureAwait(false)
            ? await _repository.DeleteNoteWithSyncIntentAsync(noteId, expectedRevision,
                SyncIntentFactory.Create(VaultRecordType.Note, SyncOperationKind.Delete, noteId, expectedRevision,
                    tombstoneRevision, null), cancellationToken).ConfigureAwait(false)
            : await _repository.DeleteNoteAsync(noteId, expectedRevision, cancellationToken).ConfigureAwait(false);
        if (!deleted)
            throw new VaultConcurrencyException();
    }

    /// <summary>Decifra uma nota em conflito apenas dentro de uma sessão desbloqueada.</summary>
    internal Note DecryptSyncConflictNote(VaultAccess access, EncryptedNote encrypted)
    {
        ArgumentNullException.ThrowIfNull(encrypted);
        return Decrypt(ValidateAccess(access), access.VaultKey, encrypted);
    }

    /// <summary>Recifra uma escolha explícita de conflito de nota.</summary>
    internal EncryptedNote EncryptSyncConflictNote(VaultAccess access, Note note)
    {
        ArgumentNullException.ThrowIfNull(note);
        return Encrypt(ValidateAccess(access), access.VaultKey, note);
    }

    private EncryptedNote Encrypt(VaultHeader header, ReadOnlySpan<byte> vaultKey, Note note)
    {
        byte[]? plaintext = null;
        try
        {
            plaintext = VaultNotePayloadCodec.Serialize(note);
            var context = new EnvelopeContext(EnvelopePurpose.VaultNote, header.VaultKeyId, VaultEnvelopeBinding.Version, note.Id, header.VaultId);
            return new EncryptedNote(note.Id, note.Revision, CryptoEnvelopeCodec.Serialize(_crypto.Encrypt(plaintext, vaultKey, context)));
        }
        finally { if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext); }
    }

    private Note Decrypt(VaultHeader header, ReadOnlySpan<byte> vaultKey, EncryptedNote encrypted)
    {
        byte[]? plaintext = null;
        try
        {
            var envelope = CryptoEnvelopeCodec.Deserialize(encrypted.Envelope, header.VaultId);
            var expected = new EnvelopeContext(EnvelopePurpose.VaultNote, header.VaultKeyId, VaultEnvelopeBinding.Version, encrypted.NoteId, header.VaultId);
            if (envelope.Context != expected) throw new VaultFormatException("The encrypted note context is invalid.");
            plaintext = _crypto.Decrypt(envelope, vaultKey);
            var note = VaultNotePayloadCodec.Deserialize(plaintext, encrypted.Revision);
            if (note.Id != encrypted.NoteId) throw new VaultFormatException("The encrypted note identifier is invalid.");
            return note;
        }
        finally { if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext); }
    }

    private static VaultHeader ValidateAccess(VaultAccess access)
    {
        ArgumentNullException.ThrowIfNull(access);
        VaultHeaderContextCodec.ValidateHeaderFields(access.Header);
        if (access.VaultKey.Length != CryptoSizes.KeySize) throw new VaultFormatException("The vault key is invalid.");
        return access.Header;
    }

    /// <summary>
    /// A random revision rather than a counter, for the same reason entries use one: a counter
    /// tells anyone holding the file how many times a record changed. The single definition lives
    /// in <see cref="VaultRecordRevision"/> so the vault and the Web store cannot drift apart.
    /// </summary>
    private static long NextRevision(long previous = 0) => VaultRecordRevision.Next(previous);
}
