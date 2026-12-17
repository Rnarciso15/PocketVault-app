// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Lifecycle;
using PocketVault.Core.Notes;
using PocketVault.Core.Vaults;
using PocketVault.Application.Backups;

namespace PocketVault.Application.Vaults;

/// <summary>
/// Note CRUD that only runs through a live session, admitted by the operation coordinator.
/// </summary>
/// <remarks>
/// Like <see cref="SessionVaultService"/> but deliberately without a cached projection: notes are
/// few, and a second cache of decrypted content is a second thing to invalidate on lock.
/// </remarks>
public sealed class SessionNoteService
{
    private readonly VaultNoteService _notes;
    private readonly IApplicationOperationCoordinator _operations;
    private readonly IPostCommitBackupScheduler? _postCommitBackup;

    public SessionNoteService(VaultNoteService notes, IApplicationOperationCoordinator operations,
        IPostCommitBackupScheduler? postCommitBackup = null)
    {
        _notes = notes ?? throw new ArgumentNullException(nameof(notes));
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _postCommitBackup = postCommitBackup;
    }

    public Task<IReadOnlyList<Note>> ReadNotesAsync(IVaultSession session, CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.NoteRead,
            token => RequireSession(session).RunWithAccessAsync((access, sessionToken) => _notes.ReadNotesAsync(access, sessionToken), token), cancellationToken);

    public Task<Note?> ReadNoteAsync(IVaultSession session, Guid noteId, CancellationToken cancellationToken = default) =>
        _operations.ExecuteAsync(ApplicationOperationCatalog.NoteRead,
            token => RequireSession(session).RunWithAccessAsync((access, sessionToken) => _notes.ReadNoteAsync(access, noteId, sessionToken), token), cancellationToken);

    public async Task<Note> CreateNoteAsync(IVaultSession session, Note note, CancellationToken cancellationToken = default)
    {
        var result = await _operations.ExecuteAsync(ApplicationOperationCatalog.NoteWrite,
            token => RequireSession(session).RunWithAccessAsync((access, sessionToken) => _notes.CreateNoteAsync(access, note, sessionToken), token), cancellationToken).ConfigureAwait(false);
        await ScheduleBackupAsync().ConfigureAwait(false);
        return result;
    }

    public async Task<Note> UpdateNoteAsync(IVaultSession session, Note note, CancellationToken cancellationToken = default)
    {
        var result = await _operations.ExecuteAsync(ApplicationOperationCatalog.NoteWrite,
            token => RequireSession(session).RunWithAccessAsync((access, sessionToken) => _notes.UpdateNoteAsync(access, note, sessionToken), token), cancellationToken).ConfigureAwait(false);
        await ScheduleBackupAsync().ConfigureAwait(false);
        return result;
    }

    public async Task DeleteNoteAsync(IVaultSession session, Guid noteId, long expectedRevision, CancellationToken cancellationToken = default)
    {
        await _operations.ExecuteAsync(ApplicationOperationCatalog.NoteWrite,
            token => RequireSession(session).RunWithAccessAsync(async (access, sessionToken) =>
            {
                await _notes.DeleteNoteAsync(access, noteId, expectedRevision, sessionToken).ConfigureAwait(false);
                return true;
            }, token), cancellationToken);
        await ScheduleBackupAsync().ConfigureAwait(false);
    }

    private Task ScheduleBackupAsync() => _postCommitBackup?.ScheduleAsync() ?? Task.CompletedTask;

    private static VaultSession RequireSession(IVaultSession session) => session as VaultSession ?? throw new ArgumentException("The session is not owned by PocketVault.", nameof(session));
}
