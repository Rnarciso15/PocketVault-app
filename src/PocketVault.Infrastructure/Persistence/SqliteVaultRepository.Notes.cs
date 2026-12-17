// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.Infrastructure.Persistence;

public sealed partial class SqliteVaultRepository
{
    /// <summary>
    /// A note is capped at 256 KiB of text; this ceiling is generous (padding and header) and is a bound
    /// before allocation, not a target.
    /// </summary>
    private const int MaximumNoteEnvelopeBytes = 512 * 1024 + 128;

    public async Task<EncryptedNote?> ReadNoteAsync(Guid noteId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureNotesSchemaAsync(connection, null, cancellationToken);
        var id = ToBlob(noteId);
        await using var transaction = connection.BeginTransaction(deferred: true);
        await ThrowIfBlobBoundsInvalidAsync(connection, transaction, $"""
            SELECT EXISTS(SELECT 1 FROM notes WHERE note_id = $id AND (
                typeof(note_id) <> 'blob' OR length(note_id) <> 16 OR typeof(envelope) <> 'blob'
                OR length(envelope) = 0 OR length(envelope) > {MaximumNoteEnvelopeBytes}));
            """, cancellationToken, id);
        await using var context = CreateDbContext(connection, transaction);
        var row = await context.Set<SqliteVaultNoteRow>().AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        return row is null ? null : new EncryptedNote(new Guid(row.Id, bigEndian: true), row.Revision, row.Envelope);
    }

    public async Task CreateNoteAsync(EncryptedNote note, CancellationToken cancellationToken = default)
    {
        ValidateNote(note);
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureNotesSchemaAsync(connection, null, cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using var context = CreateDbContext(connection, transaction);
        context.Add(new SqliteVaultNoteRow { Id = ToBlob(note.NoteId), Revision = note.Revision, Envelope = note.Envelope });
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> UpdateNoteAsync(EncryptedNote note, long expectedRevision, CancellationToken cancellationToken = default)
    {
        ValidateNote(note);
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureNotesSchemaAsync(connection, null, cancellationToken);
        await using var context = CreateDbContext(connection);
        var id = ToBlob(note.NoteId);
        return await context.Set<SqliteVaultNoteRow>().Where(row => row.Id == id && row.Revision == expectedRevision)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Revision, note.Revision)
                .SetProperty(row => row.Envelope, note.Envelope), cancellationToken) == 1;
    }

    public async Task<bool> DeleteNoteAsync(Guid noteId, long expectedRevision, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureNotesSchemaAsync(connection, null, cancellationToken);
        await using var context = CreateDbContext(connection);
        var id = ToBlob(noteId);
        return await context.Set<SqliteVaultNoteRow>().Where(row => row.Id == id && row.Revision == expectedRevision)
            .ExecuteDeleteAsync(cancellationToken) == 1;
    }

    private static async Task EnsureNotesSchemaAsync(SqliteConnection connection, SqliteTransaction? transaction, CancellationToken cancellationToken)
    {
        await EnsureSchemaTableAsync<SqliteVaultNoteRow>(connection, transaction, cancellationToken);
    }

    private static void ValidateNote(EncryptedNote note)
    {
        if (note.NoteId == Guid.Empty || note.Revision < 1 || note.Envelope is null || note.Envelope.Length is 0 || note.Envelope.Length > MaximumNoteEnvelopeBytes)
            throw new VaultFormatException("The encrypted note is invalid.");
    }
}
